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
        Check(await Is("const priv=S.guest;S.guest=true;const ok=sceneSource(8)==='inc-dusk.webp'&&sceneSource(21)==='inc-midnight.webp';S.guest=priv;return ok"),"Incognito artwork follows local time");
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
