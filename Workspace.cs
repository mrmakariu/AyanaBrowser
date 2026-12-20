using System.Text.Json;
using Microsoft.Web.WebView2.Core;

namespace Ayana;

internal sealed partial class Browser
{
    readonly Panel divider=new(){Visible=false,Cursor=Cursors.VSplit,TabStop=false};
    int splitRatio=50;
    int dragAnchor;
    int DividerWidth=>Math.Max(7,(int)Math.Round(9d*DeviceDpi/96));
    int LeftWidth=>Math.Max(1,(viewport.Width-DividerWidth)*splitRatio/100);
    void SetupDivider(){
        splitRatio=Math.Clamp(m.Num("splitRatio",50),15,85);
        Controls.Add(divider);
        divider.Paint+=(_,e)=>{
            int h=Math.Min(divider.Height,44*DeviceDpi/96);
            using var brush=new SolidBrush(divider.Capture?Color.HotPink:Color.FromArgb(153,137,161));
            e.Graphics.FillRectangle(brush,(divider.Width-3)/2,(divider.Height-h)/2,3,h);
        };
        divider.MouseDown+=(_,e)=>{
            if(e.Button!=MouseButtons.Left)return;
            if(e.Clicks==2){divider.Capture=false;SetSplitRatio(50);return;}
            dragAnchor=e.X;divider.Capture=true;divider.Invalidate();
        };
        divider.MouseMove+=(_,e)=>{
            if(!divider.Capture||e.Button!=MouseButtons.Left||Other==null)return;
            int x=divider.Left+e.X-viewport.Left-dragAnchor;
            SetSplitRatio((int)Math.Round(100d*x/Math.Max(1,viewport.Width-DividerWidth)));
        };
        divider.MouseUp+=(_,_)=>divider.Capture=false;
        divider.MouseCaptureChanged+=(_,_)=>divider.Invalidate();
    }
    void SetSplitRatio(int percent){
        if(splitRatio==Math.Clamp(percent,15,85))return;
        splitRatio=Math.Clamp(percent,15,85);
        m.Prefs["splitRatio"]=splitRatio.ToString();
        Dirty();LayoutViews();
        Send(new{kind="ratio",percent=splitRatio});
    }
    void PlaceDivider(bool paired){
        if(!paired||viewport.Width<DividerWidth+2||viewport.Height<=0){divider.Visible=false;return;}
        divider.Bounds=new Rectangle(viewport.Left+LeftWidth,viewport.Top,DividerWidth,viewport.Height);
        divider.BackColor=m.On("light")?Color.FromArgb(235,229,240):Color.FromArgb(39,36,46);
        if(!divider.Visible){divider.Visible=true;divider.BringToFront();}
    }
    static bool MenuActivation(Message msg)=>msg.Msg==0x112&&((long)msg.WParam&0xfff0)==0xf100&&msg.LParam==0;
    protected override bool ProcessDialogKey(Keys keyData){
        if((keyData&Keys.KeyCode) is Keys.Menu or Keys.ShiftKey or Keys.LMenu or Keys.RMenu)
            return false;
        return base.ProcessDialogKey(keyData);
    }

    bool capturingPage;
    string lastShot="";
    async Task<string> FullShot(Page page){
        if(capturingPage||page.Core==null||page.Error!="")return "";
        capturingPage=true;
        var core=page.Core;var nav=page.NavigationId;
        try{
            using var metrics=JsonDocument.Parse(await core.CallDevToolsProtocolMethodAsync("Page.getLayoutMetrics","{}"));
            var size=metrics.RootElement.GetProperty("cssContentSize");
            var width=Math.Ceiling(size.GetProperty("width").GetDouble());
            var height=Math.Ceiling(size.GetProperty("height").GetDouble());
            if(width<1||height<1||page.Core!=core||page.NavigationId!=nav)throw new InvalidOperationException();
            // Bound bitmap size on long feeds, without resizing or scrolling the page.
            var physicalScale=Math.Max(1,DeviceDpi/96d*page.Zoom);
            double scale=Math.Min(1,Math.Min(30000/Math.Max(width,height),Math.Sqrt(48000000/(width*height)))/physicalScale);
            var args=JsonSerializer.Serialize(new{format="png",fromSurface=true,captureBeyondViewport=true,
                clip=new{x=0,y=0,width,height,scale}});
            var raw=await core.CallDevToolsProtocolMethodAsync("Page.captureScreenshot",args);
            if(!IsLive||page.Core!=core||page.NavigationId!=nav)return "";
            var folder=Program.Test?dir:Environment.GetFolderPath(Environment.SpecialFolder.MyPictures,Environment.SpecialFolderOption.Create);
            if(string.IsNullOrEmpty(folder))throw new IOException();
            var path=Path.Combine(folder,"AyanaBrowser","Ayana-"+DateTime.Now.ToString("yyyyMMdd-HHmmss-fff")+".png");
            await Task.Run(()=>{
                using var result=JsonDocument.Parse(raw);
                var bytes=result.RootElement.GetProperty("data").GetBytesFromBase64();
                if(bytes.Length<24)throw new InvalidDataException();
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                using var file=new FileStream(path,FileMode.CreateNew,FileAccess.Write);
                file.Write(bytes);
            });
            lastShot=path;
            Send(new{kind="shotSaved",name=Path.GetFileName(path),scaled=scale<1});
            return path;
        }catch(Exception){
            Toast(T("Не удалось сохранить снимок всей страницы. Проверьте папку «Изображения» и повторите.","Full page capture failed. Check Pictures and try again."),2);
            return "";
        }finally{capturingPage=false;}
    }
}
