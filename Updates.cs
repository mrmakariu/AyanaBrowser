using System.Diagnostics;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
namespace Ayana;

internal sealed record ReleaseInfo(string Version,long Size,string Sha256,string Signature)
{
    internal Version Number=>System.Version.Parse(Version);
    internal void Validate(string publicKey){
        if(!System.Version.TryParse(Version,out var v)||v.Build<0||v.Revision!=-1||Version!=v.ToString(3)||
            Size<=0||Size>250_000_000||Sha256?.Length!=64||!Sha256.All(Uri.IsHexDigit)||Signature?.Length!=88)
            throw new InvalidDataException("Manifest format");
        using var verifier=ECDsa.Create();
        verifier.ImportSubjectPublicKeyInfo(Convert.FromBase64String(publicKey),out _);
        byte[] message=Encoding.ASCII.GetBytes(FormattableString.Invariant($"AyanaBrowser/win-x64/v1|{Version}|{Size}|{Sha256}"));
        if(!verifier.VerifyData(message,Convert.FromBase64String(Signature),HashAlgorithmName.SHA256))throw new InvalidDataException("Untrusted update");
    }
    internal void VerifyFile(string path){
        using var file=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read);
        if(file.Length!=Size||Convert.ToHexString(SHA256.HashData(file))!=Sha256)throw new InvalidDataException("Package mismatch");
    }
}

internal static class Versions
{
    internal const string PublicKey="MFkwEwYHKoZIzj0CAQYIKoZIzj0DAQcDQgAEtIYaJsGx2JmRFUh9rVbD4UP3dYhna53HQx+5R6RJD6nfBmA66jIlhl823cb7yxfZRuXUPQpoqWHOl3AFJNM2OQ==";
    const string Feed="https://github.com/mrmakariu/AyanaBrowser/releases/";
    static readonly HttpClient http=new(new HttpClientHandler{UseCookies=false,AllowAutoRedirect=true,MaxAutomaticRedirections=5}){
        Timeout=TimeSpan.FromMinutes(4),MaxResponseContentBufferSize=16384
    };
    internal static readonly Version Current=new(typeof(Program).Assembly.GetName().Version!.ToString(3));
    internal static ReleaseInfo Parse(string data){
        var info=JsonSerializer.Deserialize<ReleaseInfo>(data,Program.Json)??throw new InvalidDataException();
        info.Validate(PublicKey);return info;
    }
    internal static async Task<ReleaseInfo> Get(CancellationToken cancel){
        using var timeout=CancellationTokenSource.CreateLinkedTokenSource(cancel);
        timeout.CancelAfter(TimeSpan.FromSeconds(18));
        var data=await http.GetStringAsync(Feed+"latest/download/update.json?check="+DateTimeOffset.UtcNow.ToUnixTimeSeconds()/60,timeout.Token);
        return Parse(data);
    }
    internal static async Task<Version> Check()=>(await Get(CancellationToken.None)).Number;
    internal static async Task Download(ReleaseInfo info,string stage,IProgress<int> progress,CancellationToken cancel){
        info.Validate(PublicKey);
        if(info.Number<=Current)throw new InvalidDataException("Old version");
        using var timeout=CancellationTokenSource.CreateLinkedTokenSource(cancel);
        timeout.CancelAfter(TimeSpan.FromMinutes(6));
        var token=timeout.Token;
        using var result=await http.GetAsync(Feed+"download/v"+info.Version+"/AyanaBrowser.exe",HttpCompletionOption.ResponseHeadersRead,token);
        result.EnsureSuccessStatusCode();
        if(result.Content.Headers.ContentLength is long length&&length!=info.Size)throw new InvalidDataException("Size mismatch");
        using var input=await result.Content.ReadAsStreamAsync(token);
        var path=Path.Combine(stage,"payload.new");
        await using(var output=new FileStream(path,FileMode.CreateNew,FileAccess.Write,FileShare.None,131072,true)){
            long total=0;int last=-1,read;
            var buffer=new byte[131072];
            while((read=await input.ReadAsync(buffer,token))!=0){
                total+=read;
                if(total>info.Size)throw new InvalidDataException("Size limit");
                await output.WriteAsync(buffer.AsMemory(0,read),token);
                int percent=(int)(total*100/info.Size);
                if(last!=percent){last=percent;progress.Report(percent);}
            }
            if(total!=info.Size)throw new InvalidDataException("Incomplete");
        }
        await Task.Run(()=>info.VerifyFile(path),token);
        await File.WriteAllTextAsync(Path.Combine(stage,"update.json"),JsonSerializer.Serialize(info,Program.Json),token);
    }
}
