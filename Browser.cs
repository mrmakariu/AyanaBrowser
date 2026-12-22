using System.Runtime.InteropServices;
using System.Text.Json;
using System.Diagnostics;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;
using Timer=System.Windows.Forms.Timer;
namespace Ayana;

internal sealed partial class Browser:Form
{
    const string Home="https://ayana.invalid/index.html";
    readonly string id,dir;
    string name;
    readonly bool guest;
    string StateFile=>Path.Combine(dir,"state.bin");
    readonly WebView2 ui=new(){Dock=DockStyle.Fill};
    // Detached windows share the runtime of their own profile only.
    const string ShellProfile="AyanaShell";
    Task<CoreWebView2Environment>? engine;
    readonly Model m;
    readonly Timer write=new(){Interval=900},idle=new(){Interval=30000},gestures=new(){Interval=55};
    Point? gestureStart;
    Page Active=>m.Tabs.First(t=>t.Id==m.Active);
    Page? Other=>m.Tabs.FirstOrDefault(t=>t.Id==split);
    string split="";
    Rectangle viewport;
    bool ready,full,lockedClose,closing;
    Rectangle before;
    FormWindowState oldState;
    bool En=>m.Get("lang")=="en";
    string T(string ru,string en)=>En?en:ru;
    bool IsLive=>ready&&!IsDisposed&&!Disposing;
    internal string ProfileFolder=>dir;
    readonly string windowId;
    readonly bool child;
    readonly Browser family;
    Action? onReady;
    internal Browser(string key,string path,string label,bool priv,Browser? source=null,Page? moved=null){
        family=source?.family??this;child=source!=null;
        windowId=child?key+"#"+Guid.NewGuid().ToString("N"):key;
        id=key;dir=path;name=label;guest=priv;
        m=source!=null?source.m.WindowCopy([moved!]):File.Exists(StateFile)?Model.Read(StateFile):new(){HasExtensions=false};
        // Only a live, enabled extension can authorize an internal tab.
        if(!child)m.Tabs.RemoveAll(t=>t.Url.StartsWith("chrome-extension:",StringComparison.OrdinalIgnoreCase));
        if(!child&&!m.On("restore",true)&&Program.UpdatedId==null)m.Tabs.Clear();
        if(!m.Tabs.Any(t=>t.Space==m.Space))m.Tabs.Add(new(){Space=m.Space});
        if(!m.Tabs.Any(t=>t.Id==m.Active&&t.Space==m.Space))m.Active=m.Tabs.First(t=>t.Space==m.Space).Id;
        ApplyAccent();
        Text="AyanaBrowser";
        BackColor=ui.DefaultBackgroundColor=Color.FromArgb(22,20,28);
        AutoScaleMode=AutoScaleMode.None;
        var area=Screen.PrimaryScreen!.WorkingArea;
        int dpi=DeviceDpi;
        MinimumSize=new Size(780*dpi/96,500*dpi/96);
        Size=new Size(Math.Min(area.Width,1400*dpi/96),Math.Min(area.Height,900*dpi/96));
        StartPosition=FormStartPosition.CenterScreen;
        if(!child&&!Program.Test && m.On("max",true)) WindowState=FormWindowState.Maximized;
        if(Program.Test) {StartPosition=FormStartPosition.Manual; Location=new(-25000,-25000);}
        Controls.Add(ui);Controls.Add(tabCard);SetupDivider();ui.KeyDown+=KeysDown;
        Shown+=async(_,_)=>{try{await Init();}catch(Exception e){Program.Error(e);Close();}};
        write.Tick+=(_,_)=>{write.Stop();Save();};
        idle.Tick+=(_,_)=>Hibernate();
        miniWatch.Tick+=async(_,_)=>await CheckMini();
        Activated+=(_,_)=>{if(IsLive)State(true);if(!guest&&!Program.Test)File.WriteAllText(Path.Combine(Program.Root,"last"),id);};
        FormClosing+=OnExit;
        FormClosed+=(_,_)=>{ReleaseAppearance();miniWatch.Dispose();idle.Dispose();write.Dispose();gestures.Dispose();foreach(var tab in m.Tabs)tab.Drop();};
        gestures.Tick+=Gesture;
        Deactivate+=(_,_)=>{if(IsLive&&Enabled&&overlay.Width>0&&!Program.Test)Send(new{kind="outside"});HideTabCard();gestures.Stop();gestureStart=null;};
        Activated+=(_,_)=>gestures.Enabled=m.On("gestures");
        Resize+=(_,_)=>{
            HideTabCard();
            Padding=WindowState==FormWindowState.Normal&&!full&&!Program.Test?new Padding(4):Padding.Empty;
            if(IsLive)Send(new{kind="size",max=WindowState==FormWindowState.Maximized});
        };
        if(WindowState==FormWindowState.Normal&&!Program.Test)Padding=new Padding(4);
    }
    void Gesture(object? source,EventArgs args){
        if(!IsLive||Form.ActiveForm!=this||Active.Core==null){gestureStart=null;return;}
        var point=PointToClient(Cursor.Position);
        if(!viewport.Contains(point)){gestureStart=null;return;}
        if(MouseButtons==MouseButtons.Middle){gestureStart??=point;return;}
        if(gestureStart is not Point origin)return;
        gestureStart=null;
        var dx=point.X-origin.X;var dy=point.Y-origin.Y;
        if(Math.Max(Math.Abs(dx),Math.Abs(dy))<75*DeviceDpi/96)return;
        var key=Math.Abs(dx)>Math.Abs(dy)?(dx<0?"left":"right"):(dy<0?"up":"down");
        var cmd=m.Get("gesture."+key,key switch{"left"=>"back","right"=>"forward","up"=>"new",_=>"reload"});
        if(cmd is "back" or "forward" or "new" or "reload" or "undo" or "next" or "prev")_=Command(cmd,"");
    }
    protected override void WndProc(ref Message msg){
        // WM_PARENTNOTIFY for mouse presses in a child HWND.
        if(msg.Msg==0x210&&IsLive&&overlay.Width>0&&((int)msg.WParam&0xffff) is 0x201 or 0x204 or 0x207){
            long xy=msg.LParam.ToInt64();
            OutsidePage(new Point((short)xy,(short)(xy>>16)));
        }
        // Alt release after a keyboard layout change must not activate a system menu.
        if(msg.Msg==0x51&&IsLive&&ContainsFocus){
            // Preserve the actual focused controller, including the second pane.
            var focused=Controls.OfType<WebView2>().FirstOrDefault(w=>w.ContainsFocus);
            base.WndProc(ref msg);
            if(focused!=null)BeginInvoke(()=>{
                if(IsLive&&Form.ActiveForm==this&&!focused.IsDisposed&&focused.Visible&&
                    !Controls.OfType<WebView2>().Any(w=>w.ContainsFocus))focused.Focus();
            });
            return;
        }
        if(MenuActivation(msg)){msg.Result=IntPtr.Zero;return;}
        if(msg.Msg==0x83 && msg.WParam!=IntPtr.Zero && FormBorderStyle!=FormBorderStyle.None){
            if(IsZoomed(Handle)){
                var rc=Screen.FromHandle(Handle).WorkingArea;
                Marshal.WriteInt32(msg.LParam,0,rc.Left);Marshal.WriteInt32(msg.LParam,4,rc.Top);
                Marshal.WriteInt32(msg.LParam,8,rc.Right);Marshal.WriteInt32(msg.LParam,12,rc.Bottom);
            }
            msg.Result=IntPtr.Zero;return;
        }
        base.WndProc(ref msg);
        if(msg.Msg==0x84&&WindowState==FormWindowState.Normal&&!full){
            var pt=PointToClient(Cursor.Position);const int n=6;
            bool l=pt.X<n,r=pt.X>=Width-n,t=pt.Y<n,b=pt.Y>=Height-n;
            int edge=t?(l?13:r?14:12):b?(l?16:r?17:15):l?10:r?11:0;
            if(edge!=0)msg.Result=edge;
        }
    }
    [DllImport("user32.dll")]static extern bool IsZoomed(IntPtr hwnd);
    async Task Init(){
        // A named private profile separates browser chrome from the existing
        // default profile of web pages, while reusing browser/GPU/network processes.
        var env=await Engine();
        var shell=env.CreateCoreWebView2ControllerOptions();
        shell.ProfileName=ShellProfile;
        shell.IsInPrivateModeEnabled=true;
        await ui.EnsureCoreWebView2Async(env,shell);
        var c=ui.CoreWebView2;
        if(!c.Profile.IsInPrivateModeEnabled||!string.Equals(c.Profile.ProfileName,ShellProfile,StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("WebView2 shell profile isolation failed.");
        c.Settings.IsGeneralAutofillEnabled=false;c.Settings.IsPasswordAutosaveEnabled=false;
        c.Settings.AreDefaultContextMenusEnabled=false;c.Settings.AreDevToolsEnabled=false;
        c.Settings.AreBrowserAcceleratorKeysEnabled=false;c.Settings.IsZoomControlEnabled=false;
        c.Settings.IsNonClientRegionSupportEnabled=true;c.Settings.AreHostObjectsAllowed=false;
        c.Settings.IsPinchZoomEnabled=false;
        if(Program.Test)CoverRoutes(c);
        c.AddWebResourceRequestedFilter("https://ayana.invalid/*",CoreWebView2WebResourceContext.All,CoreWebView2WebResourceRequestSourceKinds.All);
        c.WebResourceRequested+=(_,e)=>{
            var uri=new Uri(e.Request.Uri);
            if(uri.Host!="ayana.invalid")return;
            string asset=uri.AbsolutePath.TrimStart('/');
            if(asset.StartsWith("image/",StringComparison.Ordinal)){ServeImage(c,e,asset);return;}
            string mime=Path.GetExtension(asset) switch{
                ".html"=>"text/html; charset=utf-8",".css"=>"text/css; charset=utf-8",
                ".js"=>"text/javascript; charset=utf-8",".woff2"=>"font/woff2",
                ".gif"=>"image/gif",".webp"=>"image/webp",".png"=>"image/png",".svg"=>"image/svg+xml",_=>"application/octet-stream"};
            var stream=typeof(Browser).Assembly.GetManifestResourceStream("Assets."+asset);
            if(stream==null){e.Response=c.Environment.CreateWebResourceResponse(null,404,"Not Found","Content-Length: 0");return;}
            e.Response=c.Environment.CreateWebResourceResponse(stream,200,"OK","Content-Type: "+mime+"\r\nX-Content-Type-Options: nosniff\r\nCache-Control: no-store");
        };
        c.NavigationStarting+=(_,e)=>e.Cancel=e.Uri!=Home;
        c.NewWindowRequested+=(_,e)=>e.Handled=true;
        c.PermissionRequested+=(_,e)=>e.State=CoreWebView2PermissionState.Deny;
        c.DownloadStarting+=(_,e)=>e.Cancel=true;
        c.WebMessageReceived+=(_,e)=>{
            if(e.Source!=Home||c.Source!=Home)return;
            var raw=e.WebMessageAsJson;
            BeginInvoke(async()=>{
                try {using var doc=JsonDocument.Parse(raw);await Action(doc.RootElement);}
                catch(Exception ex){if(Program.Test)Program.Report(ex.ToString());Toast(ex.Message,2);}
            });
        };
        c.ProcessFailed+=(_,e)=>{if(e.ProcessFailedKind==CoreWebView2ProcessFailedKind.RenderProcessExited)c.Reload();};
        c.NavigationCompleted+=(_,e)=>{if(!e.IsSuccess)Program.Error(new Exception("Shell: "+e.WebErrorStatus));};
        c.Navigate(Home);
    }
    void Send(object data){
        if(IsLive&&ui.CoreWebView2?.Source==Home)
            ui.CoreWebView2.PostWebMessageAsJson(JsonSerializer.Serialize(data,Program.Json));
    }
    void Toast(string text,int mood=0)=>Send(new{kind="toast",text,mood});
    void Panel(string panel)=>Send(new{kind="panel",panel});
    void Dirty(){if(!guest && !write.Enabled)write.Start();}
    IEnumerable<Browser> Siblings()=>Program.Windows.Values.Where(x=>x!=this&&x.dir==dir&&!x.closing&&!x.IsDisposed);
    void Save(){
        if(guest)return;
        try{
            var rest=Siblings().ToList();
            var pages=rest.SelectMany(x=>x.m.Tabs).ToList();
            if(!closing||pages.Count==0)pages.InsertRange(0,m.Tabs);
            if(pages.Count==0)return;
            var copy=m.WindowCopy(pages.DistinctBy(p=>p.Id).ToList());
            if(pages.Any(p=>p.Id==m.Active)){copy.Active=m.Active;copy.Space=m.Space;}
            copy.Save(StateFile);
        }catch(Exception e){Program.Error(e);}
    }
    void Detach(Page tab){
        if(!m.Tabs.Contains(tab)||transferTabs.ContainsValue(tab.Id)||tab==miniPage||!Addresses.Http(tab.Url)&&tab.Url!=""){
            Toast(T("Эту вкладку пока нельзя перенести","This tab cannot move right now"));return;
        }
        var copy=new Page{Url=tab.Url,Id=Guid.NewGuid().ToString("N"),Title=tab.Title,Pin=tab.Pin,Muted=tab.Muted,Zoom=tab.Zoom,Group=tab.Group,Space=tab.Space};
        var win=new Browser(id,dir,name,guest,this,copy);
        Program.Track(win.windowId,win,dir,guest);
        var where=Screen.FromPoint(Cursor.Position).WorkingArea;
        if(!Program.Test){
            win.StartPosition=FormStartPosition.Manual;
            win.Size=new Size(Math.Min(where.Width,Width),Math.Min(where.Height,Height));
            win.Location=new Point(Math.Clamp(Cursor.Position.X-120,where.Left,Math.Max(where.Left,where.Right-win.Width)),
                Math.Clamp(Cursor.Position.Y-20,where.Top,Math.Max(where.Top,where.Bottom-win.Height)));
        }
        win.onReady=()=>{
            if(!IsLive||!m.Tabs.Contains(tab)||tab.Url!=copy.Url)return;
            if(tab.Busy&&tab.DownloadOnly)return;
            Remove(tab,detaching:true);
        };
        win.Show();
    }
    bool stateQueued,statePending;
    void State(bool data=false){
        if(!IsLive||m.Tabs.Count==0)return;
        foreach(var p in thumbnails.Keys.Where(p=>p.View==null).ToArray())ForgetPreview(p);
        CheckEditorPage();
        if(previewPage!=null&&(!m.Tabs.Contains(previewPage)||previewPage.Asleep||!m.On("tabPreview",true)))HideTabCard();
        // Chromium sends title, history, source and loading notifications in bursts.
        // Keep explicit model changes synchronous, merge transient events in one UI turn.
        if(data){
            statePending=false;
            PublishState(true);
            return;
        }
        statePending=true;
        if(stateQueued)return;
        stateQueued=true;
        BeginInvoke(()=>{
            stateQueued=false;
            if(!statePending||!IsLive||closing||m.Tabs.Count==0)return;
            statePending=false;
            PublishState(false);
        });
    }
    // Immutable Link records allow a cheap identity comparison. Only retain references,
    // never a second JSON copy of the user's history and bookmarks.
    Link[]? sentHistory,sentMarks;
    static Link[]? ChangedLinks(List<Link> current,ref Link[]? previous,int count){
        count=Math.Min(current.Count,count);
        if(previous?.Length==count){
            int i=0;
            while(i<count&&ReferenceEquals(current[i],previous[i]))i++;
            if(i==count)return null;
        }
        var next=new Link[count];
        current.CopyTo(0,next,0,count);
        return previous=next;
    }
    void PublishState(bool data){
        var a=Active;
        var caption=(a.Title.Length>0?a.Title+" — ":"")+"AyanaBrowser"+(guest?T(" · Инкогнито"," · Incognito"):" · "+name);
        if(Text!=caption)Text=caption;
        Send(new{kind="state",name,guest,mini=miniPage?.Id,shorts=shortsPage?.Id,shortsActive=IsShortsRoute(a.Url),shortSideFailed=shortsSidePage is {Error.Length:>0},loginAvailable=HasLogin(a),hasVault=!guest&&File.Exists(VaultPath),chosen,updateStatus,newer,checking,updatePercent,version=Versions.Current.ToString(),sponsorStatus,installing=sponsorRequest!=null,store=StorePackage.PageId(a.Url),storeTarget,storeStatus,storeAdding,a.GoogleBlocked,a.TranslationInfo,translating=a.Translation!=null,translated=a.TranslationShown,hasTranslation=a.TranslationKey!="",hideTranslation=a.TranslationHidden,offerDefault=!Program.Test&&!guest&&!chosen&&!snooze&&!m.On("noDefault"),profile=id,m.Active,m.Space,m.Spaces,split,splitRatio,full,max=WindowState==FormWindowState.Maximized,
            back=a.Core?.CanGoBack??false,forward=a.Core?.CanGoForward??false,m.Blocked,m.Visits,
            siteHost=ShieldHost(a.Url),adCount=a.Blocked,shieldOn=ProtectedSite(a.Url),
            marked=m.Marks.Any(x=>x.Url==a.Url),
            tabs=m.Tabs.Select(t=>new{t.Id,t.Title,t.Url,t.Space,t.Pin,t.Group,t.Muted,t.Zoom,t.Asleep,t.Playing,t.Busy,icon=t.IconPath,t.Error}),
            info=data?new{m.Prefs,m.Todos,m.Note,m.Documents,m.Quick,speed=m.Quick.Any(x=>m.QuickArt.ContainsKey(x.Url)),quickArt=TilePaths(),wallPath,walls=gallery.Select(w=>new{w.Key,w.Url}),marks=ChangedLinks(m.Marks,ref sentMarks,m.Marks.Count),m.Searches,closed=m.Closed.Select(x=>new{x.Title,x.Url,icon=x.Path}),history=HistoryRows()}:null});
    }
    void Full(){
        if(!full){
            before=WindowState==FormWindowState.Normal?Bounds:RestoreBounds;oldState=WindowState;
            var area=Screen.FromControl(this).Bounds;full=true;WindowState=FormWindowState.Normal;FormBorderStyle=FormBorderStyle.None;Bounds=area;
        }else{full=false;FormBorderStyle=FormBorderStyle.Sizable;Bounds=before;WindowState=oldState;}
        State();
    }
    async void OnExit(object? sender,FormClosingEventArgs e){
        if(lockedClose)return;
        if(closing){e.Cancel=true;return;}
        if(!Program.Test&&jobs.Values.Any(j=>j.State==CoreWebView2DownloadState.InProgress)&&!Confirm(T("Прервать скачивание и выйти?","Cancel downloads and exit?"),T("Загрузки ещё идут","Downloads in progress"),T("Выйти","Exit"))){e.Cancel=true;return;}
        closing=true;
        ReturnShorts();ResetPreviews();CloseExtensionView();SetShortsSide(false);StopMusic();StopTelegram();CloseNotices();
        foreach(var turn in chatRequests.Values.ToArray())turn.Cancel();
        updateStop?.Cancel();suggestStop?.Cancel();
        CancelHandoff();
        sponsorRequest?.Cancel();
        foreach(var page in m.Tabs)page.Translation?.Cancel();
        miniWatch.Stop();idle.Stop();write.Stop();
        m.Prefs["max"]=(full?oldState:WindowState)==FormWindowState.Maximized?"1":"0";
        if(m.On("clear")&&!guest&&!Siblings().Any()){
            e.Cancel=true;
            try{await Clear(true);}catch(Exception ex){Program.Error(ex);}
            lockedClose=true;ready=false;Save();BeginInvoke(Close);return;
        }
        ready=false;Save();
    }
    Rectangle overlay;
    void ClipSite(Control view){
        var cut=Rectangle.Intersect(view.Bounds,overlay);
        if(cut.Width<=0||cut.Height<=0){
            if(view.Region!=null){view.Region=null;view.Tag=null;}
            return;
        }
        var bounds=overlay;
        bounds.Offset(-view.Left,-view.Top);
        if(view.Tag is ValueTuple<Rectangle,Size> tag&&tag==(bounds,view.Size))return;
        var region=new Region(view.ClientRectangle);
        int d=Math.Clamp(36*DeviceDpi/96,1,Math.Min(bounds.Width,bounds.Height));
        using var shape=new System.Drawing.Drawing2D.GraphicsPath();
        shape.AddArc(bounds.Left,bounds.Top,d,d,180,90);
        shape.AddArc(bounds.Right-d,bounds.Top,d,d,270,90);
        shape.AddArc(bounds.Right-d,bounds.Bottom-d,d,d,0,90);
        shape.AddArc(bounds.Left,bounds.Bottom-d,d,d,90,90);
        shape.CloseFigure();region.Exclude(shape);
        view.Region=region;view.Tag=(bounds,view.Size);
    }
    Rectangle sideBox;
    Page? sidePage;
    void LayoutViews(){
        if(!IsLive)return;
        var a=Active;var b=Other;
        PlaceDivider(b!=null);if(divider.Visible)ClipSite(divider);LayoutMusic();LayoutTelegram();LayoutShortsSide();
        foreach(var t in m.Tabs){
            if(t==shortsPage||t.View is not {} v)continue;
            bool side=t==sidePage&&t!=a&&t!=b&&sideBox.Width>0&&sideBox.Height>0;
            bool show=!t.DownloadOnly&&(side||(t==a||t==b)&&viewport.Width>0&&viewport.Height>0)&&t.Error=="";
            if(show){
                var rect=side?sideBox:viewport;
                if(!side&&b!=null){
                    if(t==b){rect.X+=LeftWidth+DividerWidth;rect.Width=Math.Max(1,viewport.Right-rect.Left);}
                    else rect.Width=LeftWidth;
                }
                if(v.Bounds!=rect)v.Bounds=rect;
                if(!side)ClipSite(v);
                else if(v.Region!=null){v.Region=null;v.Tag=null;}
                if(t.Sleeping&&t.Core is {} suspended){suspended.Resume();t.Sleeping=false;}
                if(exiting.Remove(t)||!v.Visible){v.BringToFront();v.Visible=true;}
                if(t.MediaHeld)ReleaseMedia(t);
            }else if(v.Visible&&!exiting.ContainsKey(t))_=HideView(t);
            SetMemory(t,t!=a&&t!=b&&CanSleep(t));
        }
    }
    Task<CoreWebView2Environment> Engine()=>engine??=family==this
        ?CoreWebView2Environment.CreateAsync(null,Path.Combine(dir,"Web"),
            new CoreWebView2EnvironmentOptions{AreBrowserExtensionsEnabled=!guest,Language=En?"en-US":"ru-RU"})
        :family.Engine();
    async Task<WebView2> CreateView(){
        var env=await Engine();
        if(!IsLive)throw new OperationCanceledException();
        var v=new WebView2{Visible=false,DefaultBackgroundColor=BackColor,Size=new Size(980,670)};
        Controls.Add(v);
        try{
            var options=env.CreateCoreWebView2ControllerOptions();
            options.IsInPrivateModeEnabled=guest;
            await v.EnsureCoreWebView2Async(env,options);
            if(string.Equals(v.CoreWebView2.Profile.ProfileName,ShellProfile,StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("WebView2 site profile isolation failed.");
            return v;
        }catch{v.Dispose();throw;}
    }
    async Task WarmSite(){
        try{await Profile();}
        catch(Exception e) when(e is COMException or InvalidOperationException or OperationCanceledException){
            // A real navigation retries creation if startup was interrupted.
        }
    }
    WebView2? service;
    Task<WebView2>? creatingService;
    async Task<CoreWebView2Profile> Profile(){
        var active=m.Tabs.FirstOrDefault(x=>x.Core!=null)?.Core;
        active??=telegramPage?.Core??musicPage?.Core??shortsSidePage?.Core;
        if(active!=null)return active.Profile;
        if(service!=null)return service.CoreWebView2.Profile;
        var pendingService=creatingService??=CreateView();
        try{
            var view=await pendingService;
            if(creatingService==pendingService)service=view;
            return view.CoreWebView2.Profile;
        }finally{if(creatingService==pendingService)creatingService=null;}
    }
    readonly HashSet<Page> pending=[];
    async Task LoadPage(Page t,bool focus=true){
        if(t.Url==""||t.View!=null||!pending.Add(t))return;
        t.Busy=true;t.Error="";State();
        try{
            // A navigation can arrive before the optional warm-up has finished.
            // Reuse its controller instead of allocating a second hidden renderer.
            if(service==null&&creatingService!=null)await Profile();
            var v=service;
            service=null;
            v??=await CreateView();
            if(!IsLive||(t!=musicPage&&t!=telegramPage&&t!=shortsSidePage&&!m.Tabs.Contains(t))||t.Url==""){v.Dispose();return;}
            t.View=v;
            v.KeyDown+=KeysDown;v.ZoomFactor=t.Zoom;
            v.GotFocus+=(_,_)=>{if(IsLive&&v.Parent==this&&t.View==v&&(t==Active||t==Other)&&overlay.Width>0&&MouseButtons!=MouseButtons.None)OutsidePage();};
            v.ZoomFactorChanged+=(_,_)=>{if(t.View==v){t.Zoom=v.ZoomFactor;State();Dirty();}};
            var c=v.CoreWebView2;
            c.Settings.IsWebMessageEnabled=false;
            var extMarker="ayana-ext-"+Guid.NewGuid().ToString("N");
            bool OwnPage(string url)=>t.ExtensionOwner!=""&&OwnExtensionDocument(t.ExtensionOwner,url)&&
                extensionEntries.TryGetValue(t.ExtensionOwner,out var entry)&&entry.IsEnabled;
            AttachNotifications(t,c);
            c.Settings.IsReputationCheckingRequired=true;
            c.Settings.AreHostObjectsAllowed=false;
            c.Settings.IsPasswordAutosaveEnabled=!guest&&m.On("passwords",true);
            c.Settings.IsGeneralAutofillEnabled=!guest&&m.On("autofill",true);
            c.IsMuted=t.MediaHeld||t.Muted;
            c.IsMutedChanged+=(_,_)=>{
                if(t.View!=v)return;
                if(t.MediaHeld){if(!c.IsMuted)c.IsMuted=true;return;}
                if(t.Muted!=c.IsMuted){t.Muted=c.IsMuted;Dirty();State();}
            };
            c.IsDocumentPlayingAudioChanged+=(_,_)=>{if(t.View==v){t.Playing=c.IsDocumentPlayingAudio;SetMemory(t,CanSleep(t));State();}};
            c.NavigationStarting+=(_,e)=>{
                if(t.View!=v)return;
                if(t==shortsSidePage&&!IsShortsRoute(e.Uri)){
                    e.Cancel=true;
                    string target=e.Uri;
                    if(e.IsUserInitiated&&Addresses.Http(target)){
                        BeginInvoke(()=>{if(IsLive&&t==shortsSidePage){Send(new{kind="closeSide"});New(target);}});
                    }else if(!t.HasSiteDocument){
                        t.Error="Shorts unavailable";t.Busy=false;LayoutViews();State();
                    }
                    return;
                }
                if(t==telegramPage&&!IsTelegram(e.Uri)){
                    e.Cancel=true;
                    if(sidePage==t&&e.IsUserInitiated&&Addresses.Http(e.Uri)){
                        var destination=e.Uri;
                        BeginInvoke(()=>{if(IsLive&&t==telegramPage){Send(new{kind="closeSide"});New(destination);}});
                    }
                    return;
                }
                if(t==musicPage&&!MusicSite(e.Uri)){
                    e.Cancel=true;
                    musicHint=T("Войдите на open.spotify.com в обычной вкладке и перезагрузите плеер.","Sign in at open.spotify.com in a tab and reload the player.");
                    return;
                }
                if(t==musicPage)musicHint="";
                if(StoreIntent(t,c,e))return;
                if(!Addresses.Http(e.Uri)&&!OwnPage(e.Uri)&&!e.Uri.StartsWith("blob:https://")&&e.Uri!="about:blank"){e.Cancel=true;return;}
                bool wasHidden=t.Error.Length!=0||t.DownloadOnly;
                if(previewPage==t)HideTabCard();
                ForgetPreview(t);
                t.StartNavigation(e.NavigationId,e.Uri);
                if(wasHidden)LayoutViews();
                State();
            };
            c.ContentLoading+=(_,e)=>{
                if(t.View==v&&e.NavigationId==t.NavigationId){t.HasSiteDocument=!e.IsErrorPage;t.Blocked=0;}
            };
            c.SourceChanged+=(_,e)=>{
                if(t.View!=v||t.DownloadOnly)return;
                if(e.IsNewDocument&&(t==shortsPage||t==shortsSidePage))CloseDiscussion(t);
                if(t==shortsPage){
                    if(!IsShorts(c.Source))BeginInvoke(()=>{if(t==shortsPage&&!IsShorts(t.Core?.Source))ReturnShorts();});
                }
                if(!e.IsNewDocument&&IsShortsRoute(t.Url)&&!IsShortsRoute(c.Source)){
                    if(t==shortsSidePage)BeginInvoke(()=>{if(IsLive&&t==shortsSidePage)PromoteShorts();});
                    else _=VideoEval(c,null,MiniScript+"autoShorts(false)");
                }
                if(Addresses.Http(c.Source)){t.Url=c.Source;t.ExtensionOwner="";}
                else if(OwnPage(c.Source))t.Url=c.Source;
                else if(c.Source.StartsWith("blob:")||c.Source=="about:blank") t.Url=c.Source;
                if(!e.IsNewDocument)SyncShorts(t);
                State();Dirty();
            };
            c.DocumentTitleChanged+=(_,_)=>{
                if(t.View!=v)return;
                t.Title=Short(c.DocumentTitle,180);State();Dirty();
            };
            c.HistoryChanged+=(_,_)=>{if(t.View==v)State();};
            c.FaviconChanged+=async(_,_)=>{
                try{
                    var navigation=t.NavigationId;var source=c.Source;
                    using var icon=await c.GetFaviconAsync(CoreWebView2FaviconImageFormat.Png);
                    if(t.View!=v||icon==null||icon.Length>65536)return;
                    using var ms=new MemoryStream((int)icon.Length);await icon.CopyToAsync(ms);
                    if(t.View!=v||ms.Length==0||navigation!=t.NavigationId||source!=c.Source)return;
                    var encoded=Convert.ToBase64String(ms.GetBuffer(),0,(int)ms.Length);
                    t.Icon="data:image/png;base64,"+encoded;
                    bool refresh=!t.Busy&&RememberVisitIcon(t);
                    if(m.Marks.Any(x=>x.Url==t.Url)){m.MarkIcons[t.Url]=encoded;Dirty();refresh=true;}
                    State(refresh);
                }catch{}
            };
            c.NavigationCompleted+=async(_,e)=>{
                var nav=e.NavigationId;var ok=e.IsSuccess;var status=e.HttpStatusCode;var reason=e.WebErrorStatus;
                if(t.View!=v||nav!=t.NavigationId)return;
                // Attachment handoffs frequently report a canceled navigation before DownloadStarting.
                if(!ok&&status<400&&reason is CoreWebView2WebErrorStatus.ConnectionAborted or CoreWebView2WebErrorStatus.ConnectionReset or CoreWebView2WebErrorStatus.Disconnected)
                    await Task.Delay(320);
                if(!IsLive||closing||t.View!=v||!t.CompleteNavigation(nav,ok,status,reason))return;
                t.GoogleBlocked=GoogleChallenge(c.Source,status);
                if(ok)SyncShorts(t);
                if(ok&&t!=musicPage&&t!=telegramPage&&t!=shortsSidePage&&Addresses.Http(c.Source)){
                    m.Visits++;
                    t.Title=Short(c.DocumentTitle,180);
                    if(!guest&&!m.On("noHistory")){
                        if(m.History.FirstOrDefault()?.Url==t.Url)m.History.RemoveAt(0);
                        m.History.Insert(0,new(t.Title,t.Url,DateTime.Now.ToString("yyyy-MM-dd HH:mm")));
                        while(m.History.Count>5000){
                            string dropped=m.History[^1].Url;
                            m.History.RemoveAt(m.History.Count-1);RemoveUnusedIcon(dropped);
                        }
                        RememberVisitIcon(t,true);
                    }
                }
                State();Dirty();LayoutViews();
                if(t==shortsPage){
                    if(ok&&IsShorts(c.Source))_=VideoEval(c,null,MiniScript+"shorts(true)");
                    else ReturnShorts();
                }
                if(ok&&t==Active&&!guest)_=DetectLogin(t);
            };
            c.NewWindowRequested+=(_,e)=>{
                e.Handled=true;
                if(OwnPage(c.Source)&&ExtensionWindow(c,e,t.ExtensionOwner,extMarker,t))return;
                if(e.Uri==CommentsSignal||e.Uri==CommentsSignal+"/close"){
                    bool toggle=e.Uri==CommentsSignal;
                    if(t.View==v&&(t==shortsSidePage||t==shortsPage)&&IsShorts(c.Source)&&(!toggle||e.IsUserInitiated))
                        BeginInvoke(()=>{if(t.View==v&&!CloseDiscussion(t)&&toggle)Discussion(t,true);});
                    return;
                }
                if(e.Uri==ShortsSignal){
                    if(t.View==v&&(Active==t||Other==t||t==shortsPage||t==shortsSidePage)&&e.IsUserInitiated&&IsShorts(c.Source))
                        BeginInvoke(async()=>{
                            if(t==shortsSidePage)PromoteShorts();
                            await PopShorts(t);
                        });
                    return;
                }
                if(e.Uri==MiniUrl){
                    if(t.View==v&&(Active==t||Other==t))BeginInvoke(async()=>await MiniSignal(t));
                    return;
                }
                if(e.IsUserInitiated&&Addresses.Http(e.Uri)){
                    string url=e.Uri;
                    bool background=e.Name=="ayana-open-in-background";
                    BeginInvoke(()=>{if(IsLive&&t.View==v)New(url,m.Tabs.Contains(t)?t.Space:m.Space,background,m.Tabs.Contains(t)?t:Active,middle:background);});
                }
            };
            c.WindowCloseRequested+=(_,_)=>BeginInvoke(()=>Remove(t));
            c.ContainsFullScreenElementChanged+=(_,_)=>{if(t==Active&&full!=c.ContainsFullScreenElement)BeginInvoke(Full);};
            c.ProcessFailed+=(_,e)=>{
                if(e.ProcessFailedKind is CoreWebView2ProcessFailedKind.RenderProcessExited or CoreWebView2ProcessFailedKind.BrowserProcessExited)
                    BeginInvoke(()=>{if(t.View==v){if(t==shortsPage)ReturnShorts();t.Drop();t.Error="Process stopped";State();}});
            };
            if(Program.Test)TestRoutes(c);
            SetupProtection(t,c);
            WebDialogs(c);
            c.DownloadStarting+=(_,e)=>Download(t,c,e);
            if(OwnPage(t.Url)){
                await c.AddScriptToExecuteOnDocumentCreatedAsync(TabRequests(t.ExtensionOwner,extMarker,extensionEntries[t.ExtensionOwner].Options));
                if(t.View!=v||!IsLive||closing)return;
            }
            await PrepareVideo(t,c);
            if(t.MediaHeld&&t.View==v)await HoldMedia(t,c);
            try{await c.AddScriptToExecuteOnDocumentCreatedAsync(MiddleLinks);}
            catch(COMException){}
            if(t.View!=v||!IsLive||closing)return;
            if(!guest){
                // If this runtime cannot intercept the store button, keep the native toolbar action.
                try{await c.AddScriptToExecuteOnDocumentCreatedAsync(StoreClick);}
                catch(System.Runtime.InteropServices.COMException){}
            }
            if(t.View!=v||!IsLive||closing)return;
            c.Navigate(t.Url);LayoutViews();
            if(focus && t==Active && v.Visible)v.Focus();
        }catch(Exception e){t.Drop();t.Error=e.Message;State();}finally{pending.Remove(t);}
    }
    static string Short(string? s,int max)=>string.IsNullOrEmpty(s)?"":s[..Math.Min(max,s.Length)];
    void Navigate(string url){
        var t=Active;t.Error="";
        if(t==shortsPage)ReturnShorts();
        if(url==""){t.Drop();t.Url=t.Title="";split="";ui.Focus();}
        else if(Addresses.Http(url)){
            if(t.Core!=null)t.Core.Navigate(url);
            else{t.Url=url;t.Title="";_=LoadPage(t);}
        }
        LayoutViews();State();Dirty();
    }
    void SelectPage(Page t){
        HideTabCard();
        if(!m.Tabs.Contains(t))return;
        if(m.Active!=t.Id)Active.Used=DateTime.UtcNow;
        split="";m.Space=t.Space;m.Active=t.Id;t.Used=DateTime.UtcNow;
        LayoutViews();State();Dirty();
        if(t.Url==""){ui.Focus();Send(new{kind="focus"});}
        else if(t.View==null)_=LoadPage(t);
        else{t.View.Focus();if(!guest&&!t.LoginForm)_=DetectLogin(t);}
    }
    // Tag just the trusted middle click. The regular new-window path checks the
    // user gesture and URL; web messages stay disabled on every site and frame.
    const string MiddleLinks="""
        (() => {
          const open=window.open.bind(window)
          window.addEventListener('auxclick',e=>{
            if(!e.isTrusted||e.button!==1||e.defaultPrevented)return
            const a=e.composedPath().find(x=>x instanceof HTMLAnchorElement||x instanceof HTMLAreaElement)
            if(!a||!a.hasAttribute('href')||a.hasAttribute('download')||!/^https?:$/.test(a.protocol))return
            e.preventDefault()
            open(a.href,'ayana-open-in-background')
          },true)
        })()
        """;
    void New(string url="",string? space=null,bool background=false,Page? opener=null,bool middle=false){
        if(!background&&telegramPage is {} tg&&IsTelegram(url)&&(url==tg.Url||new Uri(url).PathAndQuery is "/" or "/a/" or "/k/")){
            OpenTelegram(tg);return;
        }
        TabSound(true);
        var t=new Page{Url=url,Space=space??m.Space,MediaHeld=background&&middle&&url!=""};
        if(background)m.Tabs.Insert(m.Tabs.IndexOf(opener??Active)+1,t);
        else m.Tabs.Add(t);
        if(!background){SelectPage(t);return;}
        State();Dirty();
        if(url!=""&&(middle||!m.On("lazyTabs",true)))_=LoadPage(t,false);
    }
    void Remove(Page t,bool park=false,bool detaching=false){
        HideTabCard();
        if(t==musicPage){StopMusic();return;}
        if(t==shortsSidePage){SetShortsSide(false);Send(new{kind="closeSide"});return;}
        if(t==telegramPage){StopTelegram();return;}
        if(t==sidePage){sidePage=null;Send(new{kind="closeSide"});}
        if(!m.Tabs.Contains(t))return;
        if(!detaching&&t.Playing&&m.On("backgroundMusic",true)&&PlayerUrl(t.Url)&&musicPage is {Playing:false})StopMusic();
        park=!detaching&&musicPage==null&&t.Core!=null&&PlayerUrl(t.Url)&&(park||t.Playing&&m.On("backgroundMusic",true));
        bool keepChat=!detaching&&KeepTelegram&&IsTelegram(t.Url)&&t.Core!=null&&t.Error==""&&!t.MediaHeld&&
            !m.Tabs.Any(o=>o!=t&&IsTelegram(o.Url)&&o.Core!=null)&&telegramPage==null;
        if(!park&&!detaching)TabSound(false);
        int i=m.Tabs.IndexOf(t);
        if(!park&&!detaching&&Addresses.Http(t.Url)){m.Closed.Insert(0,new(t.Title,t.Url,t.SavedIcon));if(m.Closed.Count>35)m.Closed.RemoveRange(35,m.Closed.Count-35);}
        bool current=t.Id==m.Active;
        if(split==t.Id)split="";
        if(t==miniPage)SetMini(null);
        ForgetPreview(t);
        if(keepChat)ParkTelegram(t);
        else if(park){
            musicPage=t;exiting.Remove(t);
            SetMemory(t,false);
            t.View!.Visible=false;t.View.ZoomFactor=.8;
        }else t.Drop();
        m.Tabs.Remove(t);
        var next=m.Tabs.Skip(i).FirstOrDefault(x=>x.Space==m.Space)??m.Tabs.LastOrDefault(x=>x.Space==m.Space);
        if(current){
            if(next==null){
                m.Tabs.Add(new(){Space=m.Space});m.Active=m.Tabs.Last().Id;next=Active;
            }else m.Active=next.Id;
            SelectPage(next);
        }
        State(true);Dirty();LayoutViews();
    }
    string keepText="";
    string[] keepHosts=[];
    bool CanSleep(Page t){
        if(t==sidePage||t==telegramPage||t==musicPage||IsTelegram(t.Url)&&(KeepTelegram||m.On("telegramAlerts",true)&&!guest))return false;
        if(t.View==null||t.Id==m.Active||t.Id==split||t==miniPage||t.Pin||t.Playing||t.Busy||transferTabs.ContainsValue(t.Id))return false;
        string sites=m.Get("keep");
        if(sites=="")return true;
        if(sites!=keepText){
            keepText=sites;keepHosts=sites.Split([',',' ','\n','\r'],StringSplitOptions.RemoveEmptyEntries);
        }
        return !Uri.TryCreate(t.Url,UriKind.Absolute,out var uri)||
            !keepHosts.Any(h=>uri.Host.Equals(h,StringComparison.OrdinalIgnoreCase)||uri.Host.EndsWith("."+h,StringComparison.OrdinalIgnoreCase));
    }
    static void SetMemory(Page page,bool low){
        if(page.LowMemory==low||page.Core is not {} core)return;
        try{
            core.MemoryUsageTargetLevel=low?CoreWebView2MemoryUsageTargetLevel.Low:CoreWebView2MemoryUsageTargetLevel.Normal;
            page.LowMemory=low;
        }catch(Exception e) when(e is COMException or InvalidOperationException or NotImplementedException){}
    }
    async Task SleepPage(Page t){
        if(!CanSleep(t)||t.Suspending||t.Sleeping||t.Core is not {} core)return;
        t.Suspending=true;
        try{
            for(int i=0;i<50&&exiting.ContainsKey(t);i++)await Task.Delay(20);
            if(!IsLive||!CanSleep(t)||t.View?.Visible!=false||t.Core!=core)return;
            SetMemory(t,true);
            if(await core.TrySuspendAsync()&&IsLive&&t.Core==core){
                if(!CanSleep(t)||t.View?.Visible==true)core.Resume();
                else t.Sleeping=true;
                State();
            }
        }catch(Exception e) when(e is InvalidOperationException or COMException or NotImplementedException){}
        finally{t.Suspending=false;}
    }
    void Hibernate(bool force=false){
        int minutes=m.On("eco")?2:m.Num("sleep",20);
        int limit=m.On("low")?3:m.Num("limit",12);
        int count=m.Tabs.Count(t=>t.View!=null&&!t.Asleep&&!t.Suspending);
        if(count==0)return;
        bool changed=false;
        var now=DateTime.UtcNow;
        foreach(var t in m.Tabs.Where(t=>t.View!=null&&!t.Asleep&&!t.Suspending).OrderBy(t=>t.Used)){
            if(!CanSleep(t)){SetMemory(t,false);continue;}
            if(force||(limit>0&&count>limit)||(minutes>0&&(now-t.Used).TotalMinutes>=minutes)){
                _=SleepPage(t);count--;changed=true;
            }else SetMemory(t,true);
        }
        if(changed)State();
    }
}

