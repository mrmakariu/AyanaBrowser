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
            shortsSidePage=null;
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
        shortsSidePage=null;sidePage=null;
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
            int height=Math.Min(ScalePx(638),(int)(screen.Height*.8));
            var win=new Form{
                Text="YouTube Shorts · Ayana",TopMost=true,ShowInTaskbar=false,
                BackColor=Color.FromArgb(25,22,32),ForeColor=Color.White,
                AutoScaleMode=AutoScaleMode.None,FormBorderStyle=FormBorderStyle.SizableToolWindow,
                StartPosition=FormStartPosition.Manual,MinimumSize=new Size(ScalePx(290),ScalePx(360)),
                ClientSize=new Size(Math.Max(ScalePx(304),(height-ScalePx(80))*9/16),height),
                KeyPreview=true
            };
            shortsWindow=win;shortsPage=page;
            win.Location=Program.Test?new(-25000,-25000):new(screen.Right-win.Width-ScalePx(20),screen.Bottom-win.Height-ScalePx(20));
            var bar=new TableLayoutPanel{Dock=DockStyle.Bottom,Height=ScalePx(80),ColumnCount=3,RowCount=2,Padding=new Padding(ScalePx(4))};
            bar.RowStyles.Add(new RowStyle(SizeType.Percent,100));
            bar.RowStyles.Add(new RowStyle(SizeType.Absolute,ScalePx(31)));
            void ActionButton(string name,string label,int width,Action run,bool primary=false){
                bar.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,width));
                var button=new Button{
                    Dock=DockStyle.Fill,Name=name,Text=label,AccessibleName=label,FlatStyle=FlatStyle.Flat,
                    BackColor=primary?Color.FromArgb(255,152,190):Color.FromArgb(45,40,55),
                    ForeColor=primary?Color.FromArgb(39,20,34):Color.White,Cursor=Cursors.Hand,
                    Margin=new Padding(ScalePx(3)),UseMnemonic=false
                };
                button.FlatAppearance.BorderSize=0;
                button.Click+=(_,_)=>run();
                bar.Controls.Add(button);
            }
            ActionButton("previous","↑ "+T("Назад","Previous"),29,()=>_=StepShort(-1));
            ActionButton("next","↓ "+T("Далее","Next"),29,()=>_=StepShort(1));
            ActionButton("return",T("Во вкладку","Back to tab"),42,()=>{
                ReturnShorts();
                if(!IsLive||!m.Tabs.Contains(page))return;
                if(WindowState==FormWindowState.Minimized)WindowState=FormWindowState.Normal;
                Activate();SelectPage(page);
            },true);
            var autoBox=shortsAutoBox=new CheckBox{
                Name="autoShorts",Text=T("Автолистание Shorts","Auto-scroll Shorts"),
                Dock=DockStyle.Fill,Margin=new Padding(ScalePx(7),0,0,0),
                ForeColor=Color.FromArgb(255,195,216),Checked=m.On("autoShorts"),Cursor=Cursors.Hand
            };
            autoBox.Click+=(_,_)=>SetAutoShorts(autoBox.Checked);
            bar.Controls.Add(autoBox,0,1);bar.SetColumnSpan(autoBox,3);
            win.KeyDown+=(_,e)=>{
                if(e.KeyCode!=Keys.Escape&&e.KeyData!=(Keys.Alt|Keys.P))return;
                e.Handled=e.SuppressKeyPress=true;
                BeginInvoke(()=>{if(shortsWindow==win)ReturnShorts();});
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
            miniPage=page;miniFrame=null;miniWatch.Enabled=false;
            win.Show();
            LayoutViews();State();
        }catch(Exception e) when(e is InvalidOperationException or ArgumentException or System.Runtime.InteropServices.COMException){
            ReturnShorts();
            if(IsLive&&!closing)Toast(T("Не удалось открыть Shorts в мини-плеере.","Could not pop out Shorts."),2);
        }finally{miniBusy=false;}
    }

    void ReturnShorts(bool closeWindow=true){
        if(shortsWindow is not {} window||shortsPage is not {} page)return;
        shortsWindow=null;shortsPage=null;shortsAutoBox=null;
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
