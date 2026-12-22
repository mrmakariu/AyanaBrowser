using Microsoft.Web.WebView2.Core;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Ayana;

internal sealed partial class Browser
{
    const string PlayerHome="https://open.spotify.com/";
    Page? musicPage;
    Rectangle musicBox;
    bool readingMusic;
    string musicHint="";
    static bool SecureHost(string? value,string host)=>Uri.TryCreate(value,UriKind.Absolute,out var uri)
        &&uri.Scheme=="https"&&uri.IsDefaultPort&&uri.UserInfo==""&&uri.IdnHost==host;
    static bool PlayerUrl(string? url)=>SecureHost(url,"open.spotify.com");
    static bool MusicSite(string? url)=>PlayerUrl(url)||SecureHost(url,"accounts.spotify.com")||SecureHost(url,"www.spotify.com");
    static string PlaylistUrl(string value){
        if(!PlayerUrl(value))return "";
        var match=Regex.Match(new Uri(value).AbsolutePath,@"^/(?:intl-[a-zA-Z-]+/)?playlist/([a-zA-Z0-9]{22})/?$");
        return match.Success?PlayerHome+"playlist/"+match.Groups[1].Value:"";
    }
    void LayoutMusic(){
        if(musicPage?.View is not {} view)return;
        if(musicBox.Width<80||musicBox.Height<60||musicPage.Error!=""){view.Visible=false;return;}
        if(view.Bounds!=musicBox)view.Bounds=musicBox;
        if(!view.Visible){view.BringToFront();view.Visible=true;}
    }
    void StopMusic(){
        queueTicket++;
        var old=musicPage;musicPage=null;musicHint="";
        old?.Drop();
    }
    async Task StartMusic(string initial=PlayerHome){
        if(musicPage==null){
            var tab=m.Tabs.FirstOrDefault(x=>PlayerUrl(x.Url)&&x.Playing&&x.Core!=null&&x!=Active&&x!=Other);
            if(tab!=null)Remove(tab,true);
            else musicPage=new(){Space=m.Space,Url=initial,Zoom=0.8};
        }
        var target=musicPage!;
        if(target.View==null&&!target.Busy)await LoadPage(target,false);
        LayoutMusic();
    }
    // Read only the current track, its artwork and playlist links from the Web Player.
    // No bridge is exposed to it. Never send script text supplied by an outside source.
    const string ReadPlayer="""
        (()=>{
          if(location.origin!=='https://open.spotify.com')return null
          const find=s=>document.querySelector(s), get=s=>find(s)?.textContent?.trim().slice(0,128)||''
          const session=navigator.mediaSession?.metadata
          const art=find('[data-testid="now-playing-widget"] img[src], [data-testid="cover-art-image"] img[src], img[data-testid="cover-art-image"], [data-testid="now-playing-bar"] img[src]')
          const covers=[art?.currentSrc,art?.src,...(session?.artwork||[]).map(a=>a.src)].filter(v=>v&&v.length<2048).slice(0,8)
          const name=get('[data-testid="context-item-link"]')||get('[data-testid="now-playing-widget"] a[href*="/track/"]')||session?.title?.slice(0,128)||''
          const artist=get('[data-testid="context-item-info-artist"]')||get('[data-testid="now-playing-widget"] a[href*="/artist/"]')||session?.artist?.slice(0,128)||''
          const play=find('[data-testid="control-button-playpause"]')
          const lists=[],seen=new Set()
          for(const a of document.querySelectorAll('a[href*="/playlist/"]')){
            if(seen.has(a.href))continue
            const label=(a.getAttribute('aria-label')||a.innerText||a.querySelector('img')?.alt||a.parentElement?.innerText||'').trim().split('\n')[0]
            if(!label)continue
            seen.add(a.href);lists.push({url:a.href,title:label.slice(0,80)})
            if(lists.length>=24)break
          }
          return {name,artist,covers,ready:!!play&&!play.disabled,lists}
        })()
        """;
    record MusicDetails(string Name,string Artist,bool Ready,List<Link> Lists,string[] Covers);
    static bool SpotifyArt(string? address){
        if(!Uri.TryCreate(address,UriKind.Absolute,out var uri)||!SecureHost(address,uri.IdnHost))return false;
        string host=uri.IdnHost;
        return host=="i.scdn.co"||host.EndsWith(".spotifycdn.com",StringComparison.Ordinal)
            ||host.EndsWith(".scdn.co",StringComparison.Ordinal);
    }
    Page? WidgetPlayer()=>musicPage is {Playing:true}?musicPage:
        m.Tabs.FirstOrDefault(x=>x.Playing&&PlayerUrl(x.Url)&&x.Core!=null)??musicPage??
        m.Tabs.FirstOrDefault(x=>PlayerUrl(x.Url)&&x.Core!=null);
    async Task MusicStatus(bool widget=false){
        if(readingMusic)return;
        readingMusic=true;
        var page=widget?WidgetPlayer():musicPage;
        MusicDetails? data=null;
        try{
            if(page?.Core is {} c&&PlayerUrl(c.Source)&&page.Error=="")
                data=JsonSerializer.Deserialize<MusicDetails>(await c.ExecuteScriptAsync(ReadPlayer),Program.Json);
        }catch(Exception){/* navigation in progress */}
        finally{readingMusic=false;}
        if(!IsLive||page!=(widget?WidgetPlayer():musicPage))return;
        var lists=(data?.Lists??[]).Where(x=>x!=null&&PlaylistUrl(x.Url)!=""&&!string.IsNullOrWhiteSpace(x.Title))
            .Select(x=>new Link(Short(x.Title,80),PlaylistUrl(x.Url))).DistinctBy(x=>x.Url).Take(24).ToList();
        var current=PlaylistUrl(page?.Url??"");
        if(current!=""&&lists.All(x=>x.Url!=current))lists.Insert(0,new(Short(page!.Title,80),current));
        Send(new{kind="player",loaded=page!=null,playing=page?.Playing==true,ready=data?.Ready==true,
            busy=page?.Busy==true,failed=page?.Error.Length>0,host=page!=null&&MusicSite(page.Url)?new Uri(page.Url).IdnHost:"",
            title=data is {Name.Length:>0}?data.Name:page?.Playing==true?page.Title:"",artist=data?.Artist??"",covers=(data?.Covers??[]).Where(SpotifyArt).Distinct().Take(4).ToArray(),lists,pinned=m.Playlists,hint=musicHint});
    }
    static string PlayerButton(string cmd)=>cmd switch{
        "previous"=>"control-button-skip-back","toggle"=>"control-button-playpause","next"=>"control-button-skip-forward",
        "playList"=>"play-button",_=>""
    };
    async Task<bool> PressMusic(Page page,string key){
        if(page.Core is not {} c||!PlayerUrl(c.Source)||PlayerButton(key) is not {Length:>0} test)return false;
        string selector=(key=="playList"?"main ":"")+"[data-testid="+test+"]";
        string script="(()=>{if(location.origin!=='https://open.spotify.com')return false;const b=document.querySelector('"+selector+"');if(!b||b.disabled)return false;b.click();return true})()";
        return await c.ExecuteScriptAsync(script)=="true";
    }
    int queueTicket;
    async Task PlayList(string url){
        var ticket=++queueTicket;
        await StartMusic(url);
        if(musicPage is not {} page||page.Core is not {} core||ticket!=queueTicket)return;
        if(PlaylistUrl(page.Url)!=url){
            if(!PlayerUrl(page.Url)){Send(new{kind="expandMusic"});return;}
            var script="(()=>{if(location.origin!=='https://open.spotify.com')return false;const a=[...document.links].find(a=>a.href.split('?')[0]==='"+url+"');if(!a)return false;a.click();return true})()";
            if(await core.ExecuteScriptAsync(script)!="true")core.Navigate(url);
        }
        for(int i=0;i<24;i++){
            await Task.Delay(350);
            if(!IsLive||page!=musicPage||ticket!=queueTicket||page.Core!=core)return;
            if(PlaylistUrl(core.Source)==url&&!page.Busy&&await PressMusic(page,"playList"))return;
        }
        musicHint=T("Запустите плейлист в Spotify Web.","Start the playlist in Spotify Web.");
        Send(new{kind="expandMusic"});
    }
    async Task MusicAction(string cmd,string v,string label){
        if(cmd is "poll" or "widget"){await MusicStatus(cmd=="widget");return;}
        musicHint="";
        var url=PlaylistUrl(v);
        switch(cmd){
            case "open":
                if(Active.Playing&&Active!=miniPage&&PlayerUrl(Active.Url)&&musicPage?.Playing!=true){
                    StopMusic();Remove(Active,true);
                }
                await StartMusic();break;
            case "off":StopMusic();break;
            case "retry":StopMusic();await StartMusic();break;
            case "save":
                if(url==""){musicHint=T("Вставьте ссылку open.spotify.com/playlist/…","Paste an open.spotify.com/playlist/… URL");break;}
                m.Playlists.RemoveAll(x=>x.Url==url);
                m.Playlists.Insert(0,new(Short(label.Trim()==""?"Spotify · "+url[^6..]:label.Trim(),80),url));
                Dirty();Send(new{kind="savedPlaylist"});break;
            case "remove":m.Playlists.RemoveAll(x=>x.Url==url);Dirty();break;
            case "playlist":if(url!="")await PlayList(url);break;
            case "previous":case "toggle":case "next":
                queueTicket++;
                var target=v=="widget"?WidgetPlayer():musicPage;
                if(target==null||!await PressMusic(target,cmd)){
                    musicHint=T("Откройте веб-плеер и включите музыку.","Open the web player and start listening.");
                    Send(new{kind="expandMusic"});
                }
                break;
        }
        await MusicStatus(v=="widget");
    }
}
