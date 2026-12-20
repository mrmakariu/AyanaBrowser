using System.Text.Json;
namespace Ayana;

internal static partial class Transfer
{
    internal static List<Link> Chromium(string file,List<Link>? quick=null,Dictionary<string,string>? art=null){
        using var doc=JsonDocument.Parse(File.ReadAllText(file),new JsonDocumentOptions{MaxDepth=256});
        List<Link> links=[];
        Dictionary<string,string> images=new();
        var extra=file+"Extras";
        if(art!=null && File.Exists(extra) && new FileInfo(extra).Length<32_000_000){
            try{images=JsonSerializer.Deserialize<Dictionary<string,string>>(File.ReadAllText(extra))??new();}
            catch(Exception e) when(e is IOException or JsonException or UnauthorizedAccessException){}
        }
        int bytes=0;
        void Walk(JsonElement node,bool dial=false){
            if(node.ValueKind!=JsonValueKind.Object||links.Count>=50000)return;
            if(node.TryGetProperty("url",out var u)&&u.ValueKind==JsonValueKind.String&&Addresses.Http(u.GetString())){
                var url=u.GetString()!;
                var name=node.TryGetProperty("name",out var n)?n.ToString().Trim():"";
                var link=new Link(name==""?new Uri(url).Host:name,url);
                links.Add(link);
                if(dial){
                    quick?.Add(link);
                    if(art!=null&&bytes<8_000_000&&node.TryGetProperty("meta_info",out var meta)&&meta.ValueKind==JsonValueKind.Object&&
                       meta.TryGetProperty("imageID",out var id)&&images.TryGetValue(id.ToString(),out var png)&&
                       png is {Length:<512000} && png.StartsWith("iVBORw0KGgo",StringComparison.Ordinal)){
                        try{
                            var data=Convert.FromBase64String(png);
                            static uint Size(ReadOnlySpan<byte> span)=>System.Buffers.Binary.BinaryPrimitives.ReadUInt32BigEndian(span);
                            if(data.Length>=24&&Size(data.AsSpan(16))<=2048&&Size(data.AsSpan(20))<=2048){
                                art[url]=Convert.ToBase64String(data);bytes+=png.Length;
                            }
                        }catch(FormatException){}
                    }
                }
            }
            if(node.TryGetProperty("children",out var kids)&&kids.ValueKind==JsonValueKind.Array)
                foreach(var child in kids.EnumerateArray())Walk(child,dial);
        }
        foreach(var root in doc.RootElement.GetProperty("roots").EnumerateObject()){
            if(root.Name=="custom_root"&&root.Value.ValueKind==JsonValueKind.Object){
                foreach(var folder in root.Value.EnumerateObject())
                    if(folder.Name is "speedDial" or "userRoot" or "unsorted" or "bookmarks")Walk(folder.Value,folder.Name=="speedDial");
            }else if(root.Name!="trash")Walk(root.Value,root.Name=="speedDial");
        }
        return links;
    }
    internal static int SpeedDial(Model m,List<Link> quick,Dictionary<string,string> art){
        var ordered=quick.DistinctBy(x=>new Uri(x.Url).AbsoluteUri).ToList();
        var count=ordered.Count;
        var seen=new HashSet<string>(ordered.Select(x=>new Uri(x.Url).AbsoluteUri));
        ordered.AddRange(m.Quick.Where(x=>Addresses.Http(x.Url)&&seen.Add(new Uri(x.Url).AbsoluteUri)));
        m.Quick=ordered;
        foreach(var (url,png) in art)m.QuickArt[url]=png;
        foreach(var key in m.QuickArt.Keys.ToList())if(!ordered.Any(x=>x.Url==key))m.QuickArt.Remove(key);
        m.Prefs["quick"]="1";
        return count;
    }
    internal static int Preferences(string folder,Model model){
        using var doc=JsonDocument.Parse(File.ReadAllText(Path.Combine(folder,"Preferences")),new(){MaxDepth=256});
        JsonElement Get(params string[] keys){
            var value=doc.RootElement;
            foreach(var key in keys)if(value.ValueKind!=JsonValueKind.Object || !value.TryGetProperty(key,out value))return default;
            return value;
        }
        var engine=Get("default_search_provider_data","mirrored_template_url_data","url").ToString();
        int n=0;
        void Set(string key,string value){model.Prefs[key]=value;n++;}
        if(engine.Contains("{google:baseURL}")||engine.StartsWith("https://www.google.com/search?"))Set("engine","https://www.google.com/search?q={q}");
        else if(engine.StartsWith("https://")&&engine.Contains("{searchTerms}")&&Addresses.Http(engine)&&!engine.Replace("{searchTerms}","").Contains('{'))
            Set("engine",engine.Replace("{searchTerms}","{q}"));
        var language=Get("translate_recent_target").ToString();
        if(language is "ru" or "en" or "es" or "de" or "fr" or "ja" or "zh")Set("target",language);
        var restore=Get("session","restore_on_startup").ToString();
        if(restore is "1" or "5")Set("restore",restore=="1"?"1":"0");
        var pages=Get("session","startup_urls");
        if(pages.ValueKind==JsonValueKind.Array)
            n+=Merge(model.Quick,pages.EnumerateArray().Where(o=>Addresses.Http(o.ToString())).Select(o=>new Link(new Uri(o.ToString()).Host,o.ToString())));
        return n;
    }
}
