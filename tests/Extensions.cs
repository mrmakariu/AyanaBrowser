using Microsoft.Web.WebView2.Core;
using System.Text;
namespace Ayana;
internal sealed partial class Browser
{
    // The standalone extension run has no Spotify artwork fixtures.
    static void CoverRoutes(CoreWebView2 core){}
    const string PageUrl="https://test.ayana.invalid/article";
    const string ScriptUrl="https://pagead2.googlesyndication.com/pagead/js/adsbygoogle.js";
    static void TestRoutes(CoreWebView2 core){
        foreach(var url in new[]{PageUrl,ScriptUrl})
            core.AddWebResourceRequestedFilter(url,CoreWebView2WebResourceContext.All,CoreWebView2WebResourceRequestSourceKinds.All);
        core.WebResourceRequested+=(_,e)=>{
            if(e.Request.Uri!=PageUrl&&e.Request.Uri!=ScriptUrl)return;
            var script=e.Request.Uri==ScriptUrl;
            var content=Encoding.UTF8.GetBytes(script?"window.fixture=1;":"<!doctype html><meta charset=utf-8><title>Fixture</title><article>Local content</article><script src=\""+ScriptUrl+"\" onerror=\"window.fixture=-1\"></script>");
            e.Response=core.Environment.CreateWebResourceResponse(new MemoryStream(content),200,"OK","Content-Type: "+(script?"text/javascript":"text/html")+"; charset=utf-8\r\nCache-Control: no-store");
        };
    }
    async Task SampleExtension(string label){
        New(PageUrl);
        for(int i=0;i<100&&(Active.Core==null||Active.Busy);i++)await Task.Delay(100);
        await Task.Delay(3200);
        if(Active.Core==null||Active.Error!="")throw new Exception("Test page failed");
        var result=await Active.Core.ExecuteScriptAsync("({fixture:window.fixture||0,mode:document.documentElement.getAttribute('data-darkreader-mode'),styles:document.querySelectorAll('style.darkreader').length})");
        Program.Report(label+" "+result);
    }
    async Task TestBrowser(){
        try{
            m.Prefs["shield"]="0";
            await SampleExtension("BASELINE");
            var path=Environment.GetEnvironmentVariable("AYANA_TEST_EXTENSION");
            if(string.IsNullOrEmpty(path))throw new Exception("Missing AYANA_TEST_EXTENSION");
            var ext=await (await Profile()).AddBrowserExtensionAsync(path);
            Program.Report($"ADD {ext.Name} {ext.Id} enabled={ext.IsEnabled}");
            await Task.Delay(2000);
            await SampleExtension("PAGE1");
            await SampleExtension("PAGE2");
            await ext.EnableAsync(false);
            Program.Report($"DISABLED {!ext.IsEnabled}");
            await ext.RemoveAsync();
            Program.Report("REMOVED");
        }catch(Exception e){Program.Report("ERROR "+e.Message);Environment.ExitCode=1;}
        finally{Close();}
    }
}
