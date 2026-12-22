namespace Ayana;

internal sealed partial class Browser
{
    async Task TestSeries(){
        var shell=ui.CoreWebView2;
        async Task<bool> Is(string expression)=>await shell.ExecuteScriptAsync("(()=>{"+expression+"})()")=="true";
        Check(await Is("show('spaces');const x=$('#drawer').offsetLeft;show();return x<innerWidth/2&&!!paths.settings"),"Workspace panel opens on the left");
        Check(await Is("$('#rail [data-v=marks]').click();const ok=panel==='marks'&&$('#drawer').classList.contains('leftDrawer');show();return ok"),"Rail opens its own side");
        Check(await Is("show('notes');noteAction('new','Alpha');const el=$('#mdText');el.value='# Heading\\n[[Beta]]\\n- [ ] test\\n<img src=x>';el.dispatchEvent(new Event('input',{bubbles:true}));noteAction('read');return !!$('#mdPreview .mdTitle')&&!!$('#mdPreview input')&&!$('#mdPreview img')"),"Markdown, checklist, escaped HTML");
        Check(await Is("$('#mdPreview .wiki').click();const b=$('#mdName').value==='Beta'&&$('#body').innerText.includes('Alpha');show();return b"),"Wiki links create notes with backlinks");
        await Until(()=>m.Documents.Count==2);
        m.Documents.Clear();State(true);
        var original=m.Quick[0];var next=m.Quick[1];
        Check(await Is("const l=$('#quick [draggable=true]');l.dispatchEvent(new MouseEvent('contextmenu',{bubbles:true}));const ok=panel==='quickEdit'&&$('#qurl').value===l.dataset.v;show();return ok"),"Right-click edits the exact shortcut");
        await shell.ExecuteScriptAsync("post('quickMove',D.quick[0].url,D.quick[1].url)");
        await Until(()=>m.Quick[0]==next);
        Check(m.Quick[1]==original,"Drag destination changes shortcut order");
        m.Quick.RemoveAt(1);m.Quick.Insert(0,original);
        RememberSearch("Get Scared");RememberSearch("Get scared");State(true);
        await Task.Delay(180);
        Check(await Is("return pastQueries('get').length===1&&!!$('#query')&&!!$('[data-cmd=aiSearch]')"),"Search memory deduplicates and offers Google AI");
        m.Searches.Clear();State(true);
        Check(await Is("const priv=S.guest;S.guest=true;const ok=[6,8,20,21].every(h=>sceneSource(h)==='inc-dusk.webp')&&[22,23,0,5].every(h=>sceneSource(h)==='inc-midnight.webp');S.guest=priv;return ok"),"Incognito artwork follows local time");
        Check(await Is("show('aya');const ok=!$('#mode')&&!!$('#attachPage');show();return ok"),"Single chat includes one-shot page attachment");
        Check(await Is("show('settings');const w=$('#drawer').offsetWidth;$('#paneGrip').dispatchEvent(new KeyboardEvent('keydown',{key:'ArrowLeft'}));const ok=$('#drawer').offsetWidth>w;$('#paneGrip').dispatchEvent(new MouseEvent('dblclick'));show();return ok"),"Resize and reset drawer");
        var home=Active;
        New(FixtureUrl+"sibling",background:true);
        var other=m.Tabs[m.Tabs.IndexOf(home)+1];
        New(FixtureUrl+"detached",background:true);
        var moved=m.Tabs[m.Tabs.IndexOf(home)+1];
        Check(moved!=other&&moved.View==null&&other.View==null&&home==Active,"Deferred tab goes between opener and existing neighbor");
        Detach(moved);
        await Until(()=>!m.Tabs.Contains(moved)&&Siblings().Any(x=>x.Active.Title=="Ayana web test"&&!x.Active.Busy),35000);
        var childWindow=Siblings().Single();
        Check(childWindow.Active.Url==FixtureUrl+"detached"&&childWindow.Active.Core!=null&&Active==home,"Detach opens a separate working browser");
        childWindow.Close();Remove(other);await Task.Delay(300);
    }

    async Task TestHeldTab(){
        var home=Active;
        New(FixtureUrl+"source");
        var source=Active;
        await Until(()=>source.Core!=null&&!source.Busy&&source.Title=="Ayana web test");
        int count=m.Tabs.Count;
        var origin=source.Core!;
        await origin.ExecuteScriptAsync("document.body.innerHTML='<a href=/hold style=position:fixed;inset:0>Open</a>'");
        foreach(var type in new[]{"mousePressed","mouseReleased"})
            await origin.CallDevToolsProtocolMethodAsync("Input.dispatchMouseEvent",System.Text.Json.JsonSerializer.Serialize(new{type,x=32,y=30,button="middle",clickCount=1,buttons=type=="mousePressed"?4:0}));
        await Until(()=>m.Tabs.Count==count+1);
        var page=m.Tabs[m.Tabs.IndexOf(source)+1];
        await Until(()=>page.Title=="Loaded in background"&&page.Core!=null&&!page.Busy&&page.Frames.Count==1,22000);
        var c=page.Core!;var embedded=page.Frames.Single();
        await Task.Delay(350);
        Check(Active==source&&page.MediaHeld&&c.IsMuted&&!page.Muted&&!page.View!.Visible,"Middle click preloads the adjacent tab, obtains its title and keeps focus");
        Check(await c.ExecuteScriptAsync("clip.paused&&audio.paused&&!window.resumed&&!window.audioStarted&&sound.state==='suspended'")=="true"&&
            await VideoEval(c,embedded,"document.querySelector('video').paused")=="true","No audio, Web Audio or video playback before selection, including embedded frames");
        SelectPage(page);
        for(int i=0;i<55&&await c.ExecuteScriptAsync("!!(window.resumed&&window.audioStarted)")!="true";i++)await Task.Delay(100);
        Check(page.Core==c&&!page.MediaHeld&&!c.IsMuted&&await c.ExecuteScriptAsync("!!(window.resumed&&window.audioStarted&&!clip.paused&&!audio.paused)")=="true","First selection resumes requested media without reloading");
        Check(await VideoEval(c,embedded,"!document.querySelector('video').paused")=="true","Embedded autoplay resumes on first selection");
        await c.ExecuteScriptAsync("clip.pause();audio.pause();sound.close()");
        SelectPage(source);SelectPage(page);
        Check(await c.ExecuteScriptAsync("clip.paused&&audio.paused")=="true","Further switches respect manual pause");
        Remove(page);SelectPage(home);
        source.Icon="data:image/png;base64,iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mP8/x8AAwMCAO+jRZkAAAAASUVORK5CYII=";
        await Task.Delay(400);await SleepPage(source);await Until(()=>source.Asleep);State(true);await Task.Delay(250);
        Check(await ui.CoreWebView2.ExecuteScriptAsync($"document.querySelector('.tab[data-id=\"{source.Id}\"] .fav img')?.getAttribute('src')==='{source.IconPath}'")=="true","Sleeping tab keeps its website icon");
        Remove(source);
        await ui.CoreWebView2.ExecuteScriptAsync("post('background','https://test.ayana.invalid/hold')");
        await Until(()=>m.Tabs.Any(t=>t.MediaHeld&&!t.Busy&&t.Core!=null),30000);
        var quick=m.Tabs.First(t=>t.MediaHeld);
        await Command("mute",quick.Id);SelectPage(quick);
        Check(quick.Muted&&quick.Core!.IsMuted&&!quick.MediaHeld,"Middle-click on shortcuts honors explicit mute after activation");
        SelectPage(home);Remove(quick);
    }
    async Task TestLoginPrompt(){
        var site=Active.Core!;
        Check(site.Settings.IsPasswordAutosaveEnabled&&site.Settings.IsGeneralAutofillEnabled,"Native autofill and password prompts enabled");
        await site.ExecuteScriptAsync("""
            document.body.insertAdjacentHTML('afterbegin','<form method="post" id="sampleSignIn"><input type="email" autocomplete="username"><input type="password" autocomplete="current-password"></form>')
            """);
        var account=new Login("https://test.ayana.invalid","dummy@example.invalid","test-only");
        Check(!await FillLogin(Active,account with {Site="https://other.invalid"}),"Block a mismatched account origin");
        Check(await FillLogin(Active,account)&&await site.ExecuteScriptAsync("document.querySelector('#sampleSignIn input').value==='dummy@example.invalid'&&document.querySelector('#sampleSignIn input[type=password]').value==='test-only'")=="true","Same-site explicit fill without submission");
        Check(!await FillLogin(Active,account),"Do not overwrite a populated password");
        await site.ExecuteScriptAsync("document.querySelector('#sampleSignIn').remove()");
    }
}
