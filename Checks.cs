using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
namespace Ayana;

internal sealed partial class Browser
{
    async Task TestHistoryIcons(){
        var shell=ui.CoreWebView2;
        var before=m.History;
        var icons=m.HistoryIcons;
        m.History=[new("Справочник по HTML","https://docs.example.org/guide","12:01"),
            new("Полезные ссылки","https://docs.example.org/links","11:49"),
            new("Reddit","https://www.reddit.com/","11:45"),
            new("Новости","https://news.example.org/","11:10")];
        m.HistoryIcons=new();
        try{
            using var png=new MemoryStream();
            using(var bitmap=Icon!.ToBitmap())bitmap.Save(png,System.Drawing.Imaging.ImageFormat.Png);
            var prior=new Page{Url=m.History[0].Url,Icon="data:image/png;base64,"+Convert.ToBase64String(png.ToArray())};
            Check(RememberVisitIcon(prior)&&!RememberVisitIcon(prior)&&m.HistoryIcons.Count==1,"Deduplicate the history icon for a website");
            prior.Drop();
            State(true);await Task.Delay(200);
            await shell.ExecuteScriptAsync("show('history')");
            // The test suite also opens YouTube Shorts, so use a separate origin to
            // exercise the built-in logo. Wait for actual image decoding after redraws.
            const string historyState="""
                (()=>{
                    const rows=[...document.querySelectorAll('#body .markIcon')]
                    const icons=rows.map(x=>x.querySelector('img')?.naturalWidth?'png':
                        x.querySelector('svg')?'logo':x.querySelector('strong')?.textContent||'pending')
                    const local=D.history[0]?.icon?.startsWith('image/')&&D.history[0].icon===D.history[1]?.icon&&!JSON.stringify(D.history).includes('iVBOR')
                    return [!!local,...icons]
                })()
                """;
            const string expected="""[true,"png","png","logo","N"]""";
            string actual="";
            for(int i=0;i<60;i++){
                await Task.Delay(100);
                actual=await shell.ExecuteScriptAsync(historyState);
                if(actual==expected)break;
            }
            if(actual!=expected)Program.Report("History icons "+actual);
            Check(actual==expected,"History renders saved PNGs, a brand and a domain initial without remote requests");
            var snapshot=new Model{History=m.History,HistoryIcons=m.HistoryIcons};
            var stored=Path.Combine(dir,"icons.ayana");snapshot.Save(stored);
            Check(Model.Read(stored).HistoryIcons.Values.Single().Png==m.HistoryIcons.Values.Single().Png,
                "Saved history icon survives profile reload");
            using(var shot=File.Create(Path.Combine(AppContext.BaseDirectory,"history-icons.png")))
                await shell.CapturePreviewAsync(Microsoft.Web.WebView2.Core.CoreWebView2CapturePreviewImageFormat.Png,shot);
            await Command("delHistory",m.History[0].Url);
            Check(m.HistoryIcons.Count==1,"Deleting one visit preserves other pages of the site");
            await Command("delHistory",m.History[0].Url);
            Check(m.HistoryIcons.Count==0,"Last deleted visit removes the stored icon");
        }finally{
            await shell.ExecuteScriptAsync("show()");m.History=before;m.HistoryIcons=icons;
            sentHistory=null;State(true);
        }
    }

    async Task TestLongTranslations(){
        var previous=Active;
        New(FixtureUrl+"article-translation");
        var page=Active;
        await Until(()=>page.Core!=null&&!page.Busy&&page.Title=="Ayana web test");
        var web=page.Core!;var shell=ui.CoreWebView2;
        try{
            await web.ExecuteScriptAsync("""
                const article=document.querySelector('article')
                article.replaceChildren()
                window.demoArticle=article
                for(let i=0;i<2050;i++){
                  const p=document.createElement('p')
                  p.textContent='Item '+i+' '+('example '.repeat(8))
                  article.append(p)
                }
                const large=document.createElement('div')
                large.id='longText'
                large.textContent='  '+('Long phrase 🚀 with words. '.repeat(4800))+'End of text.  '
                article.append(large)
                const hidden=document.createElement('textarea')
                hidden.textContent='private text';article.append(hidden)
                window.originalArticle=article.textContent
                """);
            int calls=0,maxSize=0,maxItems=0;bool privateText=false;
            fixtureAnswer=prompt=>{
                calls++;
                var words=JsonSerializer.Deserialize<string[]>(prompt)!;
                maxSize=Math.Max(maxSize,words.Sum(w=>w.Length));maxItems=Math.Max(maxItems,words.Length);
                privateText|=words.Any(w=>w.Contains("private text"));
                return JsonSerializer.Serialize(words.Select(w=>w.Replace("Item","Пункт").Replace("Long phrase","Длинная фраза").Replace("End of text.","Конец текста.")));
            };
            await Translate();await Task.Delay(350);
            Check(calls>1&&maxSize<=24000&&maxItems<=400&&!privateText&&page.TranslationShown&&
                await web.ExecuteScriptAsync("demoArticle.textContent===originalArticle.replaceAll('Item','Пункт').replaceAll('Long phrase','Длинная фраза').replaceAll('End of text.','Конец текста.')")=="true",
                "Split 2,050 paragraphs and a 120k+ character node without loss, including spaces and emoji");
            int translatedCalls=calls;translations.Clear();
            Check(await shell.ExecuteScriptAsync("$('.translationSwitch [aria-pressed=true]').dataset.v==='translated'")=="true","Translation selector highlights the current view");
            using(var shot=File.Create(Path.Combine(AppContext.BaseDirectory,"translation-switch.png")))
                await shell.CapturePreviewAsync(Microsoft.Web.WebView2.Core.CoreWebView2CapturePreviewImageFormat.Png,shot);
            await shell.ExecuteScriptAsync("$('.translationSwitch [data-v=original]').click()");
            await Until(()=>!page.TranslationShown);
            Check(await web.ExecuteScriptAsync("demoArticle.textContent===originalArticle")=="true","Single click restores the exact original for the entire article");
            await Task.Delay(200);
            await shell.ExecuteScriptAsync("$('.translationSwitch [data-v=translated]').click()");
            await Until(()=>page.TranslationShown);
            Check(calls==translatedCalls&&await web.ExecuteScriptAsync("demoArticle.textContent.includes('Пункт 2049')")=="true","Switching back requires neither model nor text cache");
            await Task.Delay(180);
            await shell.ExecuteScriptAsync("$('#notice [data-cmd=hideTranslation]').click()");
            await Until(()=>page.TranslationHidden);
            Check(page.TranslationShown&&page.TranslationKey!="","Hiding the switch preserves the translation");
            await web.ExecuteScriptAsync("demoArticle.firstChild.textContent='Edited by site'");
            var shortcut=new KeyEventArgs(Keys.Alt|Keys.T);
            KeysDown(this,shortcut);await Until(()=>!page.TranslationShown);
            Check(shortcut.Handled&&calls==translatedCalls&&await web.ExecuteScriptAsync("demoArticle.firstChild.textContent==='Edited by site'&&demoArticle.children[1].textContent.startsWith('Item 1 ')")=="true","Alt+T switches views without overwriting page edits");
            await web.ExecuteScriptAsync("""
                demoArticle.innerHTML='<p>One</p><p>Two</p><p>Three</p><p>Four</p>'
                """);
            bool rejected=false;
            using(var limit=new System.Net.Http.HttpResponseMessage(System.Net.HttpStatusCode.BadRequest){
                Content=new System.Net.Http.StringContent("""{"error":{"code":"context_length_exceeded"}}""")
            }){
                try{await CheckTranslationResponse(limit,CancellationToken.None);}
                catch(TranslationCapacityException){rejected=true;}
            }
            Check(rejected,"Recognize provider context limits in a bad-request response");
            int attempts=0;
            fixtureAnswer=prompt=>{
                attempts++;
                var words=JsonSerializer.Deserialize<string[]>(prompt)!;
                if(words.Length>2)throw new System.Net.Http.HttpRequestException("Request too large",null,System.Net.HttpStatusCode.RequestEntityTooLarge);
                return JsonSerializer.Serialize(words.Select(w=>"OK "+w));
            };
            await Translate("refresh");
            Check(attempts==3&&await web.ExecuteScriptAsync("demoArticle.textContent==='OK OneOK TwoOK ThreeOK Four'")=="true","Provider size refusal splits only the rejected request");
            await Translate("original");
            await web.ExecuteScriptAsync("demoArticle.textContent='abcdefghijklmn '.repeat(500)+'safe';window.single=demoArticle.textContent");
            attempts=0;
            fixtureAnswer=prompt=>{
                attempts++;
                var words=JsonSerializer.Deserialize<string[]>(prompt)!;
                if(words[0].Length>2200)throw new TranslationCapacityException();
                return JsonSerializer.Serialize(words.Select(w=>w.ToUpperInvariant()));
            };
            await Translate("refresh");
            Check(attempts>2&&await web.ExecuteScriptAsync("demoArticle.textContent===single.toUpperCase()")=="true","Split an individual paragraph again if the model context is small");
            await Translate("original");
            await web.ExecuteScriptAsync("demoArticle.innerHTML='<p>'+('Cancel this. '.repeat(1600))+'</p><p>'+('Next block. '.repeat(1600))+'</p>';window.unchanged=demoArticle.textContent");
            int stage=0;
            fixtureAnswer=prompt=>{
                stage++;
                if(stage==2)page.Translation!.Cancel();
                return JsonSerializer.Serialize(JsonSerializer.Deserialize<string[]>(prompt)!.Select(w=>"BAD "+w));
            };
            await Translate("refresh");
            Check(stage==2&&page.TranslationKey==""&&await web.ExecuteScriptAsync("demoArticle.textContent===unchanged")=="true","Cancel on the second request leaves every original node intact");
            translations.Clear();m.Prefs["translator"]="cloud";
            int chunks=0;
            testMachine=words=>{chunks++;return words.Select(w=>w.ToUpperInvariant()).ToArray();};
            await Translate();
            Check(chunks>1&&await web.ExecuteScriptAsync("demoArticle.textContent===unchanged.toUpperCase()")=="true","Machine translation also covers lengthy paragraphs");
            await Translate("original");
            Check(await web.ExecuteScriptAsync("demoArticle.textContent===unchanged")=="true","Machine translation restores exact whitespace");
            Navigate(FixtureUrl+"new-document");await Until(()=>!page.Busy&&page.Url.EndsWith("new-document"));
            Check(!page.TranslationShown&&page.TranslationKey==""&&page.Translation==null,"Navigation discards both versions of the old document");
        }finally{
            fixtureAnswer=null;testMachine=null;translations.Clear();m.Prefs.Remove("translator");
            Remove(page);SelectPage(previous);
        }
    }
    async Task CheckShield(){
        var view=Active.Core!;var shell=ui.CoreWebView2;
        var start=Active.Blocked;
        await view.ExecuteScriptAsync("""
          document.body.insertAdjacentHTML('beforeend','<div id="adTest" class="ad-slot">ad</div><div id="normalTest">story</div>')
          window.checkFilter=key=>{window.shieldStatus=0;fetch('/ads/banner/'+key+'.js',{cache:'no-store'}).then(r=>window.shieldStatus=r.status)}
          window.checkFilter(1)
          """);
        await Task.Delay(650);
        Check(await view.ExecuteScriptAsync("window.shieldStatus===204 && getComputedStyle(adTest).display==='none' && getComputedStyle(normalTest).display!=='none'")=="true"&&Active.Blocked==start+1,
            "Ad request filter and cosmetic rules preserve ordinary content");
        await shell.ExecuteScriptAsync("document.querySelector('.shieldBtn').click()");
        await Task.Delay(160);
        Check(await shell.ExecuteScriptAsync("document.querySelector('#pageBlocked').innerText==='"+Active.Blocked+"' && !!document.querySelector('.shieldBtn span')")=="true",
            "Shield badge and site counter");
        await shell.ExecuteScriptAsync("document.querySelector('[data-cmd=siteShield]').click()");
        await Until(()=>!ProtectedSite(Active.Url));
        await view.ExecuteScriptAsync("checkFilter(2)");
        await Task.Delay(300);
        Check(await view.ExecuteScriptAsync("window.shieldStatus===200&&getComputedStyle(adTest).display!=='none'")=="true"&&ProtectedSite("https://other.invalid"),
            "Per-site exception restores requests and ad slots on one host");
        await shell.ExecuteScriptAsync("document.querySelector('[data-cmd=siteShield]').click();show()");
        await Until(()=>ProtectedSite(Active.Url));
        await Task.Delay(200);
        Check(await view.ExecuteScriptAsync("getComputedStyle(adTest).display==='none'")=="true","Re-enable ads filter without reload");
    }
    async Task CheckExtensionTabs(string id){
        var shell=ui.CoreWebView2;
        var source=Active;
        var before=m.Tabs.Count;
        var view=extensionView!;
        var panel=view.CoreWebView2;
        await Task.Delay(580);
        var scale=DeviceDpi/96.0;
        Program.Report($"Measured popup {view.Width/scale}x{view.Height/scale} zoom={view.ZoomFactor} "+await panel.ExecuteScriptAsync("({w:innerWidth,h:innerHeight,rect:document.body.getBoundingClientRect()})"));
        Check(view.Width/scale is >=348 and <=360 && view.Height/scale is >=332 and <=348 &&
            await shell.ExecuteScriptAsync("getComputedStyle($('#panelHead')).display==='none'&&Math.abs($('#drawer').getBoundingClientRect().right-$('.extBtn').getBoundingClientRect().right)<8")=="true",
            "Popup fits six buttons, aligned under the toolbar without browser chrome");
        await panel.ExecuteScriptAsync("document.querySelector('main').append(document.createElement('button'))");
        await Until(()=>view.Height/scale>375,3500);
        Check(view.Height/scale<412,"Popup follows dynamic content height");
        await panel.ExecuteScriptAsync("chrome.tabs.query({active:true,currentWindow:true}).then(t=>window.currentSite=t[0]?.url)");
        await Task.Delay(350);
        Check(await panel.ExecuteScriptAsync("window.currentSite==="+JsonSerializer.Serialize(source.Url))=="true","Extension can select the active site with its own tabs permission");
        await panel.ExecuteScriptAsync("chrome.tabs.create({url:'https://test.ayana.invalid/background',active:false})");
        await Task.Delay(500);
        Check(Active==source&&m.Tabs.Count==before+1&&m.Tabs.Any(t=>t.Url==FixtureUrl+"background"),"Extension opens a background tab without stealing focus");
        Remove(m.Tabs.First(t=>t.Url==FixtureUrl+"background"));
        await panel.ExecuteScriptAsync("chrome.tabs.create({url:'https://test.ayana.invalid/created'})");
        await Until(()=>Active!=source&&Active.Title=="Ayana web test"&&!Active.Busy,6000);
        Check(Active.Url==FixtureUrl+"created"&&m.Tabs.Count==before+1&&extensionView==null,"Extension opens a regular Ayana tab exactly once");
        Remove(Active);SelectPage(source);await Task.Delay(260);
        await shell.ExecuteScriptAsync("openExtension('"+id+"',false)");
        await Until(()=>extensionView?.Visible==true&&extensionView.CoreWebView2.Source.EndsWith("popup.html"));
        await Task.Delay(480);
        await extensionView!.CoreWebView2.ExecuteScriptAsync("chrome.runtime.openOptionsPage()");
        await Until(()=>Active!=source&&!Active.Busy&&Active.Core!=null,6000);
        Check(OwnExtensionDocument(id,Active.Url)&&Active.Url.EndsWith("/settings.html")&&
            await Active.Core!.ExecuteScriptAsync("document.body.innerText.trim()==='Settings'")=="true","Extension options open in an isolated browser tab");
        var options=Active;
        await Active.Core!.ExecuteScriptAsync("window.open('https://test.ayana.invalid/from-options','_blank')");
        await Until(()=>Active!=options&&!Active.Busy,5500);
        Check(Active.Url==FixtureUrl+"from-options","Own extension page opens a website in a new tab");
        Remove(Active);Remove(options);SelectPage(source);
        QueueExtensionTab(id,"file:///C:/test",false,source);
        QueueExtensionTab(id,"chrome-extension://aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa/test.html",false,source);
        await Task.Delay(250);
        Check(m.Tabs.Count==before&&Active==source,"Extensions cannot request local or foreign extension pages");
    }
    async Task CheckButtons(string id,bool manual=false){
        var shell=ui.CoreWebView2;
        await Extensions("extensions","");
        await Task.Delay(250);
        var selector="document.querySelector('.extBtn[data-v=\""+id+"\"]')";
        Check(extensionEntries.TryGetValue(id,out var info)&&info.Popup!=""&&info.Options!=""&&
            await shell.ExecuteScriptAsync("!!"+selector)=="true","Toolbar button and manifest "+id);
        await shell.ExecuteScriptAsync(selector+".click()");
        await Until(()=>extensionView?.Visible==true&&extensionView.CoreWebView2.Source.EndsWith(info!.Popup));
        async Task<bool> Loaded(){
            // The navigation URL is set before Chromium commits the new document.
            // Wait for this extension's own isolated context and a populated body.
            for(int i=0;i<60;i++){
                await Task.Delay(150);
                if(extensionView?.Visible!=true)return false;
                var panel=extensionView.CoreWebView2;
                if(panel.Settings.AreHostObjectsAllowed||panel.Settings.IsWebMessageEnabled)return false;
                if(await panel.ExecuteScriptAsync("window.chrome?.runtime?.id==='"+id+"' && document.readyState!=='loading' && !!document.body && document.body.childElementCount>0")=="true")return true;
            }
            return false;
        }
        Check(await Loaded()&&overlay.Contains(extensionView!.Bounds)&&extensionView.Width>150&&extensionView.Left<viewport.Right,"Isolated extension panel "+id);
        if(manual){
            Check(await extensionView!.CoreWebView2.ExecuteScriptAsync("document.querySelector('button').click(); document.title")=="\"Clicked\"","User interface invokes real extension script");
            await shell.ExecuteScriptAsync("document.querySelector('#panelHead [data-cmd=pinExt]').click()");
            await Until(()=>extensionEntries.TryGetValue(id,out var o)&&!o.Pin);
            await Task.Delay(150);
            Check(await shell.ExecuteScriptAsync("!"+selector)=="true","Unpin hides the button and preserves panel");
            await shell.ExecuteScriptAsync("document.querySelector('#panelHead [data-cmd=pinExt]').click()");
            await Until(()=>extensionEntries.TryGetValue(id,out var o)&&o.Pin);
            await Task.Delay(150);
            Check(await shell.ExecuteScriptAsync("!!"+selector)=="true","Pin returns the button");
        }
        await shell.ExecuteScriptAsync("document.querySelector('#panelHead [data-cmd=openOptions]').click()");
        await Until(()=>extensionView?.Visible==true&&extensionView.CoreWebView2.Source.EndsWith(info!.Options));
        Check(await Loaded(),"Open extension settings "+id);
        if(manual){
            OutsidePage(new Point(overlay.Left+10,overlay.Top+10));
            await Task.Delay(130);
            Check(extensionView?.Visible==true,"An inside press preserves the extension view");
            OutsidePage(new Point(viewport.Left+12,viewport.Top+20));
        }else await shell.ExecuteScriptAsync("document.querySelector('#panelHead [data-cmd=dismiss]').click()");
        await Until(()=>extensionView==null);
        await Task.Delay(150);
        if(manual){
            await shell.ExecuteScriptAsync(selector+".click()");
            await Until(()=>extensionView?.Visible==true&&extensionView.CoreWebView2.Source.EndsWith(info!.Popup));
            Check(await Loaded(),"Reopen toolbar popup after switching to settings");
            await CheckExtensionTabs(id);
        }
    }
    async Task CheckScenes(){
        var shell=ui.CoreWebView2;
        async Task<bool> Is(string expression)=>await shell.ExecuteScriptAsync(expression)=="true";
        async Task Preview(string key){
            await Task.Delay(570);
            using var png=File.Create(Path.Combine(AppContext.BaseDirectory,key+"-preview.png"));
            await shell.CapturePreviewAsync(Microsoft.Web.WebView2.Core.CoreWebView2CapturePreviewImageFormat.Png,png);
        }
        Check(!ShouldLoadExtensions()&&service==null&&m.Tabs.All(t=>t.Core==null),"Empty profile creates only the shell controller");
        Check(await Is("[0,4,5,11,12,17,18,21,22,23].map(phase).join(',')==='night,night,morning,morning,day,day,evening,evening,night,night'"),"Local-time artwork boundaries including midnight");
        // Keep real minute boundaries from overwriting the simulated dates in this test.
        await shell.ExecuteScriptAsync("window.realClock=clock;clock=(n=new Date())=>{realClock(n);clearTimeout(sceneTimer);sceneTimer=sceneDue=0}");
        foreach(var (hour,key) in new[]{(7,"morning"),(14,"day"),(19,"evening"),(23,"night")}){
            await shell.ExecuteScriptAsync($"clock(new Date(2026,1,1,{hour},15));window.imageTest=new Image();imageTest.src=$('#hero').dataset.art");
            await Preview(key);
            Check(await Is($"imageTest.naturalWidth>1800&&$('#hero').dataset.art==='scene-winter-{key}.webp'&&$('#time').innerText==='{hour:00}:15'"),"Decoded Ayana background "+key);
        }
        await shell.ExecuteScriptAsync("show('menu');clock(new Date(2026,1,1,7,30))");
        await Preview("menu");
        Check(await Is("$('#menuScene').dataset.art===$('#hero').dataset.art&&$('#menuScene').innerText.includes('07:30')"),"Main menu and home use the same local time");
        await shell.ExecuteScriptAsync("$('#menuScene').click()");
        await Preview("themes");
        Check(await Is("!motionOK()||getComputedStyle($('#drawer')).animationName==='menuIn'"),"Appearance flies in like the settings panel");
        await shell.ExecuteScriptAsync("dismissPanel()");
        Check(await Is("!motionOK()||!!menuExit||!panel"),"Appearance starts an animated exit");
        await Task.Delay(350);
        Check(await Is("!panel&&$('#drawer').hidden"),"Appearance exit completes");
        await shell.ExecuteScriptAsync("show('appearance')");await Task.Delay(300);
        Check(await Is("panel==='appearance'&&[...document.querySelectorAll('.yearTile img')].filter(o=>o.naturalWidth>0).length===4"),"All four artwork thumbnails are available");
        Check(await Is("document.querySelectorAll('.seasonTile img').length===4&&[...document.querySelectorAll('.seasonTile img')].every(x=>x.naturalWidth===444)"),"Four seasonal choices decode");
        await shell.ExecuteScriptAsync("document.querySelector('[data-cmd=scene][data-v=calendar]').click()");
        await Until(()=>m.Get("wallMode")=="calendar");await Task.Delay(240);
        Check(await Is("Array.from({length:12},(_,i)=>seasonFor(new Date(2026,i,1))).join(',')==='winter,winter,spring,spring,spring,summer,summer,summer,autumn,autumn,autumn,winter'"),"All twelve months select the expected local season");
        await shell.ExecuteScriptAsync("show()");
        foreach(var (month,key) in new[]{(11,"winter"),(3,"spring"),(7,"summer"),(9,"autumn")}){
            await shell.ExecuteScriptAsync($"clock(new Date(2026,{month},10,12,25));imageTest.src=$('#hero').dataset.art");
            await Task.Delay(240);await Preview(key);
            Check(await Is($"imageTest.naturalWidth>1800&&$('#hero').dataset.art==='scene-{key}.webp'&&document.body.dataset.season==='{key}'"),"Seasonal artwork "+key);
        }
        await shell.ExecuteScriptAsync("show('menu')");
        Check(await Is("!motionOK()||getComputedStyle($('#drawer')).animationName==='menuIn'"),"Menu entrance honors motion setting");
        await shell.ExecuteScriptAsync("post('pref','0','motion')");
        await Until(()=>!m.On("motion",true));await Task.Delay(160);
        Check(await Is("!document.querySelector('.seasonFX > *')&&getComputedStyle($('#drawer')).animationName==='none'"),"Reduced motion removes menu and seasonal animation");
        m.Prefs.Remove("motion");m.Prefs["eco"]="1";State(true);await Task.Delay(150);
        Check(await Is("!motionOK()&&!document.querySelector('.seasonFX > *')"),"Eco mode removes seasonal motion");
        m.Prefs.Remove("eco");State(true);await Task.Delay(180);
        await shell.ExecuteScriptAsync("show('appearance')");
        await shell.ExecuteScriptAsync("document.querySelector('[data-cmd=scene][data-v=evening]').click()");
        await Until(()=>m.Get("wallMode")=="evening");await Task.Delay(150);
        Check(await Is("sceneSource(6)==='scene-evening.webp'&&sceneSource(23)==='scene-evening.webp'"),"Manual background stays fixed across hours");
        await shell.ExecuteScriptAsync("show()");
        m.Prefs.Remove("wallMode");
        using var buffer=new MemoryStream();
        using(var bitmap=Icon!.ToBitmap())bitmap.Save(buffer,System.Drawing.Imaging.ImageFormat.Png);
        var encoded=Convert.ToBase64String(buffer.ToArray());
        var path=Path.Combine(dir,"wall");
        File.WriteAllText(path,"data:image/png;base64,"+encoded);
        Wallpaper();
        m.QuickArt[m.Quick[0].Url]=encoded;
        Active.Icon="data:image/png;base64,"+encoded;
        State(true);await Task.Delay(420);
        Check(await Is("wallpaperMode()==='custom'&&$('#hero').dataset.art===D.wallPath&&sceneSource(8,new Date(2027,0,1))===D.wallPath&&D.wallPath.startsWith('image/')"),"Existing custom wallpaper is preserved");
        Check(await Is("document.querySelector('#quick img').naturalWidth>0 && document.querySelector('.tab.active img').naturalWidth>0 && !JSON.stringify([S.tabs,D.quickArt]).includes('iVBOR')"),"Local tile and favicon resources replace inline image payloads");
        var saved=new Page{Url=FixtureUrl+"closed-icon",Icon=Active.Icon,Title="Icon",Space=m.Space};
        m.Prefs["closed"]="1";
        m.Tabs.Add(saved);Remove(saved);
        await shell.ExecuteScriptAsync("show('closed')");await Task.Delay(350);
        Check(await Is("$('#body .markIcon img')?.naturalWidth>0&&$('#widgets .markIcon img')?.naturalWidth>0&&!JSON.stringify(D.closed).includes('iVBOR')"),"Recently closed panel and widget keep a local favicon after the tab is gone");
        Check(JsonSerializer.Deserialize<ClosedLink>(JsonSerializer.Serialize(m.Closed[0],Program.Json),Program.Json)?.Icon==Active.Icon,"Recently closed favicon survives profile serialization");
        await shell.ExecuteScriptAsync("show()");
        m.Prefs.Remove("closed");m.Closed.Clear();State(true);
        await shell.ExecuteScriptAsync("post('pref','auto','wallMode')");
        await Until(()=>m.Get("wallMode")=="auto");await Task.Delay(150);
        Check(File.Exists(path)&&await Is("sceneSource(5,new Date(2026,3,1))==='scene-morning.webp'&&sceneSource(22,new Date(2026,8,2))==='scene-autumn-night.webp'"),"Switching to the schedule keeps the user wallpaper available");
        Active.Icon="";m.QuickArt.Clear();Wallpaper("wallReset");m.Prefs.Remove("wallMode");
        m.Prefs["decor"]="0";State(true);await Task.Delay(200);
        Check(await Is("!$('#hero').dataset.art&&$('#banner').classList.contains('plain')"),"Artwork can be disabled");
        m.Prefs.Remove("decor");State(true);await Task.Delay(200);
        var extra=new Page{Space=m.Space};
        m.Tabs.Add(extra);State();await Task.Delay(180);
        await shell.ExecuteScriptAsync("window.testTab=$('.tab.active');window.testRenders=0;window.savedRender=render;render=function(){testRenders++;savedRender()}");
        for(int i=1;i<=10;i++){extra.Title="Burst "+i;State();}
        await Task.Delay(280);
        Check(await Is("testRenders===1&&testTab===$('.tab.active')&&S.tabs.at(-1).title==='Burst 10'"),"State bursts merged and unchanged tab DOM reused");
        await shell.ExecuteScriptAsync("render=savedRender;clock=realClock;delete window.realClock;clock();delete window.testTab;delete window.savedRender;delete window.imageTest");
        m.Tabs.Remove(extra);State(true);await Task.Delay(200);
    }
    async Task TestConversations(){
        var shell=ui.CoreWebView2;
        async Task<bool> Is(string expression)=>await shell.ExecuteScriptAsync(expression)=="true";
        async Task Preview(string key){
            await Task.Delay(420);
            using var png=File.Create(Path.Combine(AppContext.BaseDirectory,key+"-preview.png"));
            await shell.CapturePreviewAsync(Microsoft.Web.WebView2.Core.CoreWebView2CapturePreviewImageFormat.Png,png);
        }
        try{
            var delayed=new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
            List<ChatMessage> sent=[];
            fixtureChat=(messages,cancel)=>{
                sent=messages.ToList();
                return sent.Last().Content switch{
                    "Идеи для вечера"=>delayed.Task.WaitAsync(cancel),
                    "Подожди"=>Task.Delay(30000,cancel).ContinueWith(_=>"late",cancel),
                    "Теги"=>Task.FromResult("<b id='notMarkup'>пример</b>"),
                    "Какой получится цвет?"=>Task.FromResult("Если смешать розовый и небесно-голубой, получится мягкий сиреневый. Для фона можно взять #B8A1DB."),
                    _=>Task.FromResult("Попробуй тёплый абрикосовый #FFD0A8 для акцентов. Он хорошо сочетается с сиреневым.")
                };
            };
            await shell.ExecuteScriptAsync("show('menu');document.querySelector('[data-cmd=panel][data-v=aya]').click()");
            await Until(()=>book!=null);await Preview("welcome");
            Check(await Is("panel==='aya'&&!!$('#question')&&$('#chatPicker').length===1&&!!$('.hello')"),"Ayana opens from the menu with a new chat");
            var first=SelectedChat();
            await shell.ExecuteScriptAsync("$('#question').value='Идеи для вечера';$('#question').dispatchEvent(new KeyboardEvent('keydown',{bubbles:true,key:'Enter'}))");
            await Until(()=>chatRequests.Count==1);
            await shell.ExecuteScriptAsync("$('#question').value='Черновик';rememberDraft();document.querySelector('[data-cmd=chatNew]').click()");
            await Until(()=>SelectedChat()!=first);await Task.Delay(220);
            var second=SelectedChat();
            await shell.ExecuteScriptAsync("$('#question').value='Какой получится цвет?';$('#ask').click()");
            await Until(()=>second.Turns.Count==1&&second.Turns[0].Answer!="");
            Check(sent.Count==2&&sent[1].Role=="user"&&!sent[1].Content.Contains("<pages>"),"New chat has independent context and no page data");
            delayed.SetResult("Можно сходить на прогулку.");
            await Until(()=>chatRequests.Count==0);await Task.Delay(180);
            Check(first.Turns[0].Answer.Contains("прогулку")&&await Is("!$('#transcript').innerText.includes('прогулку')"),"Background reply stays in the original conversation");
            await shell.ExecuteScriptAsync("chatCommand('renameChat');$('#chatTitle input').value='Палитра для иллюстрации';chatCommand('saveChatName');$('#question').value='А что добавить для контраста?';$('#ask').click()");
            await Until(()=>second.Turns.Count==2&&second.Turns[1].Answer!="");await Task.Delay(120);
            Check(second.Name.StartsWith("Палитра")&&sent.Select(x=>x.Role).SequenceEqual(new[]{"system","user","assistant","user"})&&sent[2].Content==second.Turns[0].Answer,"Renamed chat sends only its own previous exchange");
            await Preview("chat");
            await shell.ExecuteScriptAsync("$('#chatPicker').selectedIndex=1;$('#chatPicker').dispatchEvent(new Event('change',{bubbles:true}))");
            await Until(()=>SelectedChat()==first);await Task.Delay(200);
            Check(await Is("$('#question').value==='Черновик'&&$('#transcript').innerText.includes('прогулку')"),"Chat picker restores draft and conversation");
            await shell.ExecuteScriptAsync("$('#question').value='Подожди';$('#ask').click()");
            await Until(()=>chatRequests.Count==1);await Task.Delay(120);
            await shell.ExecuteScriptAsync("$('#ask').click()");
            await Until(()=>chatRequests.Count==0);
            Check(first.Turns.Last().Error!=""&&first.Turns.Last().Answer=="","Stop cancels pending response");
            await Chat("Теги","chat");await Task.Delay(180);
            Check(await Is("!$('#notMarkup')&&$('#transcript').innerText.includes('notMarkup')"),"Model output is displayed as inert text");
            Check(ContextOf(first,"https://different.invalid").Count==0,"Switching AI provider starts fresh context");
            book=null;
            Check(SelectedChat().Id==first.Id&&book!.Items.Count==2&&book.Items[0].Name==second.Name&&
                !Encoding.UTF8.GetString(File.ReadAllBytes(BookPath)).Contains("Палитра"),"Protected chat file round-trips the active chat and history");
            using var confirm=new System.Windows.Forms.Timer{Interval=80};
            confirm.Tick+=(_,_)=>{
                var box=OwnedForms.OfType<AyanaDialog>().FirstOrDefault(d=>d.Visible&&d.Text=="Удалить чат?");
                box?.Controls.OfType<Button>().First(b=>b.DialogResult==DialogResult.OK).PerformClick();
            };
            confirm.Start();
            var interrupted=Chat("Подожди","chat",first.Id);
            ChatAction("chatDelete",first.Id,"");
            await interrupted;confirm.Stop();
            book=null;
            Check(SelectedChat().Id==second.Id&&book!.Items.Count==1&&!chatRequests.Any(),"Deleting a pending chat cancels it and preserves the other chat");
            await shell.ExecuteScriptAsync("show('menu');run('dismiss')");
            await Task.Delay(350);
            Check(await Is("panel===''&&$('#drawer').hidden"),"Menu closes after animation");
        }finally{fixtureChat=null;}
    }
    async Task TestMiddle(){
        var first=Active;var page=first.Core!;int count=m.Tabs.Count;int pos=m.Tabs.IndexOf(first)+1;
        await page.ExecuteScriptAsync("document.body.insertAdjacentHTML('beforeend','<a id=\"middleTest\" style=\"position:fixed;left:1px;top:1px;z-index:2147483647;width:200px;height:80px\" href=\"/middle\"><span>Background tab</span></a>')");
        await Task.Delay(200);
        foreach(var type in new[]{"mousePressed","mouseReleased"})
            await page.CallDevToolsProtocolMethodAsync("Input.dispatchMouseEvent",JsonSerializer.Serialize(new{type,x=25,y=19,button="middle",clickCount=1,buttons=type=="mousePressed"?4:0}));
        await Until(()=>m.Tabs.Count>count,4000);
        await Until(()=>m.Tabs[pos].Core!=null&&!m.Tabs[pos].Busy&&m.Tabs[pos].Title=="Ayana web test",20000);
        Check(m.Tabs[pos].MediaHeld&&m.Tabs[pos].Core!.IsMuted&&Active==first,"Middle-click page loads automatically next to opener with playback held");
        var added=m.Tabs[pos];
        Check(m.Tabs.Count==count+1&&Active==first&&first.View!.Visible&&!added.View!.Visible&&added.Url==FixtureUrl+"middle"&&added.Title=="Ayana web test","A real middle click opens exactly one loaded web tab in the background");
        await ShowTabCard(added.Id,new Rectangle(100,0,180,40),false);
        await Until(()=>tabCard.Picture!=null,3000);
        Check(tabCard.Picture!=null&&Active==first&&added.MediaHeld&&added.Core!.IsMuted&&!added.View!.Visible,"Preview for a never-selected background tab preserves focus");
        HideTabCard();Remove(added);
        await page.ExecuteScriptAsync("document.getElementById('middleTest').remove()");
        await ui.CoreWebView2.ExecuteScriptAsync("(()=>{const el=document.createElement('div');el.innerHTML=tile({url:'https://test.ayana.invalid/speed',title:'Test'},false);document.body.append(el);el.firstChild.dispatchEvent(new MouseEvent('auxclick',{button:1,bubbles:true}));el.remove()})()");
        await Until(()=>m.Tabs.Count==count+1&&m.Tabs[pos].Core!=null&&!m.Tabs[pos].Busy&&m.Tabs[pos].Title=="Ayana web test",20000);
        Check(Active==first&&m.Tabs[pos].Url==FixtureUrl+"speed"&&m.Tabs[pos].MediaHeld&&m.Tabs[pos].Core!.IsMuted,"Middle button on a Speed Dial tile preloads the page without playback or a focus change");
        Remove(m.Tabs[pos]);
    }
    async Task TestTabCard(){
        var shell=ui.CoreWebView2;
        var first=Active;
        await first.Core!.ExecuteScriptAsync("document.body.insertAdjacentHTML('beforeend','<div id=\"tabSample\" style=\"position:fixed;inset:0;background:#b44577\"></div>')");
        await Task.Delay(350);
        New(FixtureUrl+"preview");
        await Until(()=>!Active.Busy&&Active.Core!=null&&Active.Title=="Ayana web test");
        var second=Active;
        await Task.Delay(400);
        string target="document.querySelector('.tab[data-id=\""+first.Id+"\"]')";
        await shell.ExecuteScriptAsync("hoverTab("+target+");endPreview()");
        await Task.Delay(450);
        Check(!tabCard.Visible,"A short hover never opens a preview");
        await shell.ExecuteScriptAsync("hoverTab("+target+")");
        await Until(()=>tabCard.Visible,4500);
        await Task.Delay(1000);
        Check(Active==second&&!first.View!.Visible&&tabCard.Picture!=null&&Math.Abs(tabCard.Picture.GetPixel(200,100).R-180)<10,"Hover shows real pixels of a background web tab without selecting it");
        using(var pic=new Bitmap(tabCard.Width,tabCard.Height)){
            tabCard.DrawToBitmap(pic,tabCard.ClientRectangle);
            pic.Save(Path.Combine(AppContext.BaseDirectory,"tab-preview.png"),System.Drawing.Imaging.ImageFormat.Png);
        }
        await shell.ExecuteScriptAsync("endPreview();post('pref','1','vertical')");
        await Until(()=>m.On("vertical")&&!tabCard.Visible);await Task.Delay(240);
        await shell.ExecuteScriptAsync("hoverTab("+target+")");
        await Until(()=>tabCard.Visible&&tabCard.Picture!=null);
        Check(tabCard.Left>100&&Active==second,"Vertical preview placed beside the tab");
        await shell.ExecuteScriptAsync("endPreview();post('pref','0','vertical');post('pref','0','tabPreview')");
        await Until(()=>!m.On("vertical")&&!m.On("tabPreview",true));
        await Task.Delay(250);
        await shell.ExecuteScriptAsync("hoverTab("+target+")");await Task.Delay(480);
        Check(!tabCard.Visible,"Disabling tab previews takes effect immediately");
        await shell.ExecuteScriptAsync("endPreview();post('pref','1','tabPreview')");
        await Until(()=>m.On("tabPreview",true));
        SelectPage(first);Remove(second);
        await first.Core.ExecuteScriptAsync("document.getElementById('tabSample')?.remove()");
        await Task.Delay(250);
    }
    async Task CheckDownload(){
        var view=Active.Core!;
        var original=Active.Url;
        var file=Path.Combine(dir,"ayana-sample.txt");
        view.Navigate(FixtureUrl+"attachment");
        await Until(()=>File.Exists(file)&&jobs.Values.Any(op=>op.State==Microsoft.Web.WebView2.Core.CoreWebView2DownloadState.Completed));
        await Task.Delay(450);
        Check(File.ReadAllText(file)=="Ayana download test"&&Active.Url==original&&Active.View!.Visible&&!Active.Busy&&Active.Error=="",
            "Completed attachment preserves source document and does not show a connection failure");
        Check(!view.IsDefaultDownloadDialogOpen&&await ui.CoreWebView2.ExecuteScriptAsync("panel==='downloads'")=="true",
            "Download stays inside the current browser window without the native flyout");
        var originalPage=Active;
        New(FixtureUrl+"direct");
        string direct=Path.Combine(dir,"ayana-direct.txt");
        await Until(()=>File.Exists(direct)&&jobs.Values.Count(op=>op.State==Microsoft.Web.WebView2.Core.CoreWebView2DownloadState.Completed)>=2);
        await Task.Delay(500);
        Check(Active.DownloadOnly&&Active.Url==""&&Active.Error==""&&!Active.Busy&&File.ReadAllText(direct)=="Ayana download test"&&
            await ui.CoreWebView2.ExecuteScriptAsync("panel==='downloads'")=="true","Download link in an empty tab shows Downloads and saves real bytes");
        await ui.CoreWebView2.ExecuteScriptAsync("show()");
        Remove(Active);SelectPage(originalPage);await Task.Delay(250);
        var sample=new Page();
        sample.StartNavigation(11,FixtureUrl+"attachment");
        sample.CompleteNavigation(11,false,0,Microsoft.Web.WebView2.Core.CoreWebView2WebErrorStatus.Disconnected);
        Check(sample.DownloadStarted(FixtureUrl+"attachment",true)&&sample.Error==""&&sample.DownloadOnly,"Late attachment handoff in a new tab clears spurious offline state");
        sample.StartNavigation(12,FixtureUrl+"link");
        sample.StartNavigation(12,FixtureUrl+"redirect");
        sample.CompleteNavigation(12,false,0,Microsoft.Web.WebView2.Core.CoreWebView2WebErrorStatus.OperationCanceled);
        Check(sample.DownloadStarted(FixtureUrl+"link#download",true)&&sample.DownloadOnly,"Redirected attachment matched by original URL after cancellation");
        sample.StartNavigation(13,FixtureUrl+"other");
        Check(!sample.DownloadStarted(FixtureUrl+"redirect",true)&&sample.CompleteNavigation(13,false,0,Microsoft.Web.WebView2.Core.CoreWebView2WebErrorStatus.Disconnected)&&sample.Error=="Disconnected",
            "An unrelated download cannot suppress an actual network error");
    }
    async Task TestRailAndPlayer(){
        var shell=ui.CoreWebView2;
        var page=Active;
        var site=page.Core!;
        int width=page.View!.Width,left=page.View.Left;
        await shell.ExecuteScriptAsync("document.querySelector('#nav .railButton').click()");
        await Until(()=>!m.On("rail",true)&&page.View!.Width>width);
        Check(page.View.Left<left&&await shell.ExecuteScriptAsync("document.querySelector('#rail').hidden&&document.querySelector('.railButton').getAttribute('aria-expanded')==='false'")=="true",
            "Left sidebar collapse frees page width and keeps expand button");
        Save();Check(!Model.Read(StateFile).On("rail",true),"Sidebar preference persisted");
        var key=new KeyEventArgs(Keys.Alt|Keys.B);KeysDown(this,key);
        await Until(()=>m.On("rail",true)&&page.View!.Width==width);
        Check(key.Handled&&page.View.Left==left,"Alt+B restores sidebar and page bounds");
        await shell.ExecuteScriptAsync("post('pref','1','right')");
        await Until(()=>m.On("right")&&page.View!.Left<left);
        int rightLeft=page.View.Left;
        await shell.ExecuteScriptAsync("document.querySelector('#tools .railButton').click()");
        await Until(()=>!m.On("rail",true)&&page.View!.Width>width);
        Check(page.View.Left==rightLeft,"Right sidebar toggle preserves left edge");
        await shell.ExecuteScriptAsync("show('menu');document.querySelector('#drawer [data-cmd=toggleRail]').click()");
        await Until(()=>m.On("rail",true)&&page.View!.Width==width);
        await shell.ExecuteScriptAsync("post('pref','0','right')");
        await Until(()=>!m.On("right")&&page.View!.Left==left);
        Check(await shell.ExecuteScriptAsync("!!document.querySelector('#addressTools [data-cmd=pip]')")=="true","Mini-player available from address bar");

        // Synthetic animated source, with no external media requests or device access.
        await site.ExecuteScriptAsync("""
          (()=>{
            const sample=document.createElement('video'),canvas=document.createElement('canvas'),ctx=canvas.getContext('2d')
            document.body.prepend(document.createElement('video'),sample)
            sample.id='sample';sample.autoplay=true;sample.muted=true;sample.playsInline=true
            sample.style.cssText='position:fixed;left:8px;top:8px;width:480px;height:270px;z-index:3'
            canvas.width=480;canvas.height=270;let i=0
            window.testTimer=setInterval(()=>{
              const bg=ctx.createLinearGradient(0,0,480,270);bg.addColorStop(0,'#1c203c');bg.addColorStop(1,'#733759')
              ctx.fillStyle=bg;ctx.fillRect(0,0,480,270);ctx.fillStyle='#ff97be'
              ctx.beginPath();ctx.arc(240+100*Math.sin(i++/20),130,24,0,Math.PI*2);ctx.fill()
            },60)
            sample.srcObject=canvas.captureStream(16)
            sample.addEventListener('enterpictureinpicture',e=>window.pipSize=[e.pictureInPictureWindow.width,e.pictureInPictureWindow.height])
          })()
          """);
        for(int i=0;i<60&&await site.ExecuteScriptAsync("document.querySelector('#sample').readyState>=2")!="true";i++)await Task.Delay(100);
        Check(await site.ExecuteScriptAsync("document.querySelector('#sample').videoWidth===480&&typeof window[Symbol.for('ayana.player.v1')]==='object'")=="true","Synthetic video ready and player script active");
        await site.CallDevToolsProtocolMethodAsync("Input.dispatchMouseEvent","""{"type":"mouseMoved","x":228,"y":136,"button":"none"}""");
        await Task.Delay(300);
        Check(await site.ExecuteScriptAsync("!!document.querySelector('[data-ayana-mini]')")=="true","Video hover reveals pop-out button");
        using(var preview=File.Create(Path.Combine(AppContext.BaseDirectory,"player-preview.png")))
            await site.CapturePreviewAsync(Microsoft.Web.WebView2.Core.CoreWebView2CapturePreviewImageFormat.Png,preview);
        await site.CallDevToolsProtocolMethodAsync("Input.dispatchMouseEvent","""{"type":"mousePressed","x":248,"y":36,"button":"left","buttons":1,"clickCount":1}""");
        await site.CallDevToolsProtocolMethodAsync("Input.dispatchMouseEvent","""{"type":"mouseReleased","x":248,"y":36,"button":"left","buttons":0,"clickCount":1}""");
        await Task.Delay(800);
        Program.Report("PiP "+await site.ExecuteScriptAsync("({status:window[Symbol.for('ayana.player.v1')].status(),active:document.pictureInPictureElement?.id,size:window.pipSize})"));
        await Until(()=>miniPage==page&&!miniBusy,5500);
        Check(await site.ExecuteScriptAsync("window.pipSize.every(n=>n>0)&&document.pictureInPictureElement?.id==='sample'")=="true","Real native picture-in-picture window from hover click");
        await ReadVolume();
        Check(playerHwnd!=IntPtr.Zero&&await shell.ExecuteScriptAsync("!!$('#miniSound')")=="true","Volume control locates the WebView2 PiP window and has a toolbar fallback");
        await shell.ExecuteScriptAsync("post('volume',37)");
        await Task.Delay(280);
        Check(await site.ExecuteScriptAsync("document.pictureInPictureElement.volume===0.37&&!document.pictureInPictureElement.muted")=="true","Mini-player volume follows the browser slider");
        SetVolume(0);await Task.Delay(130);
        Check(await site.ExecuteScriptAsync("document.pictureInPictureElement.muted")=="true","Volume zero mutes the native player");
        await site.ExecuteScriptAsync("window.startMiniTime=document.querySelector('#sample').currentTime");
        New();
        await Task.Delay(450);
        Hibernate(true);
        Check(!CanSleep(page)&&!page.Asleep&&await site.ExecuteScriptAsync("document.pictureInPictureElement?.currentTime>window.startMiniTime")=="true","Mini-player continues in background and resists hibernation");
        var newTab=Active;
        await shell.ExecuteScriptAsync("document.querySelector('[data-cmd=returnVideo]').click()");
        await Until(()=>miniPage==null&&page==Active&&!miniBusy);
        Remove(newTab);
        Check(await site.ExecuteScriptAsync("!document.pictureInPictureElement&&document.querySelector('#sample').currentTime>0")=="true","Return to original tab without loading video again");
        key=new KeyEventArgs(Keys.Alt|Keys.P);KeysDown(this,key);
        await Until(()=>miniPage==page&&!miniBusy);
        Check(key.Handled&&await site.ExecuteScriptAsync("document.pictureInPictureElement?.id==='sample'")=="true","Alt+P selects the playable video over an empty one");
        await shell.ExecuteScriptAsync("document.querySelector('#addressTools [data-cmd=pip]').click()");
        await Until(()=>miniPage==null&&!miniBusy);
        Check(await site.ExecuteScriptAsync("!document.pictureInPictureElement")=="true","Toolbar button exits mini-player");
        await site.ExecuteScriptAsync("document.querySelector('#sample').disablePictureInPicture=true");
        await ToggleMini(page);
        Check(miniPage==null&&await site.ExecuteScriptAsync("document.querySelector('#sample').disablePictureInPicture&&!document.pictureInPictureElement")=="true",
            "Site video opt-out respected");
        await site.ExecuteScriptAsync("clearInterval(testTimer);document.querySelector('#sample').srcObject.getTracks().forEach(t=>t.stop());document.querySelectorAll('video').forEach(v=>v.remove())");
        await site.ExecuteScriptAsync("""
          (()=>{
            const f=document.createElement('iframe')
            f.src='https://embedded.ayana.invalid/sample'
            f.allow='picture-in-picture; autoplay'
            f.width=440;f.height=270;f.id='embedded'
            f.style.cssText='position:fixed;left:8px;top:8px;border:0'
            document.body.prepend(f)
          })()
          """);
        await Until(()=>page.Frames.Count==1);
        var embedded=page.Frames.First();
        for(int i=0;i<60&&await VideoEval(site,embedded,"document.querySelector('video')?.readyState>=2")!="true";i++)await Task.Delay(100);
        await ToggleMini(page);
        if(miniPage==null){
            await Task.Delay(250);
            Check(await VideoEval(site,embedded,"!!document.querySelector('[data-ayana-mini]')")=="true","Embedded player offers explicit click when required");
            await site.CallDevToolsProtocolMethodAsync("Input.dispatchMouseEvent","""{"type":"mousePressed","x":216,"y":44,"button":"left","buttons":1,"clickCount":1}""");
            await site.CallDevToolsProtocolMethodAsync("Input.dispatchMouseEvent","""{"type":"mouseReleased","x":216,"y":44,"button":"left","buttons":0,"clickCount":1}""");
            await Task.Delay(650);
            Program.Report("Embedded player "+await VideoEval(site,embedded,"({status:window[Symbol.for('ayana.player.v1')]?.status(),url:location.href,pip:!!document.pictureInPictureElement})"));
            await Until(()=>miniPage!=null,4500);
        }
        Check(miniPage==page&&miniFrame==embedded&&await VideoEval(site,embedded,"!!document.pictureInPictureElement")=="true","Embedded video in another origin opens in native player");
        await VideoEval(site,embedded,"document.exitPictureInPicture();true");
        await Until(()=>miniPage==null,5500);
        Check(!miniWatch.Enabled,"Closing native video clears tab indicator and stops polling");
        await site.ExecuteScriptAsync("document.querySelector('#embedded').remove()");
        await Until(()=>page.Frames.Count==0);
        Check(page.Frames.Count==0,"Removed video frame released");
    }
    async Task TestSearchAndUpdates(){
        var core=ui.CoreWebView2;
        Check(Suggestions.Endpoint("https://example.org","",false)==null&&Suggestions.Endpoint("name@local","",false)==null&&
            Suggestions.Endpoint("test","https://unknown.example",true)==null&&Suggestions.Endpoint("тест","",false)!.Contains("%D1"),
            "Search provider allowlist, URL and email filter");
        Check(Suggestions.Endpoint("Get ","",false)?.EndsWith("q=Get%20")==true&&
            Suggestions.Provider("https://www.google.com/search?client=opera&q={q}")=="Google"&&
            Suggestions.Provider("https://www.google.com.fake.invalid/search?q={q}")=="","Preserve final space and match known provider templates");
        Check(Suggestions.Parse("""["ab",["one","ONE","",null,"two"]]""").SequenceEqual(["one","two"]),"Suggestion parsing and deduplication");
        Check(await core.ExecuteScriptAsync("""
            (()=>{const el=document.querySelector('#query');el.focus();el.value='git';startSuggest(el,false)
            receiveSuggestions({revision:'0',text:'git',items:['obsolete']})
            receiveSuggestions({revision:String(searchSeq),text:'git',items:['git скачать','git команды','git для windows']})
            return searchRows[0].cmd==='searchText'&&searchRows[0].value==='git скачать'&&searchRows.at(-1).cmd==='go'&&!searchPopup.hidden&&searchPopup.innerText.includes('git команды')&&!searchPopup.innerText.includes('obsolete')&&localRows.length>0})()
            """)=="true","Home suggestions, local results and stale response filter");
        await Task.Delay(280);
        using(var output=File.Create(Path.Combine(AppContext.BaseDirectory,"suggestions-preview.png")))
            await core.CapturePreviewAsync(Microsoft.Web.WebView2.Core.CoreWebView2CapturePreviewImageFormat.Png,output);
        Check(await core.ExecuteScriptAsync("""
            (()=>{const el=searchBox,key=k=>el.dispatchEvent(new KeyboardEvent('keydown',{key:k,bubbles:true}))
            key('ArrowDown');key('ArrowDown');const ok=searchIndex===1&&el.value===searchRows[1].value
            key('Escape');const restored=el.value==='git'&&searchPopup.hidden;el.value='';el.blur()
            const bar=document.querySelector('#url');bar.focus();bar.value='git';startSuggest(bar,false)
            const visible=!searchPopup.hidden&&searchBox===bar;hideSuggestions();bar.value='';bar.blur()
            return ok&&restored&&visible})()
            """)=="true","Both inputs, keyboard navigation and Escape");
        Check(await core.ExecuteScriptAsync("(()=>{show('menu');return !!document.querySelector('#releaseCard [data-cmd=updates]')})()")=="true","Main menu contains Update");
        await Task.Delay(260);
        using(var output=File.Create(Path.Combine(AppContext.BaseDirectory,"update-preview.png")))
            await core.CapturePreviewAsync(Microsoft.Web.WebView2.Core.CoreWebView2CapturePreviewImageFormat.Png,output);
        Check(await core.ExecuteScriptAsync("(()=>{show('settings');let absent=!document.querySelector('#drawer [data-cmd=updates]');show();return absent})()")=="true","No duplicate update button in Settings");
        using var signer=ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var pub=Convert.ToBase64String(signer.ExportSubjectPublicKeyInfo());
        var path=Path.Combine(dir,"test-package");
        File.WriteAllBytes(path,[1,2,3]);
        var hash=Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path)));
        var sig=signer.SignData(Encoding.ASCII.GetBytes("AyanaBrowser/win-x64/v1|1.2.3|3|"+hash),HashAlgorithmName.SHA256);
        var item=new ReleaseInfo("1.2.3",3,hash,Convert.ToBase64String(sig));
        item.Validate(pub);item.VerifyFile(path);
        bool Reject(Action operation){try{operation();return false;}catch(InvalidDataException){return true;}}
        Check(Reject(()=>item.Validate(Versions.PublicKey))&&Reject(()=>(item with {Version="1.2.4"}).Validate(pub))&&
            Reject(()=>(item with {Size=4}).Validate(pub)),"Signed manifest rejects wrong key and modified metadata");
        File.WriteAllBytes(path,[1,2,4]);
        Check(Reject(()=>item.VerifyFile(path)),"Tampered payload rejected");
        if(Environment.GetEnvironmentVariable("AYANA_TEST_SUGGESTIONS")=="1"){
            foreach(var (input,query) in new[]{("url","Get "),("query","Get sc")}){
                await core.ExecuteScriptAsync("(()=>{const el=document.getElementById('"+input+"');el.focus();el.value='"+query+"';el.dispatchEvent(new InputEvent('input',{bubbles:true,inputType:'insertText'}))})()");
                var hit=false;
                for(int i=0;i<60&&!hit;i++){
                    await Task.Delay(100);
                    hit=await core.ExecuteScriptAsync("searchRows[0]?.hint==='Google'&&searchRows[0].cmd==='searchText'&&typed==='"+query+"'&&searchBox.id==='"+input+"'")== "true";
                }
                Check(hit,"Live Google completions through "+input+" for ["+query+"]");
                Program.Report("Provider example "+await core.ExecuteScriptAsync("searchRows.filter(x=>x.cmd==='searchText').map(x=>x.value).slice(0,6)"));
                if(input=="query"){
                    await Task.Delay(180);
                    using var output=File.Create(Path.Combine(AppContext.BaseDirectory,"suggestions-live.png"));
                    await core.CapturePreviewAsync(Microsoft.Web.WebView2.Core.CoreWebView2CapturePreviewImageFormat.Png,output);
                }
                await core.ExecuteScriptAsync("(()=>{const el=searchBox;hideSuggestions();el.value='';el.blur()})()");
            }
            foreach(var engine in new[]{"","https://ya.ru/search/?text={q}","https://duckduckgo.com/?q={q}","https://www.bing.com/search?q={q}","https://search.brave.com/search?q={q}"}){
                try{var rows=await Suggestions.Query("minecraft",engine,false,CancellationToken.None);
                    Program.Report($"Live suggestions {engine}: {rows.Length}");}
                catch(Exception e){Program.Report("Live suggestions unavailable "+e.GetType().Name);}
            }
        }
    }
    async Task TestChanges(){
        var shell=ui.CoreWebView2;
        Check(await shell.ExecuteScriptAsync("(()=>{const old=S;S={...S,offerDefault:true};notice();const ok=!!document.querySelector('#notice [data-cmd=chooseDefault]');S=old;notice();return ok})()")=="true","Windows default offer and settings action");
        Check(await shell.ExecuteScriptAsync("(()=>{const old=S;S={...S,store:'mnjggcdmjocbbbhaepdhchncahnbgone'};notice();const ok=!!document.querySelector('#notice [data-cmd=storeInstall]');S=old;notice();return ok})()")=="true","Store page installation prompt");
        Check(await shell.ExecuteScriptAsync("(()=>{const old=S;S={...S,googleBlocked:true};notice();const ok=!!document.querySelector('#notice [data-cmd=altSearch]');S=old;notice();return ok})()")=="true","Google recovery bar");
        var fixture=Path.Combine(dir,"opera-bookmarks");
        File.WriteAllText(fixture,"""
        {"roots":{"custom_root":{
          "speedDial":{"children":[{"children":[{"name":"A","url":"https://a.example/"},{"name":"B","url":"https://b.example/"}]}]},
          "userRoot":{"children":[{"url":"https://marked.example/"}]},
          "trash":{"children":[{"url":"https://deleted.example/"}]}
        }}}
        """);
        var tiles=new List<Link>();
        var art=new Dictionary<string,string>();
        var batch=Transfer.Chromium(fixture,tiles,art);
        var demo=new Model{Quick=[new("B","https://b.example"),new("C","https://c.example")]};
        Transfer.SpeedDial(demo,tiles,art);Transfer.SpeedDial(demo,tiles,art);
        Check(batch.Count==3&&batch.Last().Title=="marked.example"&&string.Concat(demo.Quick.Select(x=>x.Title))=="ABC","Opera custom roots, order, fallback, trash exclusion and deduplication");
        File.WriteAllText(Path.Combine(dir,"Preferences"),"""{"session":{"restore_on_startup":1},"translate_recent_target":"ja","default_search_provider_data":{"mirrored_template_url_data":{"url":"{google:baseURL}search?q={searchTerms}"}}}""");
        Check(Transfer.Preferences(dir,demo)==3&&demo.Get("target")=="ja"&&demo.On("restore")&&demo.Get("engine").Contains("google.com"),"Chromium preference import");
        var inspect=Environment.GetEnvironmentVariable("AYANA_TEST_BOOKMARKS");
        if(!string.IsNullOrEmpty(inspect)){
            tiles.Clear();art.Clear();
            var fixtureProfile=Transfer.Detect().FirstOrDefault(x=>Path.Combine(x.Path,"Bookmarks").Equals(inspect,StringComparison.OrdinalIgnoreCase));
            Check(fixtureProfile!=null&&Transfer.Inventory(fixtureProfile).Tiles>0,"Installed Opera profile auto-discovery and Speed Dial availability");
            var links=Transfer.Chromium(inspect,tiles,art);
            var isolated=new Model();
            Transfer.SpeedDial(isolated,tiles,art);
            Check(tiles.Count>0&&links.Count>=tiles.Count&&art.Count>0&&isolated.Quick[0]==tiles[0],"Read-only Speed Dial check. Tiles="+tiles.Count+" artwork="+art.Count);
        }
        var passwords=Path.Combine(dir,"sample.csv");
        File.WriteAllText(passwords,"name,url,username,password\r\nTest,https://unit.example/login,reader,\"sample,quote\"\"!\"\r\nA,file:///a,x,y\r\n");
        Check(ImportLogins(passwords)==(1,1)&&ImportLogins(passwords)==(0,2)&&ReadVault().Single().Secret=="sample,quote\"!"&&
            !Encoding.UTF8.GetString(File.ReadAllBytes(VaultPath)).Contains("sample"),"CSV quoting, protected vault, invalid origin and duplicate handling");
        File.WriteAllText(passwords,"Сайт;Логин;Пароль\r\nhttps://semicolon.example/;test;\"example;with,comma\"\r\n");
        Check(ImportLogins(passwords)==(1,0)&&ReadVault().Any(x=>x.Secret=="example;with,comma"),"Localized semicolon-delimited CSV with quoted fields");
        File.WriteAllText(passwords,"url\tusername\tpassword\r\nhttps://tab.example/\ttest\tsynthetic\r\n");
        Check(ImportLogins(passwords)==(1,0),"Tab-delimited CSV export");
        var cookies=Path.Combine(dir,"sample.json");
        File.WriteAllText(cookies,"""
        [{"domain":"test.ayana.invalid","name":"test-import","path":"/","httpOnly":true,"secure":true,"value":"123","sameSite":"strict","hostOnly":true},
         {"domain":"test.ayana.invalid","name":"old","value":"1","expirationDate":1},
         {"domain":"test.ayana.invalid","name":"part","value":"2","partitionKey":{}}]
        """);
        var accepted=await ImportCookies(cookies);
        var c=Active.Core!;
        var actual=await c.CookieManager.GetCookiesAsync(FixtureUrl);
        Check(accepted==(1,2)&&actual.Any(x=>x.Name=="test-import"&&x.Value=="123"&&x.IsHttpOnly&&x.IsSecure&&x.IsSession)&&actual.All(x=>x.Name!="old"),"WebView2 cookie import, HttpOnly and session flags, skip expired/partitioned");
        File.WriteAllText(cookies,"""{"cookies":[{"host":"test.ayana.invalid","name":"millis","value":"example","secure":true,"expires":2010000000000}]}""");
        Check(await ImportCookies(cookies)==(1,0)&&(await c.CookieManager.GetCookiesAsync(FixtureUrl)).Any(x=>x.Name=="millis"&&!x.IsSession),"Wrapped cookie JSON, host alias and millisecond expiry");
        Check(DefaultBrowser.Url(["--open","https://example.org/a?x=5"])=="https://example.org/a?x=5"&&DefaultBrowser.Url(["--open","javascript:void(0)"])==""&&DefaultBrowser.Url(["--open","file:///local"])=="","Windows URL validation");
        Check(new Version("0.10.0")>new Version("0.2.0")&&Versions.Current.Build>=0,"Update version ordering");
        Check(GoogleChallenge("https://www.google.com/sorry/index",200)&&GoogleChallenge("https://www.google.com/search?q=a",429)&&!GoogleChallenge("https://google.com.evil.example/sorry/",429)&&GoogleQuery("https://www.google.com/sorry/index?continue=https%3A%2F%2Fwww.google.com%2Fsearch%3Fq%3DSponsorBlock&q=opaque")=="SponsorBlock","Google challenge recognition and original query recovery");
        Check(IsSponsorPage("https://chromewebstore.google.com/detail/sponsorblock-for-youtube/"+SponsorId+"?hl=ru")&&!IsSponsorPage("https://other.invalid/detail/"+SponsorId),"SponsorBlock store URL routing");
        Check(StorePackage.PageId("https://chromewebstore.google.com/detail/"+SponsorId+"?hl=ru")==SponsorId&&
            StorePackage.PageId("https://chromewebstore.google.com/detail/item/invalid")==""&&
            StorePackage.PageId("https://chromewebstore.google.com.evil.invalid/detail/"+SponsorId)==""&&
            StorePackage.PageId("http://chromewebstore.google.com/detail/"+SponsorId)=="","Web Store host, scheme and item ID checks");
        bool invalidCrx=false;
        try{StorePackage.Verify(SponsorId,"not an extension"u8.ToArray());}catch(InvalidDataException){invalidCrx=true;}
        Check(invalidCrx,"Malformed CRX rejected");
        bool rejected=false;
        try{CheckPackage([1,2,3]);}catch(InvalidDataException){rejected=true;}
        Check(rejected,"Reject altered SponsorBlock package");
        Check(Chime(true).Length>8000&&!Chime(true).ToArray().SequenceEqual(Chime(false).ToArray()),"Distinct tab sound waveforms");
        bool called=false;
        fixtureAnswer=prompt=>{called=true;return "ok";};
        await Chat("test","chat");
        Check(called,"AI sends immediately without prompt");
        await c.ExecuteScriptAsync("document.querySelector('article').innerHTML='<b>Test</b> <button>Click</button><textarea>private</textarea>';window.clicked=0;document.querySelector('button').onclick=()=>clicked++");
        fixtureAnswer=prompt=>prompt.Contains("private")?"[]":"""["Перевод","<b>Нажми</b>"]""";
        await Translate();
        Check(Active.TranslationKey!=""&&await c.ExecuteScriptAsync("document.querySelector('button').click();clicked===1&&document.querySelector('article b').textContent==='Перевод'&&document.querySelector('button').childElementCount===0&&document.querySelector('textarea').value==='private'")=="true","In-place translation preserves actions, escapes markup and excludes fields");
        await Translate();fixtureAnswer=null;
        int aiCalls=0,uniqueWords=0;
        await c.ExecuteScriptAsync("""
            window.batch=document.createElement('section')
            for(let i=0;i<129;i++){
              const part=document.createElement('p')
              part.textContent='Paragraph '+(i%117)+' '+'word '.repeat(17)
              batch.append(part)
            }
            document.body.append(batch)
            """);
        fixtureAnswer=prompt=>{
            aiCalls++;
            var words=JsonSerializer.Deserialize<string[]>(prompt)!;
            uniqueWords=words.Length;
            return JsonSerializer.Serialize(words.Select(word=>"OK "+word));
        };
        await Translate("refresh");
        Check(aiCalls==1&&uniqueWords==117&&await c.ExecuteScriptAsync("[...batch.children].every(p=>p.textContent.startsWith('OK Paragraph'))")=="true","One AI call translates all 129 nodes with duplicate and cached strings");
        await Translate();
        Check(await c.ExecuteScriptAsync("[...batch.children].every(p=>p.textContent.startsWith('Paragraph'))")=="true","Restore the entire AI translation in one operation");
        await c.ExecuteScriptAsync("batch.lastChild.textContent='Uncached word'");
        fixtureAnswer=_=>{aiCalls++;return "[]";};
        await Translate("refresh");
        Check(aiCalls==2&&Active.TranslationKey==""&&await c.ExecuteScriptAsync("batch.firstChild.textContent.startsWith('Paragraph')&&batch.lastChild.textContent==='Uncached word'")=="true","Malformed AI output leaves the whole page unchanged without retrying");
        await c.ExecuteScriptAsync("batch.remove();delete window.batch");fixtureAnswer=null;
        int batches=0;m.Prefs["translator"]="cloud";
        testMachine=words=>{batches++;return words.Select(x=>"MT "+x).ToArray();};
        await Translate();await Translate();await Translate();
        Check(batches==1&&await c.ExecuteScriptAsync("document.querySelector('article b').textContent==='MT Test'")=="true","Machine translation reuses cached text");
        await Translate();testMachine=null;m.Prefs.Remove("translator");
        Check(!Active.TranslationShown&&await c.ExecuteScriptAsync("document.querySelector('article b').textContent==='Test'")=="true","Restore original page text");
        Check(await ui.CoreWebView2.ExecuteScriptAsync("!!document.querySelector('#tools [data-cmd=translate]')")=="true","Translate button next to extensions");
        var pipe="ayana-check-"+Guid.NewGuid().ToString("N");
        _=DefaultBrowser.Listen(pipe);
        var previous=Active;
        Check(await Task.Run(()=>DefaultBrowser.Forward(pipe,FixtureUrl+"external")),"Forward to same-user Windows named pipe");
        await Until(()=>Active!=previous&&Active.Url==FixtureUrl+"external"&&!Active.Busy&&Active.Core!=null,15000);
        Check(Active.Title=="Ayana web test","External HTTP(S) link opens in running window");
        await TestDialogsAndExports();
    }
    async Task TestDialogsAndExports(){
        using(var form=new AyanaDialog(this,"Очистить историю?","Удалить журнал и список недавно закрытых вкладок?","Очистить","Отмена",model:m)){
            bool safe=false;
            form.Shown+=(_,_)=>form.BeginInvoke(()=>{
                safe=form.AcceptButton==form.CancelButton;
                using var bitmap=new Bitmap(form.Width,form.Height);
                form.DrawToBitmap(bitmap,form.ClientRectangle);
                bitmap.Save(Path.Combine(AppContext.BaseDirectory,"dialog-preview.png"),System.Drawing.Imaging.ImageFormat.Png);
                form.CancelButton!.PerformClick();
            });
            Check(form.Run(this)==DialogResult.Cancel&&safe,"Styled confirmation defaults to cancellation");
        }
        using(var form=new AyanaDialog(this,"Пароль профиля","","OK","Отмена","",true,model:m))
            Check(form.Masked,"Profile prompt masks secrets");
        using(var form=new AyanaDialog(this,"Запрос разрешения","Сайт запрашивает доступ к камере.","Разрешить","Запретить",
            rememberText:"Запомнить выбор для этого сайта",site:"https://camera.example",model:m)){
            Check(!form.Remember,"Site permission is not remembered by default");
            form.Shown+=(_,_)=>form.BeginInvoke(()=>{
                using var bm=new Bitmap(form.Width,form.Height);form.DrawToBitmap(bm,form.ClientRectangle);
                bm.Save(Path.Combine(AppContext.BaseDirectory,"permission-preview.png"),System.Drawing.Imaging.ImageFormat.Png);
                form.CancelButton!.PerformClick();
            });
            Check(form.Run(this)==DialogResult.Cancel&&!form.Remember,"Dismissed site request retains no permission");
        }
        var sample=Directory.CreateDirectory(Path.Combine(dir,"ExportSamples")).FullName;
        var path=Path.Combine(sample,"Пароли Opera GX (1).csv");
        File.WriteAllText(path,"url,username,password\r\nhttps://file.example/,sample,synthetic\r\n");
        File.WriteAllText(Path.Combine(sample,"Opera GX Passwords.csv"),"csv");
        File.WriteAllText(Path.Combine(sample,"cookies-2026.json"),"""[{"domain":"test.ayana.invalid","name":"wizard","value":"checked","secure":true,"httpOnly":true}]""");
        File.WriteAllText(Path.Combine(sample,"work.csv"),"ignored");
        File.WriteAllText(Path.Combine(sample,"passwords.csv.exe"),"ignored");
        File.WriteAllText(Path.Combine(Directory.CreateDirectory(Path.Combine(sample,"nested")).FullName,"Passwords.csv"),"ignored");
        var found=ExportFinder.Find([sample,sample]);
        Check(found.Count==3&&found.Count(x=>x.Passwords)==2,"Names in two languages, cookies, no unrelated files, no recursion");
        var old=found.First(x=>x.Path==path);
        Check(ExportFinder.Unchanged(old),"Pending export identity matches");
        File.AppendAllText(path,"\r\n");
        Check(!ExportFinder.Unchanged(old),"A changed export requires a new selection");
        var shell=ui.CoreWebView2;
        string root=Path.Combine(dir,"Opera GX Stable");
        var side=Directory.CreateDirectory(Path.Combine(root,"_side_profiles","Test","Default")).FullName;
        File.WriteAllText(Path.Combine(side,"Preferences"),"{}");
        sources=Transfer.Profiles("Opera GX",root).OrderByDescending(x=>x.Name=="Opera GX · Default").ToList();
        Check(sources.Count==2&&Transfer.Inventory(sources[0]).Bookmarks==1&&Transfer.Inventory(sources[1]).Prefs,"Primary Opera profile and separate preferences-only GX profile detected");
        var folder=Directory.CreateDirectory(Path.Combine(dir,"SelectedExports")).FullName;
        var earlier=Path.Combine(folder,"Логины OperaGX.csv");
        File.WriteAllText(earlier,"synthetic");File.SetLastWriteTimeUtc(earlier,DateTime.UtcNow.AddDays(-3));
        for(int i=0;i<45;i++)File.WriteAllText(Path.Combine(folder,$"Firefox Passwords {i}.csv"),"synthetic");
        File.WriteAllText(Path.Combine(folder,"renamed.json"),"[]");
        var filtered=ExportFinder.Find([folder]).Where(x=>ExportFinder.BelongsTo(x,sources[0])).ToList();
        Check(filtered.Count==1&&filtered[0].Path==earlier,"Older Opera export survives 45 newer unrelated matches");
        Check(ExportFinder.Find([folder],folder).Count==47,"Renamed file is visible only in an explicitly selected folder");
        await shell.ExecuteScriptAsync("show('sources')");
        await Until(()=>candidates.Count==3,10000);
        await Task.Delay(350);
        Check(await shell.ExecuteScriptAsync("document.querySelectorAll('#iAccountsFile option').length===4 && !!document.querySelector('#iSessionsFile') && !document.querySelector('#exports').innerText.includes('synthetic')")=="true","Unified wizard detects both export types without exposing secrets");
        Check(await shell.ExecuteScriptAsync("!document.querySelector('#iAccountsFile').value")=="true","Multiple matching exports are not selected automatically");
        using(var png=File.Create(Path.Combine(AppContext.BaseDirectory,"finder-preview.png")))await shell.CapturePreviewAsync(Microsoft.Web.WebView2.Core.CoreWebView2CapturePreviewImageFormat.Png,png);
        int answered=0;
        using var driver=new System.Windows.Forms.Timer{Interval=100};
        driver.Tick+=(_,_)=>{
            var box=OwnedForms.OfType<AyanaDialog>().FirstOrDefault(d=>d.Visible);
            if(box==null)return;
            var button=box.Controls.OfType<Button>().FirstOrDefault(b=>b.DialogResult==DialogResult.OK);
            if(button==null)return;
            answered++;button.PerformClick();
        };
        driver.Start();
        var match=candidates.First(x=>x.Path==path).Id;
        await shell.ExecuteScriptAsync("document.querySelector('#iAccountsFile').value='"+match+"';document.querySelector('#iAccounts').click();document.querySelector('#iSessions').click();document.querySelector('[data-cmd=migrate]').click()");
        await Until(()=>answered>0&&!migrating,15000);
        Check(ReadVault().Any(x=>x.Site=="https://file.example")&&answered==1&&m.Marks.Count>0,"One wizard imports bookmarks and confirmed login export together");
        Check((await Active.Core!.CookieManager.GetCookiesAsync(FixtureUrl)).Any(x=>x.Name=="wizard"&&x.IsHttpOnly),"Session export imported into the selected WebView2 profile");
        await shell.ExecuteScriptAsync("show()");
        var site=Active.Core!;
        var dialogResult=await site.ExecuteScriptAsync("confirm('Fixture decision')").WaitAsync(TimeSpan.FromSeconds(10));
        var inputResult=await site.ExecuteScriptAsync("prompt('Fixture input','example')").WaitAsync(TimeSpan.FromSeconds(10));
        await site.ExecuteScriptAsync("alert('Fixture notice')").WaitAsync(TimeSpan.FromSeconds(10));
        driver.Stop();
        Check(dialogResult=="true"&&inputResult=="\"example\""&&answered==4,"Website confirm, prompt and alert return via native Ayana dialogs");
        New();
        await Task.Delay(250);
        foreach(var f in found)File.Move(f.Path,f.Path+".fixture");
        File.WriteAllText(Path.Combine(root,"Default","Preferences"),"""{"session":{"restore_on_startup":1}}""");
        m.Note="";State(true);
        await shell.ExecuteScriptAsync("document.querySelector('#toast').hidden=true;show('sources')");
        await Until(()=>wizardVisible&&candidates.Count==0&&candidatesSource==sources[0],10000);
        await Task.Delay(450);
        await shell.ExecuteScriptAsync("document.querySelector('#iMarks').click();document.querySelector('#iAccounts').click()");
        await Task.Delay(100);
        using(var png=File.Create(Path.Combine(AppContext.BaseDirectory,"import-preview.png")))await shell.CapturePreviewAsync(Microsoft.Web.WebView2.Core.CoreWebView2CapturePreviewImageFormat.Png,png);
        Check(await shell.ExecuteScriptAsync("!document.querySelector('#iAccounts').disabled && document.querySelector('#iSessions').disabled && !document.querySelector('#iAccountsFile')")=="true","Opera handoff available and unsupported direct session import disabled");
        driver.Start();
        await shell.ExecuteScriptAsync("document.querySelector('[data-cmd=migrate]').click()");
        await Until(()=>WaitingForOpera,8000);await Task.Delay(1100);
        File.WriteAllText(Path.Combine(sample,"Chrome Passwords.csv"),"url,username,password\r\nhttps://ignored.example/,test,ignored\r\n");
        await Task.Delay(1400);
        Check(WaitingForOpera&&answered==4,"Other browser export ignored during Opera transfer");
        File.WriteAllText(Path.Combine(sample,"Opera GX Passwords (3).csv"),"url,username,password\r\nhttps://fresh.example/,new,synthetic\r\n");
        await Until(()=>answered==5&&!WaitingForOpera,16000);
        Check(ReadVault().Any(x=>x.Site=="https://fresh.example")&&ReadVault().All(x=>x.Site!="https://ignored.example"),"New Opera export discovered and imported after approval without a file picker");
        driver.Stop();
        await shell.ExecuteScriptAsync("show()");
        await Until(()=>!wizardVisible);
        await shell.ExecuteScriptAsync("show('sources')");
        await Until(()=>wizardVisible&&candidates.Count==1,10000);
        _=BeginOperaHandoff(0);
        await Until(()=>WaitingForOpera);
        await shell.ExecuteScriptAsync("show()");
        await Until(()=>!WaitingForOpera);
        Check(!wizardVisible,"Closing wizard cancels file monitoring");
        await shell.ExecuteScriptAsync("show('sources')");
        await Until(()=>wizardVisible&&candidatesSource==sources[0]);
        chosenExports=folder;
        await FindExports("0");
        await Task.Delay(350);
        Check(candidates.Any(x=>x.Path==Path.Combine(folder,"renamed.json"))&&
            await shell.ExecuteScriptAsync("!!document.querySelector('[data-cmd=exportFolder]')&&document.querySelector('#exports').innerText.includes('SelectedExports')")=="true",
            "Chosen export directory integrated into profile picker");
        await shell.ExecuteScriptAsync("show()");
        await Until(()=>!wizardVisible);
        Check(chosenExports==null&&candidates.Count==0,"Closing wizard releases chosen folder and matches");
    }
    async Task CheckEditor(){
        var shell=ui.CoreWebView2;
        await Extensions("extensions","");
        await Task.Delay(250);
        var listing=Active;
        string click="document.querySelector('.extBtn[data-v=\""+CookieEditorId+"\"]').click()";
        New();
        await Task.Delay(250);
        await shell.ExecuteScriptAsync(click);
        await Task.Delay(550);
        Check(extensionView==null&&await shell.ExecuteScriptAsync("!panel && document.querySelector('#toast').innerText.includes('Cookie-Editor')")=="true",
            "Cookie-Editor explains when the tab has no site");
        Navigate(FixtureUrl+"one");
        await Until(()=>Active.Core!=null&&!Active.Busy&&Active.Title=="Ayana web test");
        var first=Active;
        New(EditorFixture+"two");
        await Until(()=>Active.Core!=null&&!Active.Busy&&Active.Title=="Ayana web test");
        var second=Active;
        async Task OpenSite(Page page){
            SelectPage(page);await Task.Delay(250);
            await shell.ExecuteScriptAsync(click);
            await Until(()=>extensionView?.Visible==true&&extensionView.CoreWebView2.Source.Contains("cookie-list.html"));
            var panel=extensionView!.CoreWebView2;
            await panel.ExecuteScriptAsync("""
              window.ayanaQueryTest={};
              chrome.tabs.query({active:true,currentWindow:true},items=>ayanaQueryTest.callback=items[0]?.url);
              chrome.tabs.query({active:true,currentWindow:true}).then(items=>ayanaQueryTest.promise=items[0]?.url);
              chrome.permissions.getAll().then(p=>ayanaQueryTest.origins=p.origins.length);
              """);
            for(int i=0;i<55;i++){
                if(await panel.ExecuteScriptAsync("!!document.querySelector('#request-permission')")=="true")break;
                await Task.Delay(120);
            }
            var expected=JsonSerializer.Serialize(page.Url);
            Check(await panel.ExecuteScriptAsync("ayanaQueryTest.callback==="+expected+" && ayanaQueryTest.promise==="+expected)=="true"&&
                await shell.ExecuteScriptAsync("document.querySelector('#panelHead').innerText.includes('"+ShieldHost(page.Url)+"')")=="true",
                "Cookie-Editor selects the intended website in both forms of tabs.query");
            Check(await panel.ExecuteScriptAsync("ayanaQueryTest.origins===0 && !!document.querySelector('#request-permission') && !document.querySelector('#permission-impossible')")=="true"&&
                !panel.Settings.IsWebMessageEnabled&&!panel.Settings.AreHostObjectsAllowed,
                "Cookie-Editor requests site permission with no automatic grants or host bridge");
        }
        await OpenSite(first);
        SelectPage(second);await Task.Delay(250);
        Check(extensionView==null&&editorPage==null,"Changing tabs closes Cookie-Editor for the old site");
        await OpenSite(second);
        Navigate(EditorFixture+"next");
        await Until(()=>!Active.Busy&&Active.Url.EndsWith("next"));
        Check(extensionView==null&&editorPage==null,"Navigation closes Cookie-Editor for the previous page");
        SelectPage(listing);Remove(first);Remove(second);
        await Task.Delay(300);
    }
    async Task TestWebStore(){
        var profile=await Profile();
        const string other="ddkjiahejlhfcafbddmgiahcphecmpfh";
        int answered=0;
        using var driver=new System.Windows.Forms.Timer{Interval=120};
        driver.Tick+=(_,_)=>{
            var box=OwnedForms.OfType<AyanaDialog>().FirstOrDefault(d=>d.Visible&&d.Text=="Установить расширение?");
            if(box==null)return;
            using var png=new Bitmap(box.Width,box.Height);
            box.DrawToBitmap(png,box.ClientRectangle);
            png.Save(Path.Combine(AppContext.BaseDirectory,"extension-permissions.png"),System.Drawing.Imaging.ImageFormat.Png);
            var choice=answered++==0?DialogResult.Cancel:DialogResult.OK;
            box.Controls.OfType<Button>().First(b=>b.DialogResult==choice).PerformClick();
        };
        driver.Start();
        foreach(var id in new[]{SponsorId,other,CookieEditorId}){
            New(StoreFixture+id);
            await Until(()=>Active.Core!=null&&Active.NavigationId!=0&&!Active.Busy&&Active.Title=="Store fixture",20000);
            await Task.Delay(300);
            var core=Active.Core!;
            var shell=ui.CoreWebView2;
            Check(await shell.ExecuteScriptAsync("document.querySelector('#notice [data-cmd=storeInstall]')?.dataset.v==='"+id+"'")=="true","Store action for "+id);
            if(id==SponsorId){
                await core.CallDevToolsProtocolMethodAsync("Input.dispatchMouseEvent","""{"type":"mousePressed","x":60,"y":32,"button":"left","buttons":1,"clickCount":1}""");
                await core.CallDevToolsProtocolMethodAsync("Input.dispatchMouseEvent","""{"type":"mouseReleased","x":60,"y":32,"button":"left","buttons":0,"clickCount":1}""");
                await Task.Delay(650);
                Program.Report("Store click dispatched "+(storeTarget==id)+" page "+Active.Title+" status "+storeStatus);
                await Until(()=>storeTarget==id&&sponsorRequest==null,90000);
                Check(answered==1&&(await profile.GetBrowserExtensionsAsync()).All(x=>x.Id!=id)&&Active.Title=="Store fixture","Store click routes to permission review and Cancel leaves no installation");
            }
            await shell.ExecuteScriptAsync("document.querySelector('#notice [data-cmd=storeInstall]').click()");
            await Until(()=>storeTarget==id&&sponsorRequest!=null,7000);
            await Until(()=>sponsorRequest==null,95000);
            Program.Report("Store result "+storeStatus);
            Check((await profile.GetBrowserExtensionsAsync()).Any(x=>x.Id==id&&x.IsEnabled),"Verified store package loaded with original ID "+id);
            await CheckButtons(id);
            if(id==CookieEditorId)await CheckEditor();
            var prior=answered;
            await InstallStore(id);
            Check((await profile.GetBrowserExtensionsAsync()).Count(x=>x.Id==id)==1&&answered==prior,"Duplicate store install ignored");
            await shell.ExecuteScriptAsync("show()");
            var file=ManagedFolder(dir,id,m.Get("storeFolder."+id));
            var ext=(await profile.GetBrowserExtensionsAsync()).Single(x=>x.Id==id);
            await ext.RemoveAsync();
            RemoveStoreFolder(id,m.Get("storeFolder."+id));
            Check(!Directory.Exists(file),"Temporary extension files removed after uninstall");
        }
        driver.Stop();
        var data=await StorePackage.Fetch(SponsorId,Microsoft.Web.WebView2.Core.CoreWebView2Environment.GetAvailableBrowserVersionString(),CancellationToken.None);
        bool Reject(string id){try{StorePackage.Verify(id,data);return false;}catch(InvalidDataException){return true;}}
        Check(Reject(other),"Web Store package for a different listing rejected");
        data[^1]^=1;
        Check(Reject(SponsorId),"Modified Web Store archive rejected");
    }
    async Task TestConnections(){
        var version=await Versions.Check();
        Program.Report("GitHub signed release "+(version?.ToString()??"(none)"));
        New("https://www.google.com/search?q=SponsorBlock");
        await Until(()=>Active.NavigationId!=0&&!Active.Busy,45000);
        await Task.Delay(1500);
        var results=await Active.Core!.ExecuteScriptAsync("!!document.querySelector('#search,#rso,#result-stats')");
        Program.Report("Google results="+results+" challenge="+Active.GoogleBlocked+" engineError="+Active.Error);
        await Sponsor();
        var installed=(await (await Profile()).GetBrowserExtensionsAsync()).Any(x=>x.Id==m.Get("sponsorId")&&x.IsEnabled);
        Check(installed,"Official SponsorBlock archive fetched, verified and enabled in isolated WebView2");
        await Sponsor();
        Check((await (await Profile()).GetBrowserExtensionsAsync()).Count(x=>x.Id==m.Get("sponsorId"))==1,"Repeat SponsorBlock install keeps a single extension");
    }
}
