using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using Microsoft.Web.WebView2.Core;

namespace Ayana;

// A native child can cover a site WebView2 without displacing or focusing it.
internal sealed class TabCard:Control
{
    internal string Heading="",Address="",Status="";
    internal Bitmap? Picture;
    internal bool Light;
    internal TabCard(){
        TabStop=false;Enabled=false;Visible=false;
        SetStyle(ControlStyles.UserPaint|ControlStyles.OptimizedDoubleBuffer|ControlStyles.AllPaintingInWmPaint,true);
    }
    internal void UpdatePicture(Bitmap? bitmap){
        var old=Picture;Picture=bitmap;old?.Dispose();Invalidate();
    }
    protected override void Dispose(bool disposing){
        if(disposing){Picture?.Dispose();Picture=null;}
        base.Dispose(disposing);
    }
    static GraphicsPath Round(Rectangle box,int diameter){
        var path=new GraphicsPath();
        path.AddArc(box.Left,box.Top,diameter,diameter,180,90);
        path.AddArc(box.Right-diameter,box.Top,diameter,diameter,270,90);
        path.AddArc(box.Right-diameter,box.Bottom-diameter,diameter,diameter,0,90);
        path.AddArc(box.Left,box.Bottom-diameter,diameter,diameter,90,90);
        path.CloseFigure();return path;
    }
    internal void Place(Rectangle rect){
        Bounds=rect;
        using var shape=Round(ClientRectangle,Math.Max(12,Width/11));
        Region=new Region(shape);
    }
    protected override void OnPaint(PaintEventArgs e){
        var g=e.Graphics;g.SmoothingMode=SmoothingMode.AntiAlias;
        int U(int n)=>(int)Math.Round(n*Width/296.0);
        var fg=Light?Color.FromArgb(43,28,47):Color.WhiteSmoke;
        var sub=Light?Color.FromArgb(115,89,113):Color.FromArgb(198,180,200);
        g.Clear(Light?Color.FromArgb(255,249,253):Color.FromArgb(35,31,43));
        using var frame=Round(new Rectangle(0,0,Width-1,Height-1),U(26));
        using var stroke=new Pen(Light?Color.FromArgb(193,154,179):Color.FromArgb(109,79,102),U(1));
        g.DrawPath(stroke,frame);
        using var title=new Font("Segoe UI",U(14),FontStyle.Bold,GraphicsUnit.Pixel);
        using var detail=new Font("Segoe UI",U(12),GraphicsUnit.Pixel);
        var flags=TextFormatFlags.NoPadding|TextFormatFlags.SingleLine|TextFormatFlags.EndEllipsis|TextFormatFlags.VerticalCenter|TextFormatFlags.NoPrefix;
        TextRenderer.DrawText(g,Heading,title,new Rectangle(U(14),U(9),Width-U(28),U(21)),fg,flags);
        TextRenderer.DrawText(g,Address,detail,new Rectangle(U(14),U(30),Width-U(28),U(19)),sub,flags);
        var panel=new Rectangle(U(8),U(56),Width-2*U(8),Height-U(64));
        using var inner=Round(panel,U(16));
        g.SetClip(inner);
        if(Picture!=null){
            g.DrawImage(Picture,panel);
        }else{
            using var shade=new LinearGradientBrush(panel,Light?Color.LavenderBlush:Color.FromArgb(66,41,68),Light?Color.Lavender:Color.FromArgb(34,30,51),25);
            g.FillRectangle(shade,panel);
            TextRenderer.DrawText(g,Status,detail,panel,fg,flags|TextFormatFlags.HorizontalCenter);
        }
    }
}

internal sealed partial class Browser
{
    readonly TabCard tabCard=new();
    int previewSerial;
    Page? previewPage;
    void HideTabCard(){
        previewSerial++;
        previewPage=null;
        if(tabCard.IsDisposed)return;
        tabCard.Visible=false;tabCard.UpdatePicture(null);
    }
    static Bitmap SmallPreview(Stream stream){
        stream.Position=0;
        using var source=Image.FromStream(stream);
        var thumb=new Bitmap(560,316);
        using var g=Graphics.FromImage(thumb);
        g.InterpolationMode=InterpolationMode.HighQualityBilinear;
        float scale=Math.Max(560f/source.Width,316f/source.Height);
        g.DrawImage(source,0,0,source.Width*scale,source.Height*scale);
        return thumb;
    }
    // WebView2 can defer CapturePreviewAsync indefinitely after a view is hidden.
    // Request a frame while the previous view is still visible. Only retain a few thumbnails.
    readonly Dictionary<Page,Bitmap> thumbnails=new();
    readonly HashSet<Page> capturing=[];
    void ForgetPreview(Page p){
        if(thumbnails.Remove(p,out var bitmap))bitmap.Dispose();
    }
    void ResetPreviews(){
        HideTabCard();
        foreach(var b in thumbnails.Values)b.Dispose();
        thumbnails.Clear();
    }
    readonly Dictionary<Page,object> exiting=[];
    async Task HideView(Page page){
        var view=page.View!;
        var key=exiting[page]=new object();
        var capture=RememberPreview(page);
        if(!capture.IsCompleted){
            view.SendToBack();
            await Task.WhenAny(capture,Task.Delay(previewPage==page?1500:300));
        }
        if(exiting.GetValueOrDefault(page)!=key)return;
        exiting.Remove(page);
        if(!view.IsDisposed)view.Visible=false;
    }
    async Task RememberPreview(Page page){
        var core=page.Core;
        if(!m.On("tabPreview",true)||core==null||page.View?.Visible!=true||page.Error!=""||page.Url==""||
            page.DownloadOnly||!page.HasSiteDocument||!capturing.Add(page))return;
        var nav=page.NavigationId;
        bool Valid()=>IsLive&&!closing&&m.On("tabPreview",true)&&page.Core==core&&page.NavigationId==nav;
        try{
            using var buffer=new MemoryStream();
            await core.CapturePreviewAsync(CoreWebView2CapturePreviewImageFormat.Jpeg,buffer);
            if(buffer.Length==0||!Valid())return;
            var bitmap=await Task.Run(()=>SmallPreview(buffer));
            if(!Valid()){bitmap.Dispose();return;}
            ForgetPreview(page);
            while(thumbnails.Count>=10)ForgetPreview(thumbnails.Keys.MinBy(p=>p.Used)!);
            thumbnails.Add(page,bitmap);
            if(previewPage==page)tabCard.UpdatePicture((Bitmap)bitmap.Clone());
        }catch(Exception e) when(e is InvalidOperationException or ArgumentException or ExternalException or NotImplementedException or OutOfMemoryException){
            // A navigation or a disposed controller may interrupt capture.
        }finally{capturing.Remove(page);}
    }
    async Task ShowTabCard(string id,Rectangle tab,bool vertical){
        HideTabCard();
        if(!IsLive||closing||!m.On("tabPreview",true)||(!Program.Test&&Form.ActiveForm!=this)||!tab.IntersectsWith(ClientRectangle))return;
        var page=m.Tabs.Find(p=>p.Id==id&&p.Space==m.Space);
        if(page==null)return;
        previewPage=page;
        int ticket=previewSerial;
        var core=page.Core;
        int U(int n)=>(int)Math.Round(n*DeviceDpi/96.0);
        int width=U(296),height=U(222);
        var x=vertical?tab.Right+U(7):tab.Left;
        var y=vertical?tab.Top:tab.Bottom+U(7);
        x=Math.Clamp(x,0,Math.Max(0,ClientSize.Width-width));
        y=Math.Clamp(y,0,Math.Max(0,ClientSize.Height-height));
        tabCard.Light=m.On("light");
        tabCard.Heading=page.Title!=""?page.Title:page.Url!=""?page.Url:T("Новая вкладка","New tab");
        tabCard.Address=Addresses.Http(page.Url)?new Uri(page.Url).IdnHost:"AyanaBrowser";
        tabCard.Status=page.Error!=""?T("Ошибка загрузки","Page error"):
            page.Sleeping?T("Вкладка спит","Sleeping tab"):page.Asleep?T("Загрузится при выборе","Loads when selected"):
            page.Url==""?T("Быстрый доступ","Quick access"):T("Загрузка…","Loading…");
        tabCard.Place(new Rectangle(x,y,width,height));tabCard.BringToFront();tabCard.Visible=true;
        if(core==null||page.Error!=""||page.Url==""||page.DownloadOnly)return;
        if(thumbnails.TryGetValue(page,out var cached))tabCard.UpdatePicture((Bitmap)cached.Clone());
        if(page.View?.Visible==true)await RememberPreview(page);
        else if(tabCard.Picture==null&&page.View is {} hidden&&page.HasSiteDocument&&!page.Asleep&&viewport.Width>0){
            // A new background tab has no last visible frame. Let it paint under the
            // shell for one preview only, without selecting it or taking focus.
            var key=exiting[page]=new object();
            hidden.SendToBack();hidden.Bounds=viewport;hidden.Visible=true;
            await Task.Delay(150);
            if(exiting.GetValueOrDefault(page)==key){
                if(ticket==previewSerial&&!hidden.IsDisposed&&page.View==hidden)await HideView(page);
                else{exiting.Remove(page);if(!hidden.IsDisposed)hidden.Visible=false;}
            }
        }
        if(ticket==previewSerial&&IsLive&&tabCard.Picture==null){
            tabCard.Status=T("Предпросмотр недоступен","Preview unavailable");tabCard.Invalidate();
        }
    }
}
