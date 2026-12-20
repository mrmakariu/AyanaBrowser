using System.Buffers.Binary;
using System.IO.Compression;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Ayana;

// CRX3 framing and Web Store publisher pin from Chromium components/crx_file.
// Signature checks use .NET's built-in SPKI import and SHA-256 verification.
internal static class StorePackage
{
    const string Publisher="61F7F2A6BFCF74CD0BC1FE2497CC9B04254C658F79F2145392867EA8366367CF";
    const int MaxPackage=48*1024*1024;
    static readonly HttpClient http=new(new HttpClientHandler{UseCookies=false,AllowAutoRedirect=false}){
        MaxResponseContentBufferSize=MaxPackage,Timeout=TimeSpan.FromSeconds(55)
    };
    public static bool ValidId(string? id)=>id is {Length:32}&&id.All(c=>c is >= 'a' and <= 'p');
    public static string PageId(string? address){
        if(!Uri.TryCreate(address,UriKind.Absolute,out var url)||url.Scheme!="https"||!url.IsDefaultPort||url.UserInfo!=""||
            url.Host!="chromewebstore.google.com")return "";
        var parts=url.AbsolutePath.Trim('/').Split('/');
        return parts.Length is 2 or 3&&parts[0]=="detail"&&ValidId(parts[^1])?parts[^1]:"";
    }
    static bool Allowed(Uri u)=>u.Scheme=="https"&&u.IsDefaultPort&&u.UserInfo.Length==0&&
        u.Host is "clients2.google.com" or "clients2.googleusercontent.com";
    internal static async Task<byte[]> Fetch(string id,string runtime,CancellationToken cancel){
        if(!ValidId(id)||!Version.TryParse(runtime.Split(' ')[0],out var version))throw new InvalidDataException();
        var url=new Uri($"https://clients2.google.com/service/update2/crx?response=redirect&prodversion={version}&acceptformat=crx3&x=id%3D{id}%26installsource%3Dondemand%26uc");
        for(int step=0;step<4&&Allowed(url);step++){
            using var response=await http.GetAsync(url,HttpCompletionOption.ResponseHeadersRead,cancel);
            if((int)response.StatusCode is 301 or 302 or 303 or 307 or 308&&response.Headers.Location is Uri target){
                url=new Uri(url,target);continue;
            }
            if(response.StatusCode!=System.Net.HttpStatusCode.OK)throw new HttpRequestException("Store item unavailable");
            if(response.Content.Headers.ContentLength>MaxPackage)throw new NotSupportedException();
            using var stream=await response.Content.ReadAsStreamAsync(cancel);
            using var data=new MemoryStream();
            var buffer=new byte[65536];
            int read;
            while((read=await stream.ReadAsync(buffer,cancel))>0){
                if(data.Length+read>MaxPackage)throw new NotSupportedException();
                data.Write(buffer,0,read);
            }
            return data.ToArray();
        }
        throw new HttpRequestException("Unexpected store redirect");
    }

    // Only the reserved length-delimited fields of crx3.proto are accepted.
    static int VarInt(ReadOnlySpan<byte> bytes,ref int pos){
        int value=0;
        for(int shift=0;shift<=28;shift+=7){
            if(pos>=bytes.Length)throw new InvalidDataException();
            var b=bytes[pos++];
            if(shift==28&&b>7)throw new InvalidDataException();
            value|=(b&127)<<shift;
            if(b<128)return value;
        }
        throw new InvalidDataException();
    }
    static List<(int Key,byte[] Data)> Fields(ReadOnlySpan<byte> bytes){
        var result=new List<(int,byte[])>();
        int pos=0;
        while(pos<bytes.Length){
            int tag=VarInt(bytes,ref pos),length=VarInt(bytes,ref pos);
            if(tag<10||(tag&7)!=2||length>bytes.Length-pos||result.Count>=16)throw new InvalidDataException();
            result.Add((tag>>3,bytes.Slice(pos,length).ToArray()));
            pos+=length;
        }
        return result;
    }
    static byte[] Required(List<(int Key,byte[] Data)> fields,int key){
        var items=fields.Where(f=>f.Key==key).ToArray();
        if(items.Length!=1||items[0].Data.Length==0)throw new InvalidDataException();
        return items[0].Data;
    }
    static string Id(ReadOnlySpan<byte> data)=>string.Concat(Convert.ToHexString(data).Select(h=>(char)('a'+(h<='9'?h-'0':h-'A'+10))));
    internal static (int Offset,string PublicKey) Verify(string id,byte[] data){
        if(!ValidId(id)||data.Length<16||data.Length>MaxPackage||!data.AsSpan(0,8).SequenceEqual("Cr24\x03\0\0\0"u8))throw new InvalidDataException();
        int length=BinaryPrimitives.ReadInt32LittleEndian(data.AsSpan(8,4));
        if(length is <=0 or >1048576||length>data.Length-16)throw new InvalidDataException();
        int offset=12+length;
        if(!data.AsSpan(offset,4).SequenceEqual("PK\x03\x04"u8))throw new InvalidDataException();
        var header=Fields(data.AsSpan(12,length));
        var signed=Required(header,10000);
        var declared=Required(Fields(signed),1);
        if(declared.Length!=16||Id(declared)!=id)throw new InvalidDataException();
        using var sha=IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        sha.AppendData("CRX3 SignedData\0"u8);
        Span<byte> size=stackalloc byte[4];
        BinaryPrimitives.WriteInt32LittleEndian(size,signed.Length);
        sha.AppendData(size);sha.AppendData(signed);sha.AppendData(data.AsSpan(offset));
        var digest=sha.GetHashAndReset();
        bool publisher=false;
        string? developer=null;
        foreach(var entry in header.Where(f=>f.Key is 2 or 3)){
            if(entry.Data.Length>8192)throw new InvalidDataException();
            var proof=Fields(entry.Data);
            var key=Required(proof,1);var signature=Required(proof,2);
            if(entry.Key==2){
                using var rsa=RSA.Create();
                rsa.ImportSubjectPublicKeyInfo(key,out var read);
                if(read!=key.Length||!rsa.VerifyHash(digest,signature,HashAlgorithmName.SHA256,RSASignaturePadding.Pkcs1))throw new InvalidDataException();
            }else{
                using var ec=ECDsa.Create();
                ec.ImportSubjectPublicKeyInfo(key,out var read);
                if(read!=key.Length||!ec.VerifyHash(digest,signature,DSASignatureFormat.Rfc3279DerSequence))throw new InvalidDataException();
            }
            var hash=SHA256.HashData(key);
            if(Convert.ToHexString(hash)==Publisher)publisher=true;
            else if(hash.AsSpan(0,16).SequenceEqual(declared))developer=Convert.ToBase64String(key);
        }
        if(!publisher||developer==null)throw new InvalidDataException();
        return (offset,developer);
    }

    static string Text(JsonNode? value)=>value?.GetValue<string>()??"";
    static string Clean(string text)=>new(text.Where(c=>!char.IsControl(c)&&char.GetUnicodeCategory(c)!=System.Globalization.UnicodeCategory.Format).ToArray());
    internal sealed record Details(string Name,string Version,string Permissions,string Sites,string Optional);
    static string Name(ZipArchive zip,JsonObject manifest,bool en){
        string name=Clean(Text(manifest["name"]));
        if(name.StartsWith("__MSG_")&&name.EndsWith("__")&&name.Length>8){
            foreach(var language in new[]{en?"en":"ru",Text(manifest["default_locale"]),"en"}){
                var messages=zip.GetEntry($"_locales/{language}/messages.json");
                if(messages==null||messages.Length>2_000_000)continue;
                using var stream=messages.Open();
                var doc=JsonNode.Parse(stream,documentOptions:new(){AllowTrailingCommas=true,CommentHandling=JsonCommentHandling.Skip});
                var title=Clean(Text(doc?[name[6..^2]]?["message"]));
                if(title.Length>0)return title;
            }
        }
        return name;
    }
    static string Join(params JsonNode?[] lists)=>string.Join(", ",lists.OfType<JsonArray>()
        .SelectMany(a=>a).Select(x=>Clean(Text(x))).Where(s=>s.Length>0).Distinct());
    internal static Details Unpack(string id,byte[] data,string folder,bool en,CancellationToken cancel){
        var (offset,key)=Verify(id,data);
        using var zip=new ZipArchive(new MemoryStream(data,offset,data.Length-offset,false),ZipArchiveMode.Read);
        if(zip.Entries.Count>12000||zip.Entries.Any(e=>e.Length>64_000_000)||zip.Entries.Sum(e=>e.Length)>180_000_000)throw new NotSupportedException();
        var file=zip.GetEntry("manifest.json");
        if(file==null||file.Length>1_000_000)throw new InvalidDataException();
        JsonObject m;
        using(var input=file.Open())m=JsonNode.Parse(input,documentOptions:new(){AllowTrailingCommas=true,CommentHandling=JsonCommentHandling.Skip})!.AsObject();
        if(m["manifest_version"]?.GetValue<int>()!=3||m["theme"]!=null||m["app"]!=null)throw new NotSupportedException();
        var version=Text(m["version"]);
        if(version.Length is 0 or >40||version.Any(c=>!char.IsAsciiDigit(c)&&c!='.'))throw new InvalidDataException();
        if(m["key"]!=null&&Convert.ToBase64String(Convert.FromBase64String(Text(m["key"])))!=key)throw new InvalidDataException();
        m["key"]=key;
        var sites=new List<JsonNode?>{m["host_permissions"]};
        if(m["content_scripts"] is JsonArray scripts)sites.AddRange(scripts.Select(x=>x?["matches"]));
        var info=new Details(Name(zip,m,en),version,Join(m["permissions"]),Join(sites.ToArray()),Join(m["optional_permissions"],m["optional_host_permissions"]));
        if(info.Name.Length==0)throw new InvalidDataException();
        var seen=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach(var item in zip.Entries){
            cancel.ThrowIfCancellationRequested();
            string path=item.FullName;
            if(path.StartsWith("_metadata/",StringComparison.Ordinal)||path=="manifest.json")continue;
            var parts=path.TrimEnd('/').Split('/');
            if(parts.Any(p=>p.Length==0||p.EndsWith('.')||p.EndsWith(' ')||p.IndexOfAny(Path.GetInvalidFileNameChars())>=0)
                ||!seen.Add(path)||((item.ExternalAttributes>>16)&0xf000)==0xa000)throw new InvalidDataException();
            if(path.EndsWith('/'))continue;
            var dest=Path.GetFullPath(Path.Combine(folder,path));
            if(!dest.StartsWith(folder+Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase))throw new InvalidDataException();
            Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
            using var output=new FileStream(dest,FileMode.CreateNew,FileAccess.Write);
            using var source=item.Open();
            source.CopyTo(output);
            if(output.Length!=item.Length)throw new InvalidDataException();
        }
        using(var output=new FileStream(Path.Combine(folder,"manifest.json"),FileMode.CreateNew,FileAccess.Write))JsonSerializer.Serialize(output,m);
        return info;
    }
}
