using Microsoft.Web.WebView2.WinForms;

namespace Ayana;

internal sealed partial class Browser
{
    const string ShortsSignal="https://ayana.invalid/shorts-popout";
    Form? shortsWindow;
    Page? shortsPage;
    bool shortsChanging;
    const string ShortsHome="https://www.youtube.com/shorts/";
    Page? shortsSidePage;
    const string CommentsSignal="https://ayana.invalid/shorts-comments";
    bool sideDiscussion;
    int discussionWidth,discussionShift;
    void Discussion(Page page,bool open){
        if(page.Core is not {} core)return;
        if(page==shortsSidePage){
            sideDiscussion=open;Send(new{kind="comments",open});
        }else if(page==shortsPage&&shortsWindow is {} win){
            int video=win.ClientSize.Width-discussionWidth;
            var area=Screen.FromControl(win).WorkingArea;
            int extra=open?Math.Max(0,Math.Min(380*win.DeviceDpi/96,area.Width-video)):0;
            int original=win.Left+discussionShift;
            int x=Program.Test?original:Math.Clamp(original,area.Left,Math.Max(area.Left,area.Right-video-extra));
            discussionWidth=extra;discussionShift=original-x;
            win.SetBounds(x,win.Top,video+extra,win.Height);
        }else return;
        _=VideoEval(core,null,MiniScript+"thread("+(open?"true":"false")+")");
    }
    bool CloseDiscussion(Page? page){
        if(page==null||!(page==shortsSidePage&&sideDiscussion||page==shortsPage&&discussionWidth>0))return false;
        Discussion(page,false);return true;
    }
    CheckBox? shortsAutoBox;
    static bool IsShortsRoute(string? url)=>Uri.TryCreate(url,UriKind.Absolute,out var uri)
        &&uri.Scheme=="https"&&uri.IsDefaultPort&&uri.UserInfo==""
        &&uri.Host is "www.youtube.com" or "youtube.com" or "m.youtube.com"
        &&(uri.AbsolutePath=="/shorts"||uri.AbsolutePath.StartsWith("/shorts/",StringComparison.Ordinal));
    static bool IsShorts(string? url)=>IsShortsRoute(url)&&new Uri(url!).AbsolutePath.Length>8;

    // Keep the feed out of the tab strip until the user promotes it. A closed
    // sidebar never owns a playing video or an idle WebView.
    void SetShortsSide(bool open){
        if(!open){
            var old=shortsSidePage;
            if(old==null)return;
            shortsSidePage=null;sideDiscussion=false;
            if(sidePage==old)sidePage=null;
            old.Drop();
            State();
        }else if(shortsSidePage==null&&!closing){
            sidePage=shortsSidePage=new Page{Url=ShortsHome,Space=m.Space};
            _=LoadPage(shortsSidePage,false);
        }
    }
    void LayoutShortsSide(){
        if(shortsSidePage?.View is not {} view)return;
        bool show=sidePage==shortsSidePage&&sideBox.Width>0&&sideBox.Height>0&&shortsSidePage.Error=="";
        if(show&&view.Bounds!=sideBox)view.Bounds=sideBox;
        if(show&&!view.Visible)view.BringToFront();
        if(view.Visible!=show)view.Visible=show;
    }
    void PromoteShorts(){
        if(shortsSidePage is not {} page)return;
        shortsSidePage=null;sideDiscussion=false;sidePage=null;
        if(page.Core is {} core)_=VideoEval(core,null,MiniScript+"shorts(false)");
        page.Space=m.Space;m.Tabs.Add(page);
        Send(new{kind="closeSide"});
        SelectPage(page);
    }
    void SyncShorts(Page page){
        if(page.Core is not {} core||!IsShortsRoute(core.Source))return;
        var compact=page==shortsSidePage?MiniScript+"shorts(true,true);":"";
        _=VideoEval(core,null,compact+MiniScript+"autoShorts("+(m.On("autoShorts")?"true":"false")+")");
    }
    void SetAutoShorts(bool enabled){
        m.Prefs["autoShorts"]=enabled?"1":"0";
        foreach(var window in Siblings().Prepend(this)){
            if(!ReferenceEquals(window.m.Prefs,m.Prefs))continue;
            if(window.shortsAutoBox is {} box)box.Checked=enabled;
            foreach(var page in window.m.Tabs)window.SyncShorts(page);
            if(window.shortsSidePage is {} side)window.SyncShorts(side);
            window.State(true);
        }
        Dirty();
    }

    async Task StepShort(int direction,Page? source=null){
        var page=source??shortsPage;
        if(shortsChanging||page?.Core is not {} core||!IsShorts(core.Source))return;
        shortsChanging=true;
        try{
            await VideoEval(core,null,MiniScript+(direction<0?"step(-1)":"step(1)"));
            await Task.Delay(220);
        }finally{shortsChanging=false;}
    }

    // The only control in the borderless player. Keep native keyboard and
    // accessibility support while matching the switch in the sidebar.
    sealed class ShortsSwitch : CheckBox
    {
        public ShortsSwitch(){
            AutoSize=false;
            SetStyle(ControlStyles.UserPaint|ControlStyles.OptimizedDoubleBuffer,true);
        }
        protected override void OnPaint(PaintEventArgs e){
            var g=e.Graphics;
            g.SmoothingMode=System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            int h=Math.Max(4,(int)Math.Round(Height*.48)),w=(int)Math.Round(h*1.7);
            int y=(Height-h)/2,x=(Width-w)/2,pad=Math.Max(1,h*3/20);
            using var track=new SolidBrush(Checked?Color.FromArgb(255,146,185):Color.FromArgb(81,76,93));
            using var thumb=new SolidBrush(Checked?Color.FromArgb(40,24,42):Color.White);
            using var path=new System.Drawing.Drawing2D.GraphicsPath();
            path.AddArc(x,y,h,h,90,180);path.AddArc(x+w-h,y,h,h,270,180);path.CloseFigure();
            g.FillPath(track,path);
            g.FillEllipse(thumb,x+pad+(Checked?w-h:0),y+pad,h-2*pad,h-2*pad);
            if(Focused&&ShowFocusCues)ControlPaint.DrawFocusRectangle(g,new Rectangle(x-2,y-2,w+4,h+4),ForeColor,BackColor);
        }
    }

    // Keep the original YouTube document, session and playback position. Chromium's
    // video-only PiP surface cannot host the navigation controls of a Shorts feed.
    async Task PopShorts(Page page){
        if(!IsLive||closing||miniBusy||!m.Tabs.Contains(page)||page.View is not WebView2 view||
           page.Core is not {} core||!IsShorts(core.Source)||page.Busy)return;
        if(shortsPage==page){ReturnShorts();return;}
        if(shortsWindow!=null)ReturnShorts();
        if(miniPage!=null)await ToggleMini(miniPage,true);
        if(miniPage!=null||page.Core!=core||!IsLive||closing)return;
        miniBusy=true;
        try{
            var response=await VideoEval(core,null,MiniScript+"shorts(true)");
            if(!IsLive||closing||page.Core!=core||!m.Tabs.Contains(page)||!IsShorts(core.Source))return;
            if(response!="true"){Toast(T("Запустите доступный ролик Shorts.","Start a supported Short first."));return;}
            var screen=Screen.FromControl(this).WorkingArea;
            int ScalePx(int value)=>(int)Math.Round(value*DeviceDpi/96.0);
            int barHeight=ScalePx(42),gap=ScalePx(20);
            int MaxWidth(Rectangle area)=>Math.Max(1,Math.Min(area.Width-2*gap,(area.Height-2*gap-barHeight)*9/16));
            Size Fit(int width)=>new(width,(int)Math.Round(width*16.0/9)+barHeight);
            var win=new Form{Icon=this.Icon,
                Text="YouTube Shorts · Ayana",TopMost=true,ShowInTaskbar=false,
                BackColor=Color.FromArgb(29,27,35),ForeColor=Color.White,
                AutoScaleMode=AutoScaleMode.None,FormBorderStyle=FormBorderStyle.None,
                StartPosition=FormStartPosition.Manual,
                ClientSize=Fit(Math.Min(ScalePx(324),MaxWidth(screen))),KeyPreview=true
            };
            shortsWindow=win;shortsPage=page;
            win.Location=Program.Test?new(-25000,-25000):new(screen.Right-win.Width-gap,screen.Bottom-win.Height-gap);
            var bar=new Panel{Dock=DockStyle.Bottom,Height=barHeight,Padding=new Padding(0,0,ScalePx(12),0)};
            var caption=T("Автолистание","Auto-scroll");
            var autoBox=shortsAutoBox=new ShortsSwitch{
                Name="autoShorts",AccessibleName=caption,Checked=m.On("autoShorts"),
                Dock=DockStyle.Right,Width=ScalePx(42),Cursor=Cursors.Hand
            };
            autoBox.Click+=(_,_)=>SetAutoShorts(autoBox.Checked);
            bar.Controls.Add(autoBox);
            bar.Paint+=(_,e)=>TextRenderer.DrawText(e.Graphics,caption,bar.Font,
                new Rectangle(ScalePx(14),0,Math.Max(1,autoBox.Left-ScalePx(16)),bar.Height),bar.ForeColor,
                TextFormatFlags.Left|TextFormatFlags.VerticalCenter|TextFormatFlags.SingleLine|TextFormatFlags.EndEllipsis);
            bar.Resize+=(_,_)=>bar.Invalidate();
            // The label doubles as a drag handle. Resize from the bottom right
            // while keeping the video at 9:16 independently of the switch row.
            Point start=default;Rectangle bounds=default;bool resizing=false;
            bool AtCorner(Point p)=>p.X>=bar.Width-bar.Padding.Right;
            bar.MouseDown+=(_,e)=>{
                if(e.Button!=MouseButtons.Left)return;
                start=Cursor.Position;bounds=win.Bounds;resizing=AtCorner(e.Location);bar.Capture=true;
            };
            bar.MouseMove+=(_,e)=>{
                if(!bar.Capture||e.Button!=MouseButtons.Left){
                    bar.Cursor=AtCorner(e.Location)?Cursors.SizeNWSE:Cursors.SizeAll;return;
                }
                var delta=Cursor.Position-(Size)start;
                if(!resizing){win.Location=bounds.Location+(Size)delta;return;}
                var area=Screen.FromControl(win).WorkingArea;
                int change=Math.Abs(delta.X)>Math.Abs(delta.Y)?delta.X:(int)Math.Round(delta.Y*9.0/16);
                int max=Math.Min(MaxWidth(area),Math.Min(area.Right-bounds.Left-discussionWidth,(area.Bottom-bounds.Top-barHeight)*9/16));
                if(max>=ScalePx(180)){
                    var fitted=Fit(Math.Clamp(bounds.Width-discussionWidth+change,ScalePx(180),max));
                    win.ClientSize=new Size(fitted.Width+discussionWidth,fitted.Height);
                }
            };
            bar.MouseUp+=(_,_)=>bar.Capture=false;
            win.KeyDown+=(_,e)=>{
                if(e.KeyCode!=Keys.Escape&&e.KeyData!=(Keys.Alt|Keys.P))return;
                e.Handled=e.SuppressKeyPress=true;
                BeginInvoke(()=>{if(shortsWindow==win&&(e.KeyCode!=Keys.Escape||!CloseDiscussion(page)))ReturnShorts();});
            };
            win.FormClosing+=(_,_)=>{if(shortsWindow==win)ReturnShorts(false);};
            win.MouseWheel+=(_,e)=>{if(e.Delta!=0)_=StepShort(-e.Delta);};
            win.Controls.Add(bar);
            // Create the target HWND before reparenting to preserve the controller.
            _=win.Handle;
            exiting.Remove(page);SetMemory(page,false);
            view.Region=null;view.Tag=null;
            view.Parent=win;
            view.Dock=DockStyle.Fill;
            view.BringToFront();view.Visible=true;
            CloseVolume();miniPage=page;miniFrame=null;miniWatch.Enabled=false;
            win.Show();
            LayoutViews();State();
        }catch(Exception e) when(e is InvalidOperationException or ArgumentException or System.Runtime.InteropServices.COMException){
            ReturnShorts();
            if(IsLive&&!closing)Toast(T("Не удалось открыть Shorts в мини-плеере.","Could not pop out Shorts."),2);
        }finally{miniBusy=false;}
    }

    void ReturnShorts(bool closeWindow=true){
        if(shortsWindow is not {} window||shortsPage is not {} page)return;
        shortsWindow=null;shortsPage=null;shortsAutoBox=null;discussionWidth=discussionShift=0;
        if(miniPage==page){miniPage=null;miniFrame=null;miniWatch.Enabled=false;}
        if(page.View is {IsDisposed:false} view){
            if(page.Core is {} core)_=VideoEval(core,null,MiniScript+"shorts(false)");
            view.Visible=false;
            view.Dock=DockStyle.None;
            view.Parent=this;
        }
        if(closeWindow&&!window.IsDisposed)window.Dispose();
        if(IsLive&&!closing){LayoutViews();State();}
    }
}
