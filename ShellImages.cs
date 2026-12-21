using Microsoft.Web.WebView2.Core;

namespace Ayana;

internal sealed partial class Browser
{
    // Private opaque paths belong to this window's UI controller. Site renderers
    // have no mapping to these resources, and responses are never written to cache.
    readonly Dictionary<string,(string Path,string Data)> tiles=new(StringComparer.Ordinal);
    string wallPath="";
    Dictionary<string,string> TilePaths(){
        foreach(var old in tiles.Keys.Where(key=>!m.QuickArt.ContainsKey(key)&&!m.MarkIcons.ContainsKey(key)).ToArray())tiles.Remove(old);
        var links=new Dictionary<string,string>(m.QuickArt.Count,StringComparer.Ordinal);
        foreach(var (url,png) in m.QuickArt.Concat(m.MarkIcons.Where(x=>!m.QuickArt.ContainsKey(x.Key)))){
            if(!png.StartsWith("iVBOR",StringComparison.Ordinal)){tiles.Remove(url);continue;}
            if(!tiles.TryGetValue(url,out var prior)||prior.Data!=png)
                tiles[url]=("image/"+Guid.NewGuid().ToString("N"),png);
            links[url]=tiles[url].Path;
        }
        return links;
    }
    void ServeImage(CoreWebView2 shell,CoreWebView2WebResourceRequestedEventArgs e,string asset){
        if(e.ResourceContext==CoreWebView2WebResourceContext.Image&&asset.Length==38){
            try{
                string? data;
                if(asset==wallPath){
                    var file=new FileInfo(Path.Combine(dir,"wall"));
                    data=file.Exists&&file.Length<17*1024*1024?File.ReadAllText(file.FullName):null;
                }else{
                    data=m.Tabs.FirstOrDefault(p=>p.IconPath==asset)?.Icon??
                        m.Closed.FirstOrDefault(p=>p.Path==asset)?.Icon??
                        tiles.Values.FirstOrDefault(t=>t.Path==asset).Data;
                }
                if(data!=null){
                    string type="image/png";
                    if(data.StartsWith("data:",StringComparison.Ordinal)){
                        int end=data.IndexOf(";base64,",StringComparison.Ordinal);
                        if(end<6)throw new FormatException();
                        type=data[5..end];
                        if(type is not ("image/png" or "image/jpeg" or "image/gif" or "image/webp"))throw new FormatException();
                        data=data[(end+8)..];
                    }
                    var bytes=new MemoryStream(Convert.FromBase64String(data),false);
                    e.Response=shell.Environment.CreateWebResourceResponse(bytes,200,"OK",
                        "Content-Type: "+type+"\r\nX-Content-Type-Options: nosniff\r\nCache-Control: no-store");
                    return;
                }
            }catch(Exception err) when(err is IOException or UnauthorizedAccessException or FormatException){}
        }
        e.Response=shell.Environment.CreateWebResourceResponse(null,404,"Not Found","Cache-Control: no-store\r\nContent-Length: 0");
    }
}
