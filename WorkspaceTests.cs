using Microsoft.Web.WebView2.Core;
using System.Text;
using System.Text.Json;

namespace Ayana;

internal sealed partial class Browser
{
    const string TestList=PlayerHome+"playlist/0123456789ABCDEFGHIJKL";
    const string TelegramFixture="https://web.telegram.org/a/";
    const string CoverTest="https://i.scdn.co/image/ayana-test";
    static void CoverRoutes(CoreWebView2 core){
        core.AddWebResourceRequestedFilter(CoverTest+"*",CoreWebView2WebResourceContext.Image,CoreWebView2WebResourceRequestSourceKinds.All);
        core.WebResourceRequested+=(_,e)=>{
            if(!e.Request.Uri.StartsWith(CoverTest,StringComparison.Ordinal))return;
            var content=typeof(Browser).Assembly.GetManifestResourceStream("Assets.thumb-winter-night.webp")!;
            e.Response=core.Environment.CreateWebResourceResponse(content,200,"OK","Content-Type: image/webp");
        };
    }
    static void WorkspaceRoutes(CoreWebView2 core){
        if(!Program.Test)return;
        CoverRoutes(core);
        foreach(var pattern in new[]{PlayerHome+"*","https://web.telegram.org/*"})
            core.AddWebResourceRequestedFilter(pattern,CoreWebView2WebResourceContext.All,CoreWebView2WebResourceRequestSourceKinds.All);
        core.WebResourceRequested+=(_,e)=>{
            var url=e.Request.Uri;
            if(!PlayerUrl(url)&&!IsTelegram(url))return;
            string html=IsTelegram(url)?"<!doctype html><title>Telegram fixture</title><article>Local test</article>":"""
                <!doctype html><meta charset="utf-8"><title>Spotify test</title>
                <div data-testid="now-playing-widget"><img src="https://i.scdn.co/image/ayana-test"></div>
                <span data-testid="context-item-link">Полярная звезда</span>
                <span data-testid="context-item-info-artist">Аяна</span>
                <button data-testid="control-button-skip-back" onclick="window.prev=true"></button>
                <button data-testid="control-button-playpause" onclick="window.toggle=true"></button>
                <button data-testid="control-button-skip-forward" onclick="window.next=true"></button>
                <main><button data-testid="play-button" onclick="window.start=true"></button></main>
                <a href="/playlist/0123456789ABCDEFGHIJKL">Вечерний джаз</a>
                <a href="/playlist/abcdefghijklmnopqrstuv">Для работы</a>
                """;
            e.Response=core.Environment.CreateWebResourceResponse(new MemoryStream(Encoding.UTF8.GetBytes(html)),200,"OK","Content-Type: text/html; charset=utf-8");
        };
    }
    async Task TestWorkspace(){
        var shell=ui.CoreWebView2;
        async Task<bool> Is(string expression)=>await shell.ExecuteScriptAsync(expression)=="true";
        async Task Preview(string key){
            await Task.Delay(350);
            using var png=File.Create(Path.Combine(AppContext.BaseDirectory,key+"-preview.png"));
            await shell.CapturePreviewAsync(CoreWebView2CapturePreviewImageFormat.Png,png);
        }
        var original=Active;
        New();await Task.Delay(300);var home=Active;
        await shell.ExecuteScriptAsync("show()");await Task.Delay(250);
        await shell.ExecuteScriptAsync("$('#url').focus();$('#url').value='abc';$('#url').setSelectionRange(3,3)");
        await shell.CallDevToolsProtocolMethodAsync("Emulation.setFocusEmulationEnabled","""{"enabled":true}""");
        await shell.ExecuteScriptAsync("$('#url').setSelectionRange(3,3)");
        await shell.ExecuteScriptAsync("$('#url').dispatchEvent(new KeyboardEvent('keydown',{key:'Alt',shiftKey:true,bubbles:true}));$('#url').blur();document.dispatchEvent(new KeyboardEvent('keyup',{key:'Alt',bubbles:true}))");
        var menu=Message.Create(Handle,0x112,0xf100,0);
        WndProc(ref menu);
        await shell.CallDevToolsProtocolMethodAsync("Input.insertText",JsonSerializer.Serialize(new{text="тест"}));
        Check(MenuActivation(menu)&&!MenuActivation(Message.Create(Handle,0x112,0xf100,32))&&
            await Is("document.activeElement===$('#url')&&$('#url').value==='abcтест'"),"Alt menu activation suppressed and Cyrillic typing continues at the caret");
        await shell.CallDevToolsProtocolMethodAsync("Emulation.setFocusEmulationEnabled","""{"enabled":false}""");
        await shell.ExecuteScriptAsync("$('#url').blur();show('controls')");
        await Preview("preferences");
        await shell.ExecuteScriptAsync("document.querySelector('[data-pref=soundOpen]').click()");
        await Until(()=>!SoundEnabled(true));Check(SoundEnabled(false),"Independent tab chimes");
        m.Prefs["soundOpen"]="1";m.Prefs["soundClose"]="0";
        Check(!SoundEnabled(false)&&SoundEnabled(true),"Opening sound can stay on without closing sound");
        m.Prefs.Remove("soundClose");m.Prefs.Remove("soundOpen");State(true);
        await shell.ExecuteScriptAsync("show('menu');document.querySelector('#body [data-v=spotify]').click()");
        await Until(()=>musicPage?.Core!=null&&musicPage.Title=="Spotify test"&&!musicPage.Busy);
        await MusicStatus();await Task.Delay(240);
        Check(await Is("panel==='spotify'&&player.lists.length===2&&!!$('#rail [data-cmd=telegram]')&&!!$('#rail [data-panel=spotify]')&&!!$('#rail [data-panel=shortsSide]')")&&
            !musicPage!.View!.Visible&&Active==home,"Spotify Web compact panel, three quick apps and playlist discovery");
        Check(await Is("$('#artwork img')?.naturalWidth>0&&$('#artwork img').src===player.covers[0]")&&
            !SpotifyArt("https://i.scdn.co.example.com/art")&&!SpotifyArt("http://i.scdn.co/image/test"),"Spotify cover renders only from approved HTTPS hosts");
        await musicPage!.Core!.ExecuteScriptAsync("document.querySelector('img').src='https://i.scdn.co/image/ayana-test-next'");
        await Task.Delay(150);await MusicStatus();await Task.Delay(250);
        Check(await Is("$('#artwork img')?.src.endsWith('-next')&&$('#artwork img').naturalWidth>0"),"Changing tracks updates the artwork");
        await shell.ExecuteScriptAsync("document.querySelector('[data-cmd=musicPin]').click()");
        await Until(()=>m.Playlists.Count==1);
        Check(m.Playlists[0].Url==TestList&&PlaylistUrl(TestList+"?si=123")==TestList&&PlaylistUrl("https://open.spotify.com.invalid/playlist/0123456789ABCDEFGHIJKL")=="","Playlist pinning and origin validation");
        await Preview("spotify");
        await shell.ExecuteScriptAsync("expandMusic(true)");
        await Until(()=>musicPage!.View!.Visible);
        var player=musicPage!.Core!;
        Check(musicPage.View!.Bounds==musicBox&&overlay.Contains(musicBox)&&!player.Settings.IsWebMessageEnabled,"Expanded player is confined to the side pane without a privileged bridge");
        await shell.ExecuteScriptAsync("expandMusic(false);document.querySelectorAll('[data-cmd=musicStep]').forEach(x=>x.click())");
        await Task.Delay(350);
        Check(await player.ExecuteScriptAsync("!!(window.next&&window.prev&&window.toggle)")=="true","Compact player controls reach the Web Player");
        await MusicAction("playlist",TestList,"");
        Check(await player.ExecuteScriptAsync("!!window.start")=="true"&&PlaylistUrl(player.Source)==TestList,"Choose playlist and start playback via the web page");
        await shell.ExecuteScriptAsync("show()");
        await Until(()=>!musicPage.View!.Visible);
        Check(musicPage.Core==player&&!m.Tabs.Contains(musicPage)&&!CanSleep(musicPage),"Player survives closing the panel without a tab");
        await shell.ExecuteScriptAsync("show('menu');$('#panelHead [data-v=menuEdit]').click();$('#body [data-v=\"menuItems.aya\"][data-cmd=itemUp]').click()");
        await Until(()=>m.Get("menuItems","").StartsWith("aya,spotify"));
        await shell.ExecuteScriptAsync("$('#body [data-v=\"menuItems.aya\"][data-cmd=itemToggle]').click();$('#body [data-v=\"menuWidgets.spotify\"]').click();$('#body [data-v=menu]').click()");
        await Until(()=>m.Get("menuWidgets","")=="spotify");
        await Task.Delay(350);
        Check(await Is("panel==='menu'&&!$('#body [data-v=aya]')&&!!$('#body .spotifyCard .bigPlay')&&!!$('#body #releaseCard')"),"Editable menu preserves update and edit controls");
        await shell.ExecuteScriptAsync("show('quick');$('#body [data-v=\"quickWidgets.spotify\"]').click()");
        await Until(()=>m.Get("quickWidgets","")=="spotify");
        await Task.Delay(400);
        await shell.ExecuteScriptAsync("show();syncWidgets()");
        await Task.Delay(350);
        Check(await Is("$('#quick .spotifyCard').innerText.includes('Полярная звезда')&&$('#quick .quickArt img')?.naturalWidth>0"),"Quick access shows track, artist and web player cover");
        await player.ExecuteScriptAsync("window.next=window.prev=window.toggle=false");
        await shell.ExecuteScriptAsync("$('#quick .spotifyCard .bigPlay').click()");
        await Task.Delay(440);
        Check(await player.ExecuteScriptAsync("window.toggle&&!window.prev&&!window.next")=="true"&&await Is("!panel"),"Quick player sends a single playback command without opening a panel");
        await Preview("quick-music");
        await shell.ExecuteScriptAsync("show('menuEdit')");
        await Preview("menu-editor");
        await shell.ExecuteScriptAsync("$('#body [data-cmd=resetMenu]').click();show()");
        await Until(()=>m.Get("menuWidgets","")=="");
        Check(m.Get("menuItems","").StartsWith("spotify,aya"),"Reset menu restores order and default visibility");
        m.Prefs.Remove("menuItems");m.Prefs.Remove("menuWidgets");m.Prefs.Remove("quickWidgets");State(true);
        await MusicAction("off","","");
        Check(musicPage==null,"Stop releases Spotify controller");
        New(PlayerHome);await Until(()=>Active.Title=="Spotify test"&&!Active.Busy);
        Active.Playing=true;var web=Active;Remove(web);
        Check(musicPage==web&&web.View!=null&&!web.View.Visible&&!m.Tabs.Contains(web),"Closing a playing Web Player tab preserves its controller");
        StopMusic();m.Playlists.Clear();SelectPage(home);
        await TestTelegram();
        New(FixtureUrl+"tall");await Until(()=>Active.Title=="Ayana web test"&&!Active.Busy);
        var tall=Active;
        await tall.Core!.ExecuteScriptAsync("document.body.style='margin:0;height:4200px;background:linear-gradient(to bottom,#ff0000,#0000ff)';window.scrollTo(0,1000)");
        await Task.Delay(350);
        await shell.ExecuteScriptAsync("document.querySelector('#addressTools [data-cmd=fullShot]').click()");
        await Until(()=>File.Exists(lastShot),18000);
        using(var screenshot=new Bitmap(lastShot)){
            Check(screenshot.Height>=4190&&screenshot.GetPixel(screenshot.Width/2,10) is {R:>230,B:<15}&&screenshot.GetPixel(screenshot.Width/2,screenshot.Height-10) is {B:>230,R:<15}&&
                await tall.Core.ExecuteScriptAsync("scrollY===1000")=="true","One-click PNG includes top and bottom of a 4200px page without changing scroll");
        }
        await TestAssistantControls();
        New(FixtureUrl+"right");await Until(()=>Active.Title=="Ayana web test"&&!Active.Busy);
        var right=Active;
        await Command("split",tall.Id);await Task.Delay(350);
        Check(divider.Visible&&divider.Left==right.View!.Right&&divider.Right==tall.View!.Left,"Draggable native divider fills the gap between web views");
        await shell.ExecuteScriptAsync("document.querySelector('#splitbar [data-cmd=splitBar]').click()");
        await Until(()=>!m.On("splitBar",true));await Task.Delay(160);
        Check(await Is("$('#splitbar').hidden&&!!document.querySelector('#addressTools [data-cmd=splitBar]')")&&Other==tall,"Hide the split URL strip without leaving split view");
        await Command("splitRatio","67");await Task.Delay(150);
        Check(right.View!.Width>tall.View!.Width*1.9&&tall.View.Right==viewport.Right&&m.Get("splitRatio")=="67","Adjust split ratio while keeping both panes inside the stage");
        await Command("swap","");
        Check(Active==tall&&tall.View.Width>right.View.Width,"Swap reuses the saved split ratio");
        SetSplitRatio(100);Check(splitRatio==85,"Divider leaves both sides accessible");
        SetSplitRatio(50);await Command("splitBar","");await Command("split",Active.Id);
        Check(!divider.Visible&&m.On("splitBar",true)&&Other==null,"Restore split strip and exit split mode");
        SelectPage(original);Remove(tall);Remove(right);Remove(home);
        await shell.ExecuteScriptAsync("show()");await Task.Delay(350);
    }
    async Task TestTelegram(){
        var core=ui.CoreWebView2;
        var prior=Active;int before=m.Tabs.Count;
        await core.ExecuteScriptAsync("document.querySelector('#rail [data-cmd=telegram]').click()");
        await Until(()=>sidePage?.Title=="Telegram fixture"&&sidePage.View?.Visible==true);
        Check(prior==Active&&sidePage!.View!.Bounds==sideBox&&overlay.Contains(sideBox),"Telegram rail shortcut opens within overlay and preserves tab");
        Check(await core.ExecuteScriptAsync("$('#panelHead > svg path')?.getAttribute('d')===brands.telegram&&!!brands.telegram&&!!$('#rail .sel[data-cmd=telegram]')")=="true","Telegram header and active rail use the Telegram icon");
        var first=sidePage?.Core;
        Check(telegramPage==sidePage&&first!=null&&m.Tabs.Count==before,"Telegram side panel has an independent controller and no tab");
        await core.ExecuteScriptAsync("show()");
        await Until(()=>sidePage==null);
        Check(telegramPage?.Core==first&&!telegramPage!.View!.Visible&&!CanSleep(telegramPage)&&Active==prior,"Telegram stays connected without a tab when the panel closes");
        await first!.ExecuteScriptAsync("""
            document.title='(17) Telegram'
            document.body.innerHTML='<div id="LeftColumn"><div class="chat-list"><div class="Chat"><span class="fullName">Команда</span><span class="last-message">Встреча в 15:00 &lt;img&gt;</span><b data-testid="chat-unread">17</b></div><div class="Chat"><span class="fullName">Другой</span><span class="last-message">Уже прочитано</span></div></div></div>'
            """);
        await core.ExecuteScriptAsync("show('quick');$('#body [data-v=\"quickWidgets.telegram\"]').click()");
        await Until(()=>m.Get("quickWidgets","")=="telegram");
        await InboxStatus();await Task.Delay(300);
        Check(await core.ExecuteScriptAsync("$('#quick .unread')?.textContent==='17'")=="true","Background Telegram Web unread badge appears in quick access");
        Check(await core.ExecuteScriptAsync("!$('#quick .peekList')&&!$('#quick').innerText.includes('Встреча')")=="true","No message preview by default");
        await core.ExecuteScriptAsync("$('#quick [data-cmd=peekInbox]').click()");await Task.Delay(320);
        for(int i=0;i<35&&await core.ExecuteScriptAsync("!!$('#quick .peekList strong')")!="true";i++)await Task.Delay(100);
        Check(await core.ExecuteScriptAsync("$('#quick .peekList')?.innerText.includes('Встреча')&&!$('#quick .peekList').innerText.includes('прочитано')&&!$('#quick .peekList img')")=="true","Only requested unread previews are shown as plain text");
        using(var screenshot=File.Create(Path.Combine(AppContext.BaseDirectory,"telegram-widget.png")))
            await core.CapturePreviewAsync(CoreWebView2CapturePreviewImageFormat.Png,screenshot);
        await core.ExecuteScriptAsync("$('#quick .telegramCard button').click()");
        await Until(()=>sidePage==telegramPage&&telegramPage!.View!.Visible);
        Check(await core.ExecuteScriptAsync("!$('.peekList')")=="true","Leaving the widget discards the preview");
        Check(telegramPage!.Core==first&&m.Tabs.Count==before,"Unread card opens the same Telegram Web session");
        await first.ExecuteScriptAsync("document.title='Telegram fixture'");
        await core.ExecuteScriptAsync("show()");m.Prefs.Remove("quickWidgets");State(true);await Task.Delay(200);
        await core.ExecuteScriptAsync("run('telegram')");
        await Until(()=>Active.Title=="Telegram fixture"&&!Active.Busy);
        var tg=Active;int count=m.Tabs.Count;
        var site=tg.Core!;
        Check(telegramPage==null&&site==first,"Opening Telegram as a tab reuses the panel session");
        await core.ExecuteScriptAsync("run('telegram')");await Task.Delay(180);
        Check(Active==tg&&m.Tabs.Count==count&&!CanSleep(tg)&&!IsTelegram("https://web.telegram.org.example.com/"),"Telegram shortcut reuses the right tab and protects it from sleeping");
        await site.Profile.SetPermissionStateAsync(CoreWebView2PermissionKind.Notifications,"https://web.telegram.org",CoreWebView2PermissionState.Allow);
        Remove(tg);
        Check(telegramPage==tg&&!m.Tabs.Contains(tg)&&tg.Core==first&&!tg.View!.Visible,"Closing a Telegram tab parks its original WebView");
        await site.ExecuteScriptAsync("window.n=new Notification('Тест',{body:'Сообщение',tag:'test',silent:true});n.onclick=()=>window.activated=true");
        await Until(()=>notices.Count==1,5000);
        Check(notices[0].Controls.OfType<Label>().Any(l=>l.Text=="Сообщение"),"WebView2 notification produces desktop banner");
        New();var blank=Active;
        notices[0].OpenChat();await Task.Delay(300);
        Check(Active==tg&&notices.Count==0&&await site.ExecuteScriptAsync("window.activated===true")=="true","Notification click activates Telegram and reports click to the site");
        Remove(blank);m.Prefs["telegramText"]="0";
        await site.ExecuteScriptAsync("window.n2=new Notification('Тест',{body:'Секрет',tag:'second',silent:true})");
        await Until(()=>notices.Count==1,5000);
        Check(notices[0].Controls.OfType<Label>().All(l=>l.Text!="Секрет"&&l.Text!="Тест"),"Private notification hides sender and body");
        await site.ExecuteScriptAsync("n2.close()");await Until(()=>notices.Count==0,3500);
        m.Prefs.Remove("telegramText");
        await site.Profile.SetPermissionStateAsync(CoreWebView2PermissionKind.Notifications,"https://web.telegram.org",CoreWebView2PermissionState.Default);
        m.Prefs["backgroundTelegram"]="0";Remove(tg);
        Check(telegramPage==null&&tg.View==null,"Disabling Telegram background mode releases a closed tab");
        m.Prefs.Remove("backgroundTelegram");
    }
    async Task TestAssistantControls(){
        var core=ui.CoreWebView2;
        await core.ExecuteScriptAsync("show('aya')");await Task.Delay(240);
        await core.ExecuteScriptAsync("$('#question').value='выключи звук';$('#ask').click()");
        await Until(()=>Active.Muted,4000);
        Check(SelectedChat().Turns.Last().Mode=="control","Unified assistant executes local commands without a model");
        await Chat("включи звук","control");Check(!Active.Muted,"Assistant can unmute a tab");
        bool clean=false;
        fixtureChat=(messages,cancel)=>{
            clean=messages.Count==2&&messages[0].Content==ControlPrompt;
            return Task.FromResult("""{"action":"zoomIn"}""");
        };
        var before=Active.Zoom;
        await Chat("Сделай покрупнее","control");
        Check(clean&&Active.View!.ZoomFactor>before,"AI chooses an allowed action with no page or conversation data");
        await Command("zoom","0");
        var tab=Active;
        fixtureChat=(_,_)=>Task.FromResult("""{"action":"open","value":"https://unexpected.example.org/"}""");
        await Chat("привет","control");Check(tab==Active,"Model cannot inject a destination absent from the message");
        fixtureChat=(_,_)=>Task.FromResult("""{"action":"exit"}""");
        await Chat("выйди","control");Check(IsLive&&SelectedChat().Turns.Last().Answer.Contains("не выполнена"),"Unknown commands have no general dispatcher access");
        fixtureChat=null;
        await core.ExecuteScriptAsync("show()");
    }
}
