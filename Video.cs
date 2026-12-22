using Microsoft.Web.WebView2.Core;
using System.Runtime.InteropServices;
using Timer=System.Windows.Forms.Timer;
namespace Ayana;

internal sealed partial class Browser
{
    const string MiniUrl="https://ayana.invalid/video-popout";
    const string MiniScript="window[Symbol.for('ayana.player.v1')]?.";
    static readonly Lazy<string> VideoSource=new(()=>{
        using var resource=typeof(Browser).Assembly.GetManifestResourceStream("Assets.video.js")!;
        using var reader=new StreamReader(resource);
        return reader.ReadToEnd();
    });
    readonly Timer miniWatch=new(){Interval=1100};
    Page? miniPage;
    CoreWebView2Frame? miniFrame;
    bool miniBusy,watchBusy;

    // The local window request carries no command. Only the browser's PiP state matters.
    readonly HashSet<Page> miniPending=[];
    async Task MiniSignal(Page page){
        if(!IsLive||closing||page.Core is not CoreWebView2 core||!miniPending.Add(page))return;
        try{
            var docs=new List<CoreWebView2Frame?>{null};
            docs.AddRange(page.Frames.Take(64));
            var checks=docs.Select(f=>VideoEval(core,f,"!!document.pictureInPictureElement"));
            var values=await Task.WhenAll(checks);
            if(!IsLive||closing||page.Core!=core||!m.Tabs.Contains(page))return;
            int index=Array.IndexOf(values,"true");
            if(index>=0)SetMini(page,docs[index]);
            else if(page==miniPage)await CheckMini();
        }finally{miniPending.Remove(page);}
    }
    void RegisterFrame(Page page,CoreWebView2Frame frame){
        if(!page.Frames.Add(frame))return;
        frame.Destroyed+=(_,_)=>page.Frames.Remove(frame);
        try{frame.FrameCreated+=(_,e)=>RegisterFrame(page,e.Frame);}
        catch(NotImplementedException){}
    }
    async Task PrepareVideo(Page page,CoreWebView2 core){
        core.FrameCreated+=(_,e)=>{if(page.Core==core)RegisterFrame(page,e.Frame);};
        try{
            await core.AddScriptToExecuteOnDocumentCreatedAsync(VideoSource.Value.Replace("__AYANA_EN__",En?"true":"false"));
        }catch(Exception e) when(e is COMException or InvalidOperationException or NotImplementedException){}
    }
    static async Task<string> VideoEval(CoreWebView2 core,CoreWebView2Frame? frame,string expression){
        try{
            var task=frame==null?core.ExecuteScriptAsync(expression):frame.ExecuteScriptAsync(expression);
            return (await task.WaitAsync(TimeSpan.FromMilliseconds(1600))).Trim('"');
        }catch(Exception e) when(e is COMException or InvalidOperationException or NotImplementedException or TimeoutException or ArgumentException){
            return "";
        }
    }
    static async Task<(CoreWebView2Frame? Frame,int Score)> ProbeVideo(CoreWebView2 core,CoreWebView2Frame? frame){
        var response=await VideoEval(core,frame,MiniScript+"probe()");
        return (frame,int.TryParse(response,out int n)?n:0);
    }
    void SetMini(Page? page,CoreWebView2Frame? frame=null){
        if(shortsPage!=null)ReturnShorts();
        miniPage=page;
        miniFrame=frame;
        miniWatch.Enabled=page!=null;
        StartVolume();
        if(!closing)State();
    }
    async Task CheckMini(){
        if(watchBusy||miniBusy||!IsLive||closing||miniPage is not Page page)return;
        watchBusy=true;
        var frame=miniFrame;
        try{
            var core=page.Core;
            if(core==null||!m.Tabs.Contains(page)||frame!=null&&!page.Frames.Contains(frame)){
                SetMini(null);return;
            }
            var open=await VideoEval(core,frame,"!!document.pictureInPictureElement");
            if(IsLive&&!closing&&!miniBusy&&miniPage==page&&frame==miniFrame&&open=="false")SetMini(null);
            else if(open=="true"&&IsLive&&!closing)await ReadVolume();
        }finally{watchBusy=false;}
    }
    async Task ToggleMini(Page page,bool leave=false){
        if(miniBusy||closing||!IsLive)return;
        if(shortsPage==page||shortsPage!=null&&page.Core==null){
            ReturnShorts();return;
        }
        if(!leave&&IsShorts(page.Core?.Source)&&miniPage!=page){await PopShorts(page);return;}
        if(page.Core==null&&miniPage is Page home&&m.Tabs.Contains(home)){
            SelectPage(home);page=home;leave=true;
        }
        if(page.Core is not CoreWebView2 core){
            Toast(T("Откройте страницу с видео.","Open a page with a video."));return;
        }
        var navigation=page.NavigationId;
        bool Valid()=>IsLive&&!closing&&page.Core==core&&page.NavigationId==navigation&&m.Tabs.Contains(page);
        miniBusy=true;
        try{
            var chosen=miniPage==page?miniFrame:null;
            if(!leave&&miniPage!=page){
                var probes=new List<Task<(CoreWebView2Frame? Frame,int Score)>>{ProbeVideo(core,null)};
                foreach(var frame in page.Frames.Take(64).ToArray())probes.Add(ProbeVideo(core,frame));
                var scores=await Task.WhenAll(probes);
                if(!Valid()||page!=Active&&page!=Other)return;
                var best=scores.MaxBy(x=>x.Score);
                if(best.Score<=0){
                    var message=scores.Any(x=>x.Score==-2)?
                        T("Сайт или видеоплеер ограничивает этот режим.","This site or video player restricts picture-in-picture."):
                        scores.Any(x=>x.Score==-1)?T("Запустите видео и попробуйте ещё раз.","Start the video and try again."):
                        T("На странице нет доступного видео.","No available video on this page.");
                    Toast(message,3);return;
                }
                chosen=best.Frame;
            }else if(miniPage!=page)return;
            var reply=await VideoEval(core,chosen,MiniScript+(leave?"run(true)":"run(false)"));
            for(int i=0;reply=="pending"&&i<28&&Valid();i++){
                await Task.Delay(80);
                if(!Valid())return;
                reply=await VideoEval(core,chosen,MiniScript+"status()");
            }
            if(!Valid())return;
            if(reply=="on"){SetMini(page,chosen);return;}
            if(reply=="off"){SetMini(null);return;}
            Toast(reply switch{
                "gesture"=>T("Нажмите «Мини-плеер» на самом видео.","Click Pop out video on the video itself."),
                "blocked"=>T("Сайт или видеоплеер ограничивает этот режим.","This site or video player restricts picture-in-picture."),
                "waiting"=>T("Запустите видео и повторите попытку.","Start the video and try again."),
                _=>T("Не удалось переключить мини-плеер.","Could not switch picture-in-picture mode.")
            },3);
        }catch(Exception e) when(e is COMException or InvalidOperationException or ArgumentException){
            if(IsLive&&!closing)Toast(T("Видео больше недоступно.","Video is no longer available."),3);
        }finally{miniBusy=false;}
    }
}
