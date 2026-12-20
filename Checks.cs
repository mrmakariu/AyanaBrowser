using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
namespace Ayana;

internal sealed partial class Browser
{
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
        Check(Active.TranslationKey==""&&await c.ExecuteScriptAsync("document.querySelector('article b').textContent==='Test'")=="true","Restore original page text");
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
        foreach(var id in new[]{SponsorId,other}){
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
