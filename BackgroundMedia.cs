using Microsoft.Web.WebView2.Core;
using System.Runtime.InteropServices;
namespace Ayana;

internal sealed partial class Browser
{
    // Installed before document scripts, only for a middle-click tab that has never been shown.
    static readonly Lazy<string> HoldSource=new(()=>{
        using var resource=typeof(Browser).Assembly.GetManifestResourceStream("Assets.hold.js")!;
        using var reader=new StreamReader(resource);
        return reader.ReadToEnd();
    });
    const string ReleaseScript="window[Symbol.for('ayana.media.release')]?.();true";
    async Task HoldMedia(Page page,CoreWebView2 core){
        var id=await core.AddScriptToExecuteOnDocumentCreatedAsync(HoldSource.Value);
        if(page.Core!=core)return;
        if(!page.MediaHeld){core.RemoveScriptToExecuteOnDocumentCreated(id);return;}
        page.MediaHook=id;
        // A selection can race a redirect or the first document of a cross-origin frame.
        core.DOMContentLoaded+=(_,_)=>{
            if(page.Core==core&&!page.MediaHeld)_=VideoEval(core,null,ReleaseScript);
        };
        core.FrameCreated+=(_,e)=>{
            var frame=e.Frame;
            frame.DOMContentLoaded+=(_,_)=>{
                if(page.Core==core&&!page.MediaHeld)_=VideoEval(core,frame,ReleaseScript);
            };
        };
    }
    void ReleaseMedia(Page page){
        if(!page.MediaHeld||page.Core is not {} core)return;
        page.MediaHeld=false;
        if(page.MediaHook is {} id){
            try{core.RemoveScriptToExecuteOnDocumentCreated(id);}
            catch(COMException){}
            page.MediaHook=null;
        }
        core.IsMuted=page.Muted;
        _=VideoEval(core,null,ReleaseScript);
        foreach(var frame in page.Frames.ToArray())_=VideoEval(core,frame,ReleaseScript);
    }
}
