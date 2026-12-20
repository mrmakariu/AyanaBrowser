using System.Text;
using System.Text.Json;
namespace Ayana;

internal sealed partial class Browser
{
    async Task TestChanges(){
        var shell=ui.CoreWebView2;
        Check(await shell.ExecuteScriptAsync("(()=>{const old=S;S={...S,offerDefault:true};notice();const ok=!!document.querySelector('#notice [data-cmd=chooseDefault]');S=old;notice();return ok})()")=="true","Windows default offer and settings action");
        Check(await shell.ExecuteScriptAsync("(()=>{const old=S;S={...S,store:true};notice();const ok=!!document.querySelector('#notice [data-cmd=sponsor]');S=old;notice();return ok})()")=="true","Store page installation prompt");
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
            var links=Transfer.Chromium(inspect,tiles,art);
            var isolated=new Model();
            Transfer.SpeedDial(isolated,tiles,art);
            Check(tiles.Count>0&&links.Count>=tiles.Count&&art.Count>0&&isolated.Quick[0]==tiles[0],"Read-only Speed Dial check. Tiles="+tiles.Count+" artwork="+art.Count);
        }
        var passwords=Path.Combine(dir,"sample.csv");
        File.WriteAllText(passwords,"name,url,username,password\r\nTest,https://unit.example/login,reader,\"sample,quote\"\"!\"\r\nA,file:///a,x,y\r\n");
        Check(ImportLogins(passwords)==(1,1)&&ImportLogins(passwords)==(0,2)&&ReadVault().Single().Secret=="sample,quote\"!"&&
            !Encoding.UTF8.GetString(File.ReadAllBytes(VaultPath)).Contains("sample"),"CSV quoting, protected vault, invalid origin and duplicate handling");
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
        Check(DefaultBrowser.Url(["--open","https://example.org/a?x=5"])=="https://example.org/a?x=5"&&DefaultBrowser.Url(["--open","javascript:void(0)"])==""&&DefaultBrowser.Url(["--open","file:///local"])=="","Windows URL validation");
        Check(Versions.Latest(["v0.2.0","v0.10.0","v9.0.0-beta","xyz"])==new Version("0.10.0"),"Update tag ordering and prerelease exclusion");
        Check(GoogleChallenge("https://www.google.com/sorry/index",200)&&GoogleChallenge("https://www.google.com/search?q=a",429)&&!GoogleChallenge("https://google.com.evil.example/sorry/",429)&&GoogleQuery("https://www.google.com/sorry/index?continue=https%3A%2F%2Fwww.google.com%2Fsearch%3Fq%3DSponsorBlock&q=opaque")=="SponsorBlock","Google challenge recognition and original query recovery");
        Check(IsSponsorPage("https://chromewebstore.google.com/detail/sponsorblock-for-youtube/"+SponsorId+"?hl=ru")&&!IsSponsorPage("https://other.invalid/detail/"+SponsorId),"SponsorBlock store URL routing");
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
    }
    async Task TestConnections(){
        var version=await Versions.Check();
        Program.Report("GitHub latest tag "+(version?.ToString()??"(none)"));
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
