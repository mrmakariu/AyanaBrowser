using System.Text;
using System.Diagnostics;
using System.Text.Json;
using Microsoft.Web.WebView2.Core;
using Microsoft.Data.Sqlite;
namespace Ayana;

internal sealed partial class Browser
{
    const string EditorFixture="https://separate.ayana.invalid/";
    const string FixtureUrl="https://test.ayana.invalid/";
    const string StoreFixture="https://chromewebstore.google.com/detail/ayana-test/";
    const string ShortsFixture="https://www.youtube.com/shorts/ayana-local-feed";
    static void ShortsRoute(CoreWebView2 core){
        bool offline=Environment.GetEnvironmentVariable("AYANA_SHORTS_LIVE")!="1";
        if(offline)core.AddWebResourceRequestedFilter(ShortsHome,CoreWebView2WebResourceContext.Document,CoreWebView2WebResourceRequestSourceKinds.Document);
        core.AddWebResourceRequestedFilter(ShortsFixture,CoreWebView2WebResourceContext.Document,CoreWebView2WebResourceRequestSourceKinds.Document);
        core.WebResourceRequested+=(_,e)=>{
            if(e.Request.Uri!=ShortsFixture&&!(offline&&e.Request.Uri==ShortsHome))return;
            var bytes=Encoding.UTF8.GetBytes("""
                <!doctype html><meta charset="utf-8"><title>Shorts fixture</title>
                <style>body{margin:0}video{display:block;width:100%;height:100vh;background:#160e12}</style>
                <ytd-shorts>
                  <ytd-reel-video-renderer is-active style="display:block;transform:translateX(12px);overflow:hidden;width:86%;height:88vh">
                    <video muted autoplay playsinline></video>
                    <reel-action-bar-view-model>
                     <button aria-pressed="false" aria-label="Like" onclick="this.setAttribute('aria-pressed',String(this.getAttribute('aria-pressed')!=='true'))"></button>
                     <button aria-label="Comments" onclick="document.querySelector('[target-id]').setAttribute('visibility','ENGAGEMENT_PANEL_VISIBILITY_EXPANDED')"></button>
                    </reel-action-bar-view-model>
                  </ytd-reel-video-renderer>
                  <ytd-reel-video-renderer style="display:block;height:90vh;background:red">Next reel</ytd-reel-video-renderer>
                  <div style="position:fixed;inset:0;z-index:2147483647;background:#f24">YouTube controls</div>
                  <div id="navigation-button-up"><button onclick="move(-1)">↑</button></div>
                  <div id="navigation-button-down"><button onclick="move(1)">↓</button></div>
                </ytd-shorts>
                <ytd-engagement-panel-section-list-renderer target-id="engagement-panel-comments-section" visibility="ENGAGEMENT_PANEL_VISIBILITY_HIDDEN">
                    <div id="visibility-button"><button aria-label="Close" onclick="this.closest('[target-id]').setAttribute('visibility','ENGAGEMENT_PANEL_VISIBILITY_HIDDEN')">×</button></div>
                    <ytd-comments>Comments</ytd-comments>
                </ytd-engagement-panel-section-list-renderer>
                <script>
                const v=document.querySelector('video'),canvas=document.createElement('canvas'),ctx=canvas.getContext('2d')
                if(location.pathname==='/shorts/')history.replaceState({},'','/shorts/ayana-local-feed')
                window.index=1
                window.finish=()=>{v.dispatchEvent(new Event('ended'));v.dispatchEvent(new Event('ended'))}
                window.mockTime=t=>{
                  Object.defineProperty(v,'duration',{value:10,configurable:true})
                  Object.defineProperty(v,'currentTime',{value:t,configurable:true})
                  v.dispatchEvent(new Event('timeupdate'))
                }
                canvas.width=270;canvas.height=480
                function move(delta){window.index+=delta;history.pushState({},'', '/shorts/ayana-local-'+window.index)}
                setInterval(()=>{ctx.fillStyle='#653250';ctx.fillRect(0,0,270,480);ctx.fillStyle='#ffeeff';ctx.font='36px sans-serif';ctx.fillText('Short '+window.index,70,230)},75)
                v.srcObject=canvas.captureStream(12)
                </script>
                """);
            e.Response=core.Environment.CreateWebResourceResponse(new MemoryStream(bytes),200,"OK","Content-Type: text/html; charset=utf-8\r\nCache-Control: no-store");
        };
    }
    const string OnlyShort="""
        (()=>{
            const video=document.querySelector('video[data-ayana-short]:popover-open')
            if(!video||video.controls||getComputedStyle(video).objectFit!=='contain')return false
            const box=video.getBoundingClientRect()
            return !box.x&&!box.y&&box.width===innerWidth&&box.height===innerHeight&&
                [[2,2],[innerWidth/2,innerHeight/2],[innerWidth-3,innerHeight-3]].every(([x,y])=>document.elementFromPoint(x,y)===video)
        })()
        """;
    static bool Portrait(Size video)=>Math.Abs(video.Width*16-video.Height*9)<=24;
    async Task ClickShortControl(CoreWebView2 site,string action){
        var json=await site.ExecuteScriptAsync("(()=>{const r=document.querySelector('[data-short="+action+"]')?.getBoundingClientRect();return r&&[r.x+r.width/2,r.y+r.height/2]})()");
        var point=JsonSerializer.Deserialize<double[]>(json)??throw new Exception("Missing button "+action);
        foreach(var type in new[]{"mousePressed","mouseReleased"})
            await site.CallDevToolsProtocolMethodAsync("Input.dispatchMouseEvent",JsonSerializer.Serialize(new{type,x=point[0],y=point[1],button="left",clickCount=1}));
    }
    async Task TestDiscussion(Page page,bool live=false){
        var site=page.Core!;
        var size=page.View!.Size;
        var width=await site.ExecuteScriptAsync("document.querySelector('[data-ayana-short]').offsetWidth");
        await ClickShortControl(site,"comments");
        const string beside="""
            (()=>{
                const v=document.querySelector('[data-ayana-short]'),p=document.querySelector('[data-ayana-comments]:popover-open')
                if(!p||!v)return false
                const r=p.getBoundingClientRect()
                return Math.abs(v.getBoundingClientRect().right-r.left)<2&&r.width>150&&r.height===innerHeight&&
                    p.contains(document.elementFromPoint(innerWidth-20,innerHeight/2))&&!!p.querySelector('ytd-comments')
            })()
            """;
        for(int i=0;i<60&&await site.ExecuteScriptAsync(beside)!="true";i++)await Task.Delay(150);
        if(await site.ExecuteScriptAsync(beside)!="true")Program.Report("Discussion "+await site.ExecuteScriptAsync("""
            ({width:innerWidth,video:document.querySelector('[data-ayana-short]')?.offsetWidth,
              panels:[...document.querySelectorAll('[target-id*="comments"]')].map(n=>[n.getAttribute('visibility'),n.getBoundingClientRect().toJSON(),n.matches(':popover-open')]),
              hit:document.elementFromPoint(innerWidth-20,innerHeight/2)?.localName})
            """));
        Check(page.View.Width>size.Width&&page.View.Height==size.Height&&await site.ExecuteScriptAsync(beside)=="true"&&
            await site.ExecuteScriptAsync("document.querySelector('[data-ayana-short]').offsetWidth")==width,"YouTube comments on the right preserve video width and height");
        if(live){
            await Task.Delay(1200);
            Program.Report("Visible comment count "+await site.ExecuteScriptAsync("document.querySelectorAll('[data-ayana-comments] ytd-comment-thread-renderer').length"));
        }else{
            await site.ExecuteScriptAsync("document.querySelector('[data-ayana-comments]').dispatchEvent(new WheelEvent('wheel',{deltaY:90,bubbles:true,cancelable:true}))");
            Check(await site.ExecuteScriptAsync("window.index===1")=="true","Scrolling comments does not skip a Short");
        }
        if(!live&&page==shortsSidePage)
            await site.ExecuteScriptAsync("document.querySelector('[data-ayana-comments] #visibility-button button').click()");
        else await ClickShortControl(site,"comments");
        for(int i=0;i<30&&page.View.Size!=size;i++)await Task.Delay(100);
        await Task.Delay(240);
        Check(page.View.Size==size&&await site.ExecuteScriptAsync("!document.querySelector('[data-ayana-comments]')&&"+OnlyShort)=="true","Close comments without changing the clip");
    }
    async Task TestLiveShorts(){
        var shell=ui.CoreWebView2;
        await shell.ExecuteScriptAsync("document.querySelector('#rail [data-panel=shortsSide]').click()");
        await Until(()=>shortsSidePage?.Core!=null,30000);
        var page=shortsSidePage!;
        var site=page.Core!;
        site.IsMuted=true;
        const string visible="""
            [...document.querySelectorAll('video')].filter(v=>v.readyState>=2&&v.getBoundingClientRect().height>0&&v.getBoundingClientRect().top<innerHeight*.6&&v.getBoundingClientRect().bottom>innerHeight*.4).sort((a,b)=>a.paused-b.paused)[0]
            """;
        for(int i=0;i<80;i++){
            await Task.Delay(750);
            if(i%8==4)Program.Report("Live feed "+await site.ExecuteScriptAsync("({path:location.pathname.split('/')[1],player:!!document.querySelector('ytd-shorts'),videos:[...document.querySelectorAll('video')].map(v=>({r:v.readyState,p:v.paused,t:Math.round(v.currentTime),y:Math.round(v.getBoundingClientRect().top),h:v.clientHeight,error:v.error?.code}))})")+" "+page.Error+" busy="+page.Busy+" clip="+IsShorts(page.Url));
            if(!page.Busy&&IsShorts(page.Url)&&await site.ExecuteScriptAsync("!!("+visible+")")=="true")break;
            if(i==32||i==78){
                var status=await site.ExecuteScriptAsync("""
                  (()=>{const v=[...document.querySelectorAll('video')].find(v=>v.clientHeight)
                    return {message:document.querySelector('.ytp-error-content-wrap,.ytp-error,.yt-playability-error-supported-renderers,yt-playability-error-supported-renderers')?.textContent?.trim().slice(0,125),
                      media:!!v?.currentSrc, state:v?.networkState,dialog:!!document.querySelector('[role=dialog]:not([hidden])')}
                  })()
                  """);
                Program.Report("YouTube status "+status);
                if(i==32&&IsShorts(page.Url)&&status.Contains("\"state\":0"))
                    await StepShort(1,page);
            }
        }
        Check(page.View!.Visible&&page.Error==""&&IsShorts(page.Url)&&await site.ExecuteScriptAsync("!!("+visible+")")=="true","Live Shorts feed loads in the sidebar");
        Check(await site.ExecuteScriptAsync(OnlyShort)=="true","Live video fills the sidebar with no YouTube overlays");
        await TestDiscussion(page,true);
        await shell.ExecuteScriptAsync("document.querySelector('#body [data-pref=autoShorts]').click()");
        await Until(()=>m.On("autoShorts"));await Task.Delay(900);
        var url=page.Url;
        Program.Report("Live player "+await site.ExecuteScriptAsync("(()=>{const v="+visible+"; if(!v||!Number.isFinite(v.duration)||v.closest('.ad-showing'))return false;v.muted=true;v.play().catch(()=>{});v.currentTime=Math.max(0,v.duration-2.5);return {duration:v.duration,loop:v.loop,width:v.clientWidth,height:v.clientHeight}})()"));
        for(int i=0;i<60&&url==page.Url;i++)await Task.Delay(250);
        Program.Report("Player after "+await site.ExecuteScriptAsync("(()=>{const v="+visible+";return v&&{time:v.currentTime,paused:v.paused,ended:v.ended}})()"));
        Check(IsShorts(page.Url)&&page.Url!=url,"Live Shorts feed advances after a playing clip");
        bool playing=false;
        for(int i=0;i<50&&!playing;i++){
            await Task.Delay(350);
            playing=await site.ExecuteScriptAsync("(()=>{const v="+visible+";return !!v&&!v.paused&&v.currentTime>0})()")=="true";
        }
        Check(playing,"Next visible Short starts playing");
        Check(await site.ExecuteScriptAsync(OnlyShort)=="true","The next live Short also fills the video area");
        await shell.ExecuteScriptAsync("show()");
        await Until(()=>shortsSidePage==null);
    }
    async Task TestShorts(){
        var original=Active;
        New(ShortsFixture);
        var page=Active;
        await Until(()=>page.Core!=null&&!page.Busy&&page.Title=="Shorts fixture");
        var site=page.Core!;
        for(int i=0;i<60&&await site.ExecuteScriptAsync("document.querySelector('video').readyState>=2")!="true";i++)await Task.Delay(100);
        await ToggleMini(page);
        await Task.Delay(480);
        Check(shortsWindow is {Visible:true,TopMost:true}&&page.View?.Parent==shortsWindow&&page.Core==site&&
            !CanSleep(page)&&miniPage==page,"Shorts popout reuses a live video in a floating window");
        Check(await ui.CoreWebView2.ExecuteScriptAsync("!!document.querySelector('.shortsAway [data-cmd=returnVideo]')")=="true","Return to Shorts from the original tab");
        var win=shortsWindow!;
        Check(win.FormBorderStyle==FormBorderStyle.None&&shortsAutoBox is {Visible:true}&&win.Controls.Count==2&&
            shortsAutoBox.Parent!.Controls.Count==1&&page.View!.Top==0&&page.View.Bottom==shortsAutoBox.Parent.Top&&
            page.View.Width==win.ClientSize.Width&&Portrait(page.View.Size),"Borderless 9:16 popout with a single switch");
        Check(await site.ExecuteScriptAsync(OnlyShort)=="true","Popout video covers the feed and page controls");
        Check(await site.ExecuteScriptAsync("v.click();v.paused")=="true","Click the video to pause without bringing back site controls");
        await site.ExecuteScriptAsync("v.click()");await Task.Delay(240);
        Check(await site.ExecuteScriptAsync("!v.paused&&"+OnlyShort)=="true","Click the video again to resume");
        await TestDiscussion(page);
        await ClickShortControl(site,"next");await Task.Delay(500);
        Check(await site.ExecuteScriptAsync("window.index===2")=="true","Shorts next action");
        SelectPage(original);await Task.Delay(350);
        Check(page.View!.Visible&&page.View.Parent==win&&!CanSleep(page)&&await site.ExecuteScriptAsync("!document.hidden")=="true","Shorts stay visible across tab changes");
        await ClickShortControl(site,"previous");await Task.Delay(550);
        Check(await site.ExecuteScriptAsync("window.index===1")=="true","Shorts previous action in background");
        await site.ExecuteScriptAsync("document.body.dispatchEvent(new WheelEvent('wheel',{deltaY:100,bubbles:true,cancelable:true}))");
        await Task.Delay(500);
        Check(await site.ExecuteScriptAsync("window.index===2")=="true","Shorts wheel scrolling");
        await site.ExecuteScriptAsync("document.body.dispatchEvent(new KeyboardEvent('keydown',{key:'ArrowUp',bubbles:true,cancelable:true}))");
        await Task.Delay(450);
        Check(await site.ExecuteScriptAsync("window.index===1")=="true","Shorts keyboard navigation");
        SelectPage(page);await Task.Delay(200);
        await ui.CoreWebView2.ExecuteScriptAsync("document.querySelector('.shortsAway [data-cmd=returnVideo]').click()");await Task.Delay(350);
        Check(shortsWindow==null&&miniPage==null&&page.View.Parent==this&&page.Core==site&&Active==page&&
            await site.ExecuteScriptAsync("!v.paused&&!v.hasAttribute('popover')&&!v.hasAttribute('data-ayana-short')&&window.index===1")=="true","Return from popout without a reload");
        await ToggleMini(page);
        shortsWindow!.Close();await Task.Delay(250);
        Check(page.View.Parent==this&&shortsPage==null&&miniPage==null&&!IsShorts("https://www.youtube.com.fake/shorts/test"),"Closing Shorts window restores the original controller");
        Remove(page);SelectPage(original);await Task.Delay(200);
        await TestShortsSide();
    }
    async Task TestShortsSide(){
        var shell=ui.CoreWebView2;
        var prior=Active;
        var count=m.Tabs.Count;
        var before=prior.View?.Bounds;
        const string rail="document.querySelector('#rail [data-panel=shortsSide]').click()";
        await shell.ExecuteScriptAsync(rail);
        await Until(()=>shortsSidePage?.Core!=null&&shortsSidePage.Title=="Shorts fixture"&&!shortsSidePage.Busy&&shortsSidePage.View!.Visible,30000);
        var feed=shortsSidePage!;var site=feed.Core!;
        for(int i=0;i<70&&await site.ExecuteScriptAsync("v.readyState>=2")!="true";i++)await Task.Delay(100);
        Check(Active==prior&&prior.View?.Bounds==before&&m.Tabs.Count==count&&feed.View!.Bounds==sideBox&&overlay.Contains(sideBox)&&sidePage==feed,"Shorts rail opens alongside the current page with no tab or page resize");
        Check(!m.On("autoShorts")&&await shell.ExecuteScriptAsync("!$('#body [data-pref=autoShorts]').checked&&$('#drawer').classList.contains('leftDrawer')")=="true","Auto-scroll defaults off on the rail side");
        await Task.Delay(200);
        Check(Portrait(sideBox.Size)&&await shell.ExecuteScriptAsync("""
            !$('#panelHead').offsetHeight&&!$('#drawer button')&&$('#drawer').querySelectorAll('input').length===1&&
            $('#shortsSpace').offsetHeight+$('.shortsControls').offsetHeight===$('#drawer').clientHeight
            """)=="true","Sidebar fits one 9:16 player and only the auto-scroll switch");
        Check(await site.ExecuteScriptAsync(OnlyShort)=="true","No page chrome or next card at any edge");
        await site.ExecuteScriptAsync("(()=>{const s=document.querySelector('[data-ayana-layer=sound] input');s.value=44;s.dispatchEvent(new Event('input'))})()");
        Check(await site.ExecuteScriptAsync("v.volume===0.44&&!v.muted")=="true","Shorts range changes video volume");
        await ClickShortControl(site,"sound");
        Check(await site.ExecuteScriptAsync("v.muted")=="true","Shorts mute button silences the current video");
        await ClickShortControl(site,"sound");
        Check(await site.ExecuteScriptAsync("!v.muted&&v.volume===0.44")=="true","Shorts unmute restores previous volume");
        await ClickShortControl(site,"like");await Task.Delay(200);
        Check(await site.ExecuteScriptAsync("document.querySelector('[data-short=like]').getAttribute('aria-pressed')==='true'&&!!document.querySelector('reel-action-bar-view-model [aria-pressed=true]')")=="true","Like invokes the active reel button and reflects its state");
        await ClickShortControl(site,"share");await Task.Delay(200);
        Check(await site.ExecuteScriptAsync("document.querySelector('[data-ayana-layer=share] input')?.value===location.origin+location.pathname")=="true","Share opens the current Short link");
        await ClickShortControl(site,"cancel");
        await TestDiscussion(feed);
        var initial=sideBox;
        await shell.ExecuteScriptAsync("$('#drawer').style.width='180px';layout()");
        await Task.Delay(360);
        Check(sideBox.Width<initial.Width&&Portrait(sideBox.Size)&&feed.View!.Bounds==sideBox&&await site.ExecuteScriptAsync(OnlyShort)=="true","Resize the sidebar without squeezing the clip");
        await shell.ExecuteScriptAsync("$('#drawer').style.width='1500px';layout()");
        await Task.Delay(360);
        Check(sideBox.Width>initial.Width/2&&Portrait(sideBox.Size)&&overlay.Bottom<=viewport.Bottom&&await shell.ExecuteScriptAsync("$('.shortsControls').getBoundingClientRect().bottom<=innerHeight")=="true","Tall sidebar keeps its switch in view");
        await shell.ExecuteScriptAsync("restorePaneSize();layout()");
        await Task.Delay(340);
        await site.ExecuteScriptAsync("mockTime(9.8);finish()");await Task.Delay(420);
        Check(await site.ExecuteScriptAsync("window.index===1")=="true","No automatic advance while disabled");
        await shell.ExecuteScriptAsync("$('#body [data-pref=autoShorts]').click()");
        await Until(()=>m.On("autoShorts"));await Task.Delay(350);
        await site.ExecuteScriptAsync("finish()");await Task.Delay(500);
        Check(await site.ExecuteScriptAsync("window.index===2")=="true","Two ended notifications advance the sidebar once");
        await site.ExecuteScriptAsync("mockTime(9.9);mockTime(0.02)");await Task.Delay(500);
        Check(await site.ExecuteScriptAsync("window.index===3")=="true","Loop wrap advances one Short without an ended event");
        await site.ExecuteScriptAsync("v.pause();mockTime(9.9);mockTime(0.1)");await Task.Delay(330);
        Check(await site.ExecuteScriptAsync("window.index===3")=="true","Paused Shorts do not auto-scroll");
        await site.ExecuteScriptAsync("v.play();document.body.classList.add('ad-showing')");await Task.Delay(250);
        await site.ExecuteScriptAsync("finish()");await Task.Delay(400);
        Check(await site.ExecuteScriptAsync("document.body.classList.remove('ad-showing');window.index===3")=="true","Ignore ad playback in Shorts");
        await site.ExecuteScriptAsync("v.dispatchEvent(new WheelEvent('wheel',{deltaY:-100,bubbles:true,cancelable:true}))");await Task.Delay(510);
        Check(await site.ExecuteScriptAsync("window.index===2")=="true","Shorts sidebar wheel over video");
        using(var screenshot=File.Create(Path.Combine(AppContext.BaseDirectory,"shorts-sidebar.png")))
            await shell.CapturePreviewAsync(CoreWebView2CapturePreviewImageFormat.Png,screenshot);
        using(var screenshot=File.Create(Path.Combine(AppContext.BaseDirectory,"shorts-video.png")))
            await site.CapturePreviewAsync(CoreWebView2CapturePreviewImageFormat.Png,screenshot);
        await site.ExecuteScriptAsync("""
            (async()=>{
               const [a,b]=document.querySelectorAll('ytd-reel-video-renderer')
               const next=document.createElement('video');next.muted=true;next.srcObject=v.srcObject
               b.append(next);window.nextShort=next
               a.removeAttribute('is-active');b.setAttribute('is-active','');await next.play()
            })()
            """);
        for(int i=0;i<50&&await site.ExecuteScriptAsync("window.nextShort?.matches(':popover-open')")!="true";i++)await Task.Delay(100);
        Check(await site.ExecuteScriptAsync("!v.hasAttribute('popover')&&nextShort.matches(':popover-open')&&"+OnlyShort)=="true","Changing the active reel transfers the video layer");
        await site.ExecuteScriptAsync("""
            nextShort.parentNode.removeAttribute('is-active');v.parentNode.setAttribute('is-active','');nextShort.pause();nextShort.remove()
            """);
        await Task.Delay(280);
        Check(await site.ExecuteScriptAsync("v.matches(':popover-open')&&"+OnlyShort)=="true","Previous reel can take the layer back");
        await shell.ExecuteScriptAsync("$('.shortsControls').dispatchEvent(new MouseEvent('contextmenu',{bubbles:true,cancelable:true}))");
        await Until(()=>shortsSidePage==null&&Active==feed&&sidePage==null);
        await Task.Delay(420);
        Check(m.Tabs.Count==count+1&&feed.Core==site&&feed.View!.Visible&&await shell.ExecuteScriptAsync("!panel&&$('#addressTools [data-cmd=toggleShortsAuto]').getAttribute('aria-pressed')==='true'")=="true","Open sidebar feed as a regular tab with its original controller and preference");
        Check(await site.ExecuteScriptAsync("!v.hasAttribute('popover')&&!v.hasAttribute('data-ayana-short')&&!v.paused")=="true","Moving to a tab restores the normal feed without interruption");
        await site.ExecuteScriptAsync("finish()");await Task.Delay(470);
        Check(await site.ExecuteScriptAsync("window.index===3")=="true","Auto-scroll works in an ordinary tab");
        SelectPage(prior);await Task.Delay(600);
        await site.ExecuteScriptAsync("finish()");await Task.Delay(400);
        Check(await site.ExecuteScriptAsync("document.hidden&&window.index===3")=="true","A hidden tab cannot change the feed");
        SelectPage(feed);await Task.Delay(350);await ToggleMini(feed);await Task.Delay(400);
        Check(shortsAutoBox?.Checked==true&&miniPage==feed,"Shorts mini-player reflects the shared preference");
        await site.ExecuteScriptAsync("finish()");await Task.Delay(450);
        Check(await site.ExecuteScriptAsync("window.index===4")=="true","Shorts mini-player advances on playback end");
        ReturnShorts();await Task.Delay(300);
        await shell.ExecuteScriptAsync("$('#addressTools [data-cmd=toggleShortsAuto]').click()");
        await Until(()=>!m.On("autoShorts"));await Task.Delay(250);
        await site.ExecuteScriptAsync("finish()");await Task.Delay(350);
        Check(await site.ExecuteScriptAsync("window.index===4")=="true","Disable auto-scroll in the address bar without a reload");
        SelectPage(prior);Remove(feed);
        await shell.ExecuteScriptAsync(rail);
        await Until(()=>shortsSidePage?.Core!=null&&shortsSidePage.Title=="Shorts fixture"&&!shortsSidePage.Busy,30000);
        var next=shortsSidePage!;
        var real=next.Core!;
        SetAutoShorts(true);
        // Record this test canvas as finite WebM. Exercise the native ended
        // event without changing any media properties on this new document.
        await real.ExecuteScriptAsync("""
            (()=>{const recording=new MediaRecorder(v.srcObject,{mimeType:'video/webm;codecs=vp8'})
              recording.ondataavailable=event=>{
                v.srcObject=null
                v.addEventListener('ended',()=>window.didEnd=true,{once:true})
                v.src=URL.createObjectURL(event.data);v.play()
              }
              recording.start();setTimeout(()=>recording.stop(),1500)
            })()
            """);
        for(int i=0;i<120&&await real.ExecuteScriptAsync("window.didEnd&&window.index===2")!="true";i++)await Task.Delay(100);
        Check(await real.ExecuteScriptAsync("window.didEnd&&v.ended&&window.index===2")=="true","Real WebM playback end advances one Short");
        SetAutoShorts(false);
        await shell.ExecuteScriptAsync(rail);await Until(()=>shortsSidePage==null);
        Check(next.View==null&&sidePage==null&&Active==prior&&m.Tabs.Count==count,"Dismissing Shorts frees the player and retains the original tab");
        m.Prefs.Remove("autoShorts");State(true);
    }
    void TestRoutes(CoreWebView2 core){
        ShortsRoute(core);
        WorkspaceRoutes(core);
        const string embedded="https://embedded.ayana.invalid/sample";
        core.AddWebResourceRequestedFilter(embedded,CoreWebView2WebResourceContext.Document,CoreWebView2WebResourceRequestSourceKinds.Document);
        core.WebResourceRequested+=(_,e)=>{
            if(e.Request.Uri!=embedded)return;
            var content=Encoding.UTF8.GetBytes("""
                <!doctype html><meta charset="utf-8"><video muted autoplay playsinline></video>
                <script>
                const v=document.querySelector('video'),canvas=document.createElement('canvas'),ctx=canvas.getContext('2d')
                canvas.width=400;canvas.height=225;ctx.fillStyle='#594265'
                setInterval(()=>ctx.fillRect(0,0,400,225),90)
                v.srcObject=canvas.captureStream(10)
                </script>
                """);
            e.Response=core.Environment.CreateWebResourceResponse(new MemoryStream(content),200,"OK","Content-Type: text/html; charset=utf-8");
        };
        core.AddWebResourceRequestedFilter(StoreFixture+"*",CoreWebView2WebResourceContext.Document,CoreWebView2WebResourceRequestSourceKinds.Document);
        core.WebResourceRequested+=(_,e)=>{
            if(!e.Request.Uri.StartsWith(StoreFixture,StringComparison.Ordinal))return;
            var content=Encoding.UTF8.GetBytes("<!doctype html><meta charset=utf-8><title>Store fixture</title><button style='width:200px;height:60px' onclick='document.title=123'>Установить</button>");
            e.Response=core.Environment.CreateWebResourceResponse(new MemoryStream(content),200,"OK","Content-Type: text/html; charset=utf-8");
        };
        core.DownloadStarting+=(_,e)=>{
            var target=e.DownloadOperation.Uri;
            if(target!=FixtureUrl+"attachment"&&target!=FixtureUrl+"direct")return;
            e.ResultFilePath=Path.Combine(dir,target.EndsWith("direct")?"ayana-direct.txt":"ayana-sample.txt");
        };
        core.AddWebResourceRequestedFilter(EditorFixture+"*",CoreWebView2WebResourceContext.All,CoreWebView2WebResourceRequestSourceKinds.All);
        core.AddWebResourceRequestedFilter(FixtureUrl+"*",CoreWebView2WebResourceContext.All,CoreWebView2WebResourceRequestSourceKinds.All);
        core.WebResourceRequested+=(_,e)=>{
            if(!e.Request.Uri.StartsWith(FixtureUrl)&&!e.Request.Uri.StartsWith(EditorFixture))return;
            if(e.Request.Uri==FixtureUrl+"attachment"||e.Request.Uri==FixtureUrl+"direct"){
                e.Response=core.Environment.CreateWebResourceResponse(new MemoryStream("Ayana download test"u8.ToArray()),200,"OK",
                    "Content-Length: 19\r\nContent-Disposition: attachment; filename=\"ayana-sample.txt\"\r\nContent-Type: application/octet-stream");
                return;
            }
            if(e.Request.Uri==FixtureUrl+"hold"){
                var media=Encoding.UTF8.GetBytes("""
                    <!doctype html><title>Loaded in background</title>
                    <video id="clip" muted playsinline></video>
                    <audio id="audio"></audio>
                    <iframe src="https://embedded.ayana.invalid/sample"></iframe>
                    <script>
                    const canvas=document.createElement('canvas'),ctx=canvas.getContext('2d')
                    setInterval(()=>ctx.fillRect(0,0,100,100),45)
                    clip.srcObject=canvas.captureStream(20)
                    clip.play().then(()=>window.resumed=true)
                    window.sound=new AudioContext()
                    sound.resume()
                    const output=sound.createMediaStreamDestination()
                    sound.createOscillator().connect(output)
                    audio.srcObject=output.stream
                    audio.play().then(()=>window.audioStarted=true)
                    </script>
                    """);
                e.Response=core.Environment.CreateWebResourceResponse(new MemoryStream(media),200,"OK","Content-Type: text/html; charset=utf-8");return;
            }
            var content=Encoding.UTF8.GetBytes("<!doctype html><meta charset=utf-8><title>Ayana web test</title><article style='height:700px'>Local page "+new Uri(e.Request.Uri).AbsolutePath+"</article><script>localStorage.setItem('test','session');document.cookie='ayana=1;SameSite=Strict;Secure'</script>");
            e.Response=core.Environment.CreateWebResourceResponse(new MemoryStream(content),200,"OK","Content-Type: text/html; charset=utf-8");
        };
    }
    static void Check(bool ok,string label){
        if(!ok)throw new Exception(label);
        Program.Report("PASS "+label);
    }
    static async Task Until(Func<bool> cond,int ms=13000,[System.Runtime.CompilerServices.CallerMemberName]string caller="",[System.Runtime.CompilerServices.CallerLineNumber]int line=0){
        var sw=Stopwatch.StartNew();
        while(!cond()&&sw.ElapsedMilliseconds<ms)await Task.Delay(60);
        if(!cond())throw new TimeoutException($"{caller} line {line}, waited {ms} ms");
    }
    int[] Pids(){
        var ids=new HashSet<int>{Environment.ProcessId};
        if(engine?.IsCompletedSuccessfully==true)foreach(var p in engine.Result.GetProcessInfos())ids.Add(p.ProcessId);
        return ids.ToArray();
    }
    async Task Sample(string label){
        await Task.Delay(850);
        var ids=Pids();
        var ps=ids.Select(i=>{try{return Process.GetProcessById(i);}catch{return null;}}).Where(p=>p!=null).ToArray();
        double Cpu(){double secs=0;foreach(var p in ps)try{secs+=p!.TotalProcessorTime.TotalSeconds;}catch{}return secs;}
        var before=Cpu();var sw=Stopwatch.StartNew();await Task.Delay(2000);
        Program.Report($"MEASURE {label} | PIDs={ids.Length} | working set (sum, MiB)={ids.Sum(Memory)} | idle CPU % (2s, all logical cores)={(Cpu()-before)*100/sw.Elapsed.TotalSeconds/Environment.ProcessorCount:F2}");
        foreach(var p in ps)p?.Dispose();
    }
    async Task TestOperaImport(){
        var fixture=Directory.CreateDirectory(Path.Combine(dir,"Opera GX Stable","Default")).FullName;
        var file=Path.Combine(fixture,"History");
        File.WriteAllText(Path.Combine(fixture,"Bookmarks"),"""{"roots":{"bar":{"children":[{"url":"https://bookmark.test/","name":"GX"}]}}}""");
        using var owner=new SqliteConnection(new SqliteConnectionStringBuilder{DataSource=file,Pooling=false}.ToString());
        owner.Open();
        using var statement=owner.CreateCommand();
        void Run(string sql){statement.CommandText=sql;statement.ExecuteNonQuery();}
        Run("PRAGMA journal_mode=TRUNCATE; PRAGMA locking_mode=EXCLUSIVE; create table urls(title,url,last_visit_time); insert into urls values('Example','https://visited.test/',13300000000000000);");
        bool locked=false;
        try{
            using var reader=new SqliteConnection(new SqliteConnectionStringBuilder{DataSource=file,Pooling=false,Mode=SqliteOpenMode.ReadOnly,DefaultTimeout=1}.ToString());
            reader.Open();using var q=reader.CreateCommand();q.CommandText="select 1 from urls";q.ExecuteScalar();
        }catch(SqliteException ex)when(ex.SqliteErrorCode==5){locked=true;}
        Check(locked,"Reproduced SQLite error 5 on Opera GX fixture");
        byte[] ReadFixture(){
            using var input=new FileStream(file,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete);
            var bytes=new byte[input.Length];input.ReadExactly(bytes);return bytes;
        }
        var before=ReadFixture();
        sources=[new("Opera GX · Default",fixture,false)];
        var shell=ui.CoreWebView2;
        await shell.ExecuteScriptAsync("show('sources')");
        await Until(()=>candidatesSource==sources[0],10000);
        await Task.Delay(250);
        await shell.ExecuteScriptAsync("document.querySelector('#iHistory').checked=true;document.querySelector('[data-cmd=migrate]').click()");
        await Until(()=>!migrating&&m.History.Count==1);
        await Task.Delay(150);
        Check(m.Marks.Single().Url=="https://bookmark.test/"&&m.History.Single().Url=="https://visited.test/","Wizard imports both bookmarks and history with an exclusive lock");
        Check(await shell.ExecuteScriptAsync("document.querySelector('#progress').value===100 && document.querySelector('#migrationResult').textContent.includes('История')")== "true","Wizard shows separate results");
        Check(before.SequenceEqual(ReadFixture()),"Source remains byte-identical");
        await Migrate("0",true,true);
        Check(m.Marks.Count==1&&m.History.Count==1,"Repeat import skips duplicates");
        m.Marks.Clear();m.History.Clear();
        Run("begin exclusive; insert into urls values('Draft','https://pending.test/',13300000000000001);");
        await Migrate("0",true,true);
        await Task.Delay(150);
        Check(m.Marks.Count==1&&m.History.Count==0&&await shell.ExecuteScriptAsync("document.querySelector('#migrationResult').textContent.includes('Полностью закройте Opera GX')")=="true","Active transaction: no unsafe history, bookmarks retained and retry guidance shown");
        Run("rollback;");
        await Migrate("0",false,true);
        Check(m.History.Single().Url=="https://visited.test/","History retry after rollback");
        m.Marks.Clear();m.History.Clear();sources.Clear();
        await shell.ExecuteScriptAsync("show()");
        State(true);
    }
    async Task CheckFailures(){
        var page=Active;
        var c=ui.CoreWebView2;
        page.StartNavigation(2);
        page.StartNavigation(5);
        Check(!page.CompleteNavigation(2,false,200,CoreWebView2WebErrorStatus.ConnectionAborted)&&page.Busy&&page.Error=="","Stale ConnectionAborted ignored while latest page loads");
        page.Error="stale";
        Check(page.CompleteNavigation(5,true,200,CoreWebView2WebErrorStatus.Unknown)&&!page.Busy&&page.Error=="","Successful navigation clears old errors");
        Check(!page.CompleteNavigation(2,false,200,CoreWebView2WebErrorStatus.ConnectionAborted)&&page.Error=="","Late stale completion cannot cover loaded page");
        page.StartNavigation(6);
        page.CompleteNavigation(6,false,0,CoreWebView2WebErrorStatus.CertificateExpired);
        Check(page.Error=="","Native certificate warning preserved");
        page.StartNavigation(7);page.HasSiteDocument=true;
        page.CompleteNavigation(7,false,404,CoreWebView2WebErrorStatus.Unknown);
        Check(page.Error=="","Site-supplied HTTP error page preserved");
        page.Url=FixtureUrl+"recover";
        foreach(var (reason,art) in new[]{
            (CoreWebView2WebErrorStatus.ConnectionAborted,"offline"),
            (CoreWebView2WebErrorStatus.HostNameNotResolved,"searching"),
            (CoreWebView2WebErrorStatus.Timeout,"waiting"),
            (CoreWebView2WebErrorStatus.ErrorHttpInvalidServerResponse,"repair")}){
            page.StartNavigation(9);
            page.CompleteNavigation(9,false,0,reason);
            State();await Task.Delay(420);
            var displayed=await c.ExecuteScriptAsync("!!document.querySelector('#error:not([hidden]) .lost-sprite."+art+"') && document.querySelector('#error .lost-code').textContent==='"+reason+"'");
            Check(displayed=="true","Error illustration: "+reason);
            using var png=File.Create(Path.Combine(AppContext.BaseDirectory,"error-"+art+".png"));
            await c.CapturePreviewAsync(CoreWebView2CapturePreviewImageFormat.Png,png);
        }
        var second=new Page{Url=FixtureUrl+"second",Space=m.Space,Error="Timeout"};
        m.Tabs.Add(second);split=second.Id;State();await Task.Delay(350);
        Check(await c.ExecuteScriptAsync("!!document.querySelector('#other-error:not([hidden]) .waiting') && document.querySelector('#error').clientWidth < document.querySelector('#stage').clientWidth*0.51")=="true","Independent split error views");
        using(var png=File.Create(Path.Combine(AppContext.BaseDirectory,"error-split.png")))
            await c.CapturePreviewAsync(CoreWebView2CapturePreviewImageFormat.Png,png);
        split="";m.Tabs.Remove(second);m.Prefs["mascot"]="0";State(true);await Task.Delay(200);
        Check(await c.ExecuteScriptAsync("!document.querySelector('#error .lost-sprite') && !!document.querySelector('#error button')")=="true","Mascot off leaves recovery controls");
        m.Prefs.Remove("mascot");State(true);await Task.Delay(150);
        await c.ExecuteScriptAsync("document.querySelector('#error [data-cmd=retry]').click()");
        await Until(()=>page.Core!=null&&!page.Busy&&page.Title=="Ayana web test",20000);
        Check(page.Error==""&&page.View!.Visible,"Retry button restores working page");
        Navigate("");m.History.Clear();m.Visits=0;State(true);
    }
    async Task CheckYoutube(){
        New("https://www.youtube.com/");
        foreach(var action in new[]{"open","reload"}){
            var page=Active;
            ulong previous=page.NavigationId;
            if(action=="reload")await Command("reload","");
            await Until(()=>page.Core!=null&&page.NavigationId!=0&&(action=="open"||previous!=page.NavigationId)&&!page.Busy,60000);
            await Task.Delay(1600);
            await Until(()=>!page.Busy,30000);
            var evidence=await page.Core!.ExecuteScriptAsync("({app:!!document.querySelector('ytd-app'),header:!!document.querySelector('ytd-masthead'),links:document.links.length,state:document.readyState})");
            Program.Report($"YouTube {action} visible={page.View?.Visible} error={page.Error} {evidence}");
            Check(page.View?.Visible==true&&page.Error==""&&evidence.Contains("\"app\":true")&&evidence.Contains("\"header\":true"),"YouTube "+action);
        }
    }
    static void CreateTestExtension(string extDir){
        File.WriteAllText(Path.Combine(extDir,"manifest.json"),"""{"manifest_version":3,"name":"Ayana Smoke","version":"1.0","permissions":["tabs"],"action":{"default_popup":"popup.html"},"options_page":"settings.html","content_scripts":[{"matches":["https://test.ayana.invalid/*"],"js":["ok.js"]}]}""");
        File.WriteAllText(Path.Combine(extDir,"popup.html"),"""<!doctype html><style>body{width:236px;margin:0;background:#292929}button{width:220px;height:31px;display:block;margin:auto}main{display:grid;gap:5px;padding:8px}</style><main><button>Test</button><button>Two</button><button>Three</button><button>Four</button><button>Five</button><button>Six</button></main><script src="panel.js"></script>""");
        File.WriteAllText(Path.Combine(extDir,"settings.html"),"<b>Settings</b>");
        File.WriteAllText(Path.Combine(extDir,"panel.js"),"document.querySelector('button').onclick=()=>document.title='Clicked'");
        File.WriteAllText(Path.Combine(extDir,"ok.js"),"document.documentElement.dataset.ayanaExtension='passed'");
    }
    async Task TestBrowser(){
        try{
            Program.Report($"START {DateTime.Now:s} | WebView2 {CoreWebView2Environment.GetAvailableBrowserVersionString()} | UI ready (ms)={Program.Watch.ElapsedMilliseconds}");
            await Task.Delay(950);
            var core=ui.CoreWebView2;
            if(Environment.GetEnvironmentVariable("AYANA_PERSONAL_TEST")=="1"){
                await TestPersonal();
                Navigate(FixtureUrl+"one");await Until(()=>Active.Core!=null&&!Active.Busy&&Active.Title=="Ayana web test");
                await Task.Delay(350);
                await TestRailAndPlayer();await TestShorts();Program.Report("DONE PERSONAL");return;
            }
            if(Environment.GetEnvironmentVariable("AYANA_MEMORY_TEST")=="1"){
                await MeasureSession();Program.Report("DONE MEMORY");return;
            }
            if(Environment.GetEnvironmentVariable("AYANA_WIDGET_TEST")=="1"){
                await TestWorkspace();Program.Report("DONE WIDGETS");return;
            }
            if(Environment.GetEnvironmentVariable("AYANA_FOCUS_TEST")=="1"){
                await TestHeldTab();await TestWorkspace();Program.Report("DONE FOCUS");return;
            }
            if(Environment.GetEnvironmentVariable("AYANA_TRANSLATION_TEST")=="1"){
                await TestHistoryIcons();await TestLongTranslations();Program.Report("DONE TRANSLATIONS");return;
            }
            if(Environment.GetEnvironmentVariable("AYANA_SHORTS_LIVE")=="1"){
                await TestLiveShorts();Program.Report("DONE LIVE SHORTS");return;
            }
            if(Environment.GetEnvironmentVariable("AYANA_SHORTS_TEST")=="1"){
                await TestShorts();Program.Report("DONE SHORTS");return;
            }
            if(Environment.GetEnvironmentVariable("AYANA_POPUP_TEST")=="1"){
                var folder=Path.Combine(dir,"Popup");Directory.CreateDirectory(folder);
                CreateTestExtension(folder);
                var sample=await (await Profile()).AddBrowserExtensionAsync(folder);
                m.ExtensionFolders[sample.Id]=folder;
                Navigate(FixtureUrl+"one");
                await Until(()=>Active.Core!=null&&!Active.Busy&&Active.Title=="Ayana web test");
                await CheckButtons(sample.Id,true);
                Program.Report("DONE POPUP");return;
            }
            if(Environment.GetEnvironmentVariable("AYANA_ART_TEST")=="1"){
                await CheckYear(true);Program.Report("DONE ART");return;
            }
            if(Environment.GetEnvironmentVariable("AYANA_SERIES_TEST")=="features"){
                await TestSeries();
                Navigate(FixtureUrl+"login");
                await Until(()=>Active.Core!=null&&!Active.Busy&&Active.Title=="Ayana web test");
                await TestLoginPrompt();Program.Report("DONE FEATURES");return;
            }
            if(Environment.GetEnvironmentVariable("AYANA_SERIES_TEST")=="1"){
                Check(await core.ExecuteScriptAsync("!!document.querySelector('.tab')&&!!document.querySelector('.link')")=="true","Home and tabs");
                Check(await core.ExecuteScriptAsync("(()=>{for(const key of Object.keys(labels())){panel=key;drawPanel();if(!document.querySelector('#panelHead').innerText)return false}show();return true})()")=="true","Render every panel");
                Program.Report("DONE "+Versions.Current);return;
            }
            Program.Report(await core.ExecuteScriptAsync("JSON.stringify({size:[innerWidth,innerHeight],dpi:devicePixelRatio,rect:document.querySelector('#stage').getBoundingClientRect()})"));
            using(var output=File.Create(Path.Combine(AppContext.BaseDirectory,"preview.png")))await core.CapturePreviewAsync(CoreWebView2CapturePreviewImageFormat.Png,output);
            Check(await core.ExecuteScriptAsync("document.querySelectorAll('.link').length===7 && document.querySelectorAll('.card').length>=2")=="true","Home widgets and shortcuts");
            Check(await core.ExecuteScriptAsync("(()=>{for(const key of Object.keys(labels())){panel=key;drawPanel();if(!document.querySelector('#panelHead').innerText)return false}show();return true})()")=="true","Render every panel");
            await CheckYear(false);await CheckScenes();await TestPersonal();await TestConversations();
            await TestSearchAndUpdates();
            await core.ExecuteScriptAsync("post('pref','en','lang')");
            await Until(()=>En);
            await Task.Delay(250);
            Check(await core.ExecuteScriptAsync("document.documentElement.lang==='en' && document.querySelector('#quick').innerText.includes('Quick access')")=="true","English language");
            await core.ExecuteScriptAsync("post('pref','ru','lang');post('pref','1','vertical')");
            await Until(()=>!En&&m.On("vertical"));
            await Task.Delay(300);
            Check(await core.ExecuteScriptAsync("!!document.querySelector('#vertical .tab')")=="true","Vertical tab mode");
            await core.ExecuteScriptAsync("post('pref','0','vertical')");
            await Until(()=>!m.On("vertical"));
            await Task.Delay(200);
            await Sample("home");
            await TestSeries();await TestHeldTab();await TestSessionUpdates();await CheckFailures();
            Check(Addresses.Resolve("example.org","")=="https://example.org/"&&Addresses.Resolve("два слова","").Contains("%20")&&!Addresses.Http("javascript:alert(1)")&&!Addresses.Http("file:///C:/"),"URL routing");
            Check(Block("ads.doubleclick.net")&&!Block("notdoubleclick.net"),"filter boundaries");
            var list=Transfer.Html("<a href='https://example.org/'>A &amp; B</a><a href='javascript:alert(1)'>X</a>");
            Check(list.Count==1&&Transfer.Merge(list,Transfer.Html(Transfer.Export(list)))==0&&list[0].Title=="A & B","HTML roundtrip + duplicate protection");
            var f=Path.Combine(dir,"Bookmarks");
            File.WriteAllText(f,"""{"roots":{"bar":{"children":[{"url":"https://example.org","name":"Test"}]}}}""");
            Check(Transfer.Chromium(f).Count==1,"Chromium import");
            var database=Path.Combine(dir,"places.sqlite");
            using(var db=new SqliteConnection("Data Source="+database+";Pooling=False")){
                db.Open();using var q=db.CreateCommand();
                q.CommandText="CREATE TABLE moz_places (id,title,url,last_visit_date); INSERT INTO moz_places VALUES(1,'Test','https://example.org/',1600000000000000); CREATE TABLE moz_bookmarks(fk,title,type); INSERT INTO moz_bookmarks VALUES(1,'Test',1); CREATE TABLE urls(title,url,last_visit_time); INSERT INTO urls VALUES('Test','https://example.org/',13300000000000000);";q.ExecuteNonQuery();
            }
            Check(Transfer.Sql(database,true,true).Count==1&&Transfer.Sql(database,true,false).Count==1&&Transfer.Sql(database,false,false).Count==1,"Firefox and Chromium SQLite fixtures");
            await TestOperaImport();
            var tab=m.Active;
            await core.ExecuteScriptAsync("document.querySelector('[data-cmd=new]').click()");
            await Until(()=>m.Active!=tab);
            Check(m.Tabs.Count==2,"UI command: new tab");Remove(Active);
            var extDir=Path.Combine(dir,"Extension");Directory.CreateDirectory(extDir);
            // Fixed width and natural height reproduce a compact toolbar popover.
            CreateTestExtension(extDir);
            var profile=await Profile();
            var ext=await profile.AddBrowserExtensionAsync(extDir);
            Check(ext.IsEnabled,"MV3 install");
            await Extensions("extensions","");
            Check(extensionEntries.TryGetValue(ext.Id,out var priorEntry)&&priorEntry.Popup=="popup.html"&&priorEntry.Options=="settings.html","Find controls of an older extension without a stored folder");
            m.ExtensionFolders[ext.Id]=extDir;
            var timing=Stopwatch.StartNew();
            Navigate(FixtureUrl+"one");await Until(()=>Active.Core!=null&&!Active.Busy&&Active.Title=="Ayana web test");
            Program.Report("MEASURE local navigation (ms)="+timing.ElapsedMilliseconds);
            await Task.Delay(350);
            Check(await Active.Core!.ExecuteScriptAsync("document.documentElement.dataset.ayanaExtension")=="\"passed\"","MV3 content script");
            Check(!Active.Core.Settings.IsWebMessageEnabled&&!Active.Core.Settings.AreHostObjectsAllowed,"Untrusted bridge disabled");
            var oldWidth=Active.View!.Width;
            await core.ExecuteScriptAsync("show('settings')");
            await Until(()=>overlay.Width>=100&&Active.View!.Region!=null);
            Check(Active.View!.Width==oldWidth&&Active.View.Left==viewport.Left&&Active.View.Right==viewport.Right&&
                !Active.View.Region!.IsVisible(overlay.Left+50-viewport.Left,overlay.Top+50-viewport.Top),"Drawer covers the page without resizing it");
            await core.ExecuteScriptAsync("show()");
            await Until(()=>Active.View!.Width==oldWidth&&Active.View.Region==null);
            await TestLoginPrompt();await TestMiddle();await TestTabCard();
            await TestRailAndPlayer();
            await TestShorts();await CheckDownload();await CheckShield();
            await CheckButtons(ext.Id,true);
            Check(ShouldLoadExtensions()&&m.HasExtensions==true,"Remember installed extensions for the next launch");
            Navigate(FixtureUrl+"back");
            await Until(()=>!Active.Busy&&Active.Url.EndsWith("back")&&Active.Core.CanGoBack);
            await Command("back","");
            await Until(()=>!Active.Busy&&Active.Url.EndsWith("one"));
            Check(Active.Core.CanGoForward,"History navigation");
            var saved=Path.Combine(dir,"print.pdf");
            Check(await Active.Core.PrintToPdfAsync(saved)&&File.ReadAllBytes(saved).Take(4).SequenceEqual("%PDF"u8.ToArray()),"Offline PDF print");
            using(var capture=new MemoryStream()){
                await Active.Core.CapturePreviewAsync(CoreWebView2CapturePreviewImageFormat.Png,capture);
                Check(capture.Length>100,"Page screenshot");
            }
            Check((await Active.Core.CookieManager.GetCookiesAsync(FixtureUrl)).Any(x=>x.Name=="ayana"),"Profile cookie");
            Check(core.BrowserProcessId==Active.Core.BrowserProcessId&&core.Profile.ProfileName!=Active.Core.Profile.ProfileName&&
                core.Profile.IsInPrivateModeEnabled&&!Active.Core.Profile.IsInPrivateModeEnabled,
                "UI shares runtime with pages in an isolated private profile");
            Check((await core.CookieManager.GetCookiesAsync(FixtureUrl)).Count==0&&
                (await core.Profile.GetBrowserExtensionsAsync()).All(o=>o.Id!=ext.Id),
                "Site cookies and extensions are absent from the UI profile");
            var otherEnv=await CoreWebView2Environment.CreateAsync(null,Path.Combine(Program.Root,"Other","Web"),new CoreWebView2EnvironmentOptions{AreBrowserExtensionsEnabled=true});
            var opts=otherEnv.CreateCoreWebView2ControllerOptions();
            using(var second=new Microsoft.Web.WebView2.WinForms.WebView2{Visible=false}){
                Controls.Add(second);await second.EnsureCoreWebView2Async(otherEnv,opts);
                var cookies=await second.CoreWebView2.CookieManager.GetCookiesAsync(FixtureUrl);
                var others=await second.CoreWebView2.Profile.GetBrowserExtensionsAsync();
                Program.Report("Second profile cookies="+cookies.Count+" extensions="+string.Join(",",others.Select(x=>x.Name)));
                Check(Active.Core.Profile.ProfileName==second.CoreWebView2.Profile.ProfileName,"Existing web profile keeps the WebView2 default name");
                Check(cookies.Count==0&&others.All(o=>o.Id!=ext.Id),"Second Ayana profile has no cookies or extensions from first");
            }
            string eid=ext.Id;
            await ext.EnableAsync(false);await ext.RemoveAsync();
            Check((await profile.GetBrowserExtensionsAsync()).All(o=>o.Id!=eid),"MV3 removal");
            m.ExtensionFolders.Remove(eid);await Extensions("extensions","");
            Check(!ShouldLoadExtensions(),"Last extension removed restores lightweight startup");
            var privateOpts=otherEnv.CreateCoreWebView2ControllerOptions();privateOpts.IsInPrivateModeEnabled=true;
            using(var incognito=new Microsoft.Web.WebView2.WinForms.WebView2{Visible=false}){
                Controls.Add(incognito);await incognito.EnsureCoreWebView2Async(otherEnv,privateOpts);
                Check(incognito.CoreWebView2.Profile.IsInPrivateModeEnabled,"Guest InPrivate controller");
            }
            await Command("mark","");m.Note="private note";Save();
            Check(Model.Read(StateFile).Marks.Count==1&&Model.Read(StateFile).Note=="private note"&&!Encoding.UTF8.GetString(File.ReadAllBytes(StateFile)).Contains("private note"),"Protected session roundtrip");
            for(int i=2;i<=5;i++){New(FixtureUrl+i);await Until(()=>Active.Core!=null&&!Active.Busy&&Active.Title=="Ayana web test",30000);}
            await Command("split",tab);Check(Active.View!.Visible&&Other!.View!.Visible&&Other.View.Left>Active.View.Left,"Split rendering");await Command("split",m.Active);
            Check(m.Tabs.Where(t=>t!=Active).All(t=>t.LowMemory)&&!Active.LowMemory,"Inactive pages use low memory targets immediately");
            transferTabs["sample"]=m.Tabs[0].Id;
            Check(!CanSleep(m.Tabs[0]),"An active download protects the source page from automatic unload");
            transferTabs.Remove("sample");
            Check(await core.ExecuteScriptAsync("!sceneTimer")=="true","No home clock timer while browsing a website");
            Check(await core.ExecuteScriptAsync("gifPlayback.position()===undefined&&!document.querySelector('canvas.film')")=="true",
                "Hidden home and menu release GIF decoder and rendering surfaces");
            await Sample("five local pages");
            m.Tabs[0].Pin=true;Hibernate(true);await Until(()=>m.Tabs.Count(x=>x.Asleep)==3);Check(m.Tabs.Count(x=>x.Asleep)==3,"Pinned tab kept");
            var keptCore=m.Tabs[0].Core;m.Tabs[0].Pin=false;Hibernate(true);await Until(()=>m.Tabs.Count(x=>x.Asleep)==4);Check(m.Tabs.Count(x=>x.Asleep)==4,"Suspend background pages");
            await Sample("one live + four suspended");
            SelectPage(m.Tabs[0]);await Until(()=>Active.Core!=null&&!Active.Busy);
            Check(Active.Title=="Ayana web test"&&Active.Core==keptCore&&!Active.Asleep,"Resume same web page");
            await TestChanges();
            await TestHistoryIcons();await TestLongTranslations();
            await TestWorkspace();
            if(Environment.GetEnvironmentVariable("AYANA_TEST_STORE")=="1")await TestWebStore();
            if(Environment.GetEnvironmentVariable("AYANA_TEST_CONNECTIONS")=="1")await TestConnections();
            var path=Environment.GetEnvironmentVariable("AYANA_TEST_DARKREADER");
            if(!string.IsNullOrEmpty(path)){
                try{
                    var dr=await (await Profile()).AddBrowserExtensionAsync(path);
                    New(FixtureUrl+"dark");await Until(()=>Active.Core!=null&&!Active.Busy);
                    for(int i=0;i<20;i++){
                        await Task.Delay(400);
                        if(await Active.Core!.ExecuteScriptAsync("document.documentElement.hasAttribute('data-darkreader-mode')")=="true")break;
                    }
                    var result=await Active.Core!.ExecuteScriptAsync("({mode:document.documentElement.getAttribute('data-darkreader-mode'),styles:document.querySelectorAll('style.darkreader').length})");
                    Program.Report($"EXTERNAL Dark Reader enabled={dr.IsEnabled} DOM={result}");
                    await dr.RemoveAsync();
                }catch(Exception e){Program.Report("EXTERNAL Dark Reader error: "+e.Message);}
            }
            if(Environment.GetEnvironmentVariable("AYANA_TEST_ONLINE")=="1"){
                New("https://example.org/");await Until(()=>!Active.Busy,30000);
                Program.Report("ONLINE "+Active.Url+" title="+Active.Title+" error="+Active.Error);
                New("https://developer.mozilla.org/ru/");await Until(()=>!Active.Busy,40000);
                Program.Report("ONLINE "+Active.Url+" title="+Active.Title+" error="+Active.Error);
            }
            if(Environment.GetEnvironmentVariable("AYANA_TEST_YOUTUBE")=="1")await CheckYoutube();
            await Clear(false);
            Check(m.History.Count==0&&m.Tabs.Count==1,"Clear session");
            Program.Report("DONE");
        }catch(Exception ex){Program.Report("FAIL "+ex);Environment.ExitCode=1;}
        finally{Close();}
    }
}

