using Microsoft.Web.WebView2.Core;

namespace Ayana;

internal sealed partial class Browser
{
    // Private opaque paths belong to this window's UI controller. Site renderers
    // have no mapping to these resources, and responses are never written to cache.
    readonly Dictionary<string,(string Path,string Data)> tiles=new(StringComparer.Ordinal);
    // Store one small PNG per origin. Neither the history drawer nor suggestions request
    // icons from visited websites. Old sessions can reuse bookmarks and closed tabs.
    static string HistoryOrigin(string url)=>Addresses.Http(url)?new Uri(url).GetLeftPart(UriPartial.Authority):"";
    bool RememberVisitIcon(Page page,bool justVisited=false){
        if(guest||m.On("noHistory")||page==musicPage||page==telegramPage||
           page.Icon is not {Length: <= 87408} icon||!icon.StartsWith("data:image/png;base64,iVBOR",StringComparison.Ordinal))return false;
        string origin=HistoryOrigin(page.Url);
        if(origin==""||!justVisited&&!m.History.Any(x=>x.Url==page.Url))return false;
        if(m.HistoryIcons.TryGetValue(origin,out var prior)&&icon.AsSpan(22).SequenceEqual(prior.Png))return false;
        var png=icon[22..];
        if(png.Length>8192){
            try{
                using var buffer=new MemoryStream(Convert.FromBase64String(png));
                using var source=new Bitmap(buffer);
                using var small=new Bitmap(source,new Size(32,32));
                using var target=new MemoryStream();
                small.Save(target,System.Drawing.Imaging.ImageFormat.Png);
                png=Convert.ToBase64String(target.ToArray());
            }catch(Exception e) when(e is FormatException or ArgumentException or System.Runtime.InteropServices.ExternalException){return false;}
        }
        if(prior?.Png==png)return false;
        if(prior==null&&m.HistoryIcons.Count>=500){
            var recent=m.History.Take(500).Select(x=>HistoryOrigin(x.Url)).ToHashSet();
            var remove=m.HistoryIcons.Keys.FirstOrDefault(x=>!recent.Contains(x));
            if(remove==null)return false;
            m.HistoryIcons.Remove(remove);
        }
        m.HistoryIcons[origin]=new(png);
        sentHistory=null;
        foreach(var window in Siblings())window.sentHistory=null;
        Dirty();
        return true;
    }
    void RemoveUnusedIcon(string url){
        var origin=HistoryOrigin(url);
        if(m.HistoryIcons.ContainsKey(origin)&&!m.History.Any(x=>HistoryOrigin(x.Url)==origin))
            m.HistoryIcons.Remove(origin);
    }
    object? HistoryRows(){
        var rows=ChangedLinks(m.History,ref sentHistory,500);
        if(rows==null)return null;
        return rows.Select(x=>new{x.Title,x.Url,x.Date,icon=m.HistoryIcons.GetValueOrDefault(HistoryOrigin(x.Url))?.Path});
    }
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
                if(asset==clipboardUrl)data=clipboardImage;
                else if(gallery.Find(x=>x.Url==asset) is {} picture){
                    var file=new FileInfo(picture.File);
                    data=file.Exists&&file.Length<17*1024*1024?File.ReadAllText(file.FullName):null;
                }else{
                    data=m.Tabs.FirstOrDefault(p=>p.IconPath==asset)?.Icon??
                        m.Closed.FirstOrDefault(p=>p.Path==asset)?.Icon??
                        tiles.Values.FirstOrDefault(t=>t.Path==asset).Data??
                        m.HistoryIcons.Values.FirstOrDefault(t=>t.Path==asset)?.Png;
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
