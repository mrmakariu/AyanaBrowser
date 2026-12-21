using System.Text.Json;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;

namespace Ayana;

internal sealed partial class Browser
{
    sealed record ExtensionEntry(string Id,string Name,bool IsEnabled,bool Pin,string Icon,string Popup,string Options);
    Dictionary<string,ExtensionEntry> extensionEntries=[];
    int extensionGeneration,extensionSerial;
    WebView2? extensionView;
    string extensionId="";
    bool extensionPopup;
    Rectangle extensionArea;
    Page? editorPage;
    string editorSource="";
    void CheckEditorPage(){
        if(editorPage!=null&&(editorPage!=Active||Active.Busy||Active.DownloadOnly||Active.Error!=""||Active.Core?.Source!=editorSource)){
            CloseExtensionView();Panel("");
        }
    }
    const string CookieEditorId="hlkenndednhfkekhgcdicdfddnkalmdm";
    // Each WebView2 has its own Chromium window. Find the site among tabs the
    // extension can already see. Never inject a browsing URL into a document.
    static string EditorTabScript(string id,string source,string popup){
        var salt=Guid.NewGuid().ToString("N");
        var hash=Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(salt+source)));
        return $$"""
        (()=>{
          if(window!==top || location.protocol!=='chrome-extension:' || location.hostname!=='{{id}}')return
          if(location.pathname!==new URL({{JsonSerializer.Serialize(popup)}},location.origin+'/').pathname)return
          const api=globalThis.chrome
          if(api?.runtime?.id!=='{{id}}'||!api.tabs?.query)return
          const query=api.tabs.query.bind(api.tabs)
          const target='{{hash}}'
          async function select(tabs){
            for(const tab of tabs){
              if(!tab.url || !/^https?:\/\//i.test(tab.url))continue
              const bytes=new TextEncoder().encode('{{salt}}'+tab.url)
              const digest=new Uint8Array(await crypto.subtle.digest('SHA-256',bytes))
              if(Array.from(digest,n=>n.toString(16).padStart(2,'0')).join('').toUpperCase()===target)return [tab]
            }
            return []
          }
          api.tabs.query=function(info,callback){
            if(!info?.active||!(info.currentWindow||info.lastFocusedWindow)||Object.keys(info).some(k=>!['active','currentWindow','lastFocusedWindow'].includes(k)))return query(...arguments)
            const result=query({active:true}).then(select).then(tabs=>tabs.length?tabs:query(info))
            if(typeof callback!=='function')return result
            result.then(callback,()=>query(info,callback))
          }
        })()
        """;
    }

    static bool OwnExtensionDocument(string id,string url)=>
        StorePackage.ValidId(id)&&url.StartsWith("chrome-extension://"+id+"/",StringComparison.Ordinal)
        &&Uri.TryCreate(url,UriKind.Absolute,out var page)&&page.Host==id&&page.UserInfo=="";

    // Installed extension documents only. No shell messages or general host objects.
    static string TabRequests(string id,string marker,string options)=>$$"""
        (()=>{
          if(window!==top||location.protocol!=='chrome-extension:'||location.hostname!=='{{id}}')return
          const api=globalThis.chrome
          if(api?.runtime?.id!=='{{id}}'||!api.tabs)return
          const send=window.open.bind(window)
          const channel='{{marker}}'
          function create(props={},callback){
            const task=(async()=>{
              const uri=props.url?new URL(props.url,api.runtime.getURL('/')):new URL('about:blank')
              if(!['http:','https:'].includes(uri.protocol)&&uri.href!=='about:blank'&&uri.origin!==location.origin)
                throw new Error('Unsupported tab destination')
              if(uri.username||uri.password)throw new Error('Invalid destination')
              const active=props.active!==false
              send(uri.href,channel+(active?'-open':'-background'))
              // Only return a real Chromium tab if this extension may see it.
              for(const ms of [80,160,320]){
                await new Promise(resolve=>setTimeout(resolve,ms))
                const list=await api.tabs.query({})
                const found=list.find(t=>t.url===uri.href||t.pendingUrl===uri.href)
                if(found)return found
              }
            })()
            if(typeof callback!=='function')return task
            task.then(callback,()=>callback(undefined))
          }
          api.tabs.create=create
          const options={{JsonSerializer.Serialize(options)}}
          if(options)api.runtime.openOptionsPage=callback=>create({url:options},callback)
        })()
        """;

    void QueueExtensionTab(string id,string url,bool background,Page opener){
        if(!IsLive||closing||guest||url.Length>16384||
           !(url=="about:blank"||Addresses.Http(url)||OwnExtensionDocument(id,url)))return;
        BeginInvoke(()=>{
            if(!IsLive||closing||guest||!m.Tabs.Contains(opener)||!extensionEntries.TryGetValue(id,out var entry)||!entry.IsEnabled)return;
            if(!background&&extensionId==id)Panel("");
            if(OwnExtensionDocument(id,url)){
                var tab=new Page{Url=url,Space=opener.Space,ExtensionOwner=id,Title=entry.Name};
                TabSound(true);
                if(background){m.Tabs.Insert(m.Tabs.IndexOf(opener)+1,tab);_=LoadPage(tab,false);State();Dirty();}
                else{m.Tabs.Add(tab);SelectPage(tab);}
            }else New(url=="about:blank"?"":url,opener.Space,background,opener);
        });
    }

    bool ExtensionWindow(CoreWebView2 core,CoreWebView2NewWindowRequestedEventArgs e,string id,string marker,Page opener){
        if(!OwnExtensionDocument(id,core.Source))return false;
        e.Handled=true;
        var source=e.OriginalSourceFrameInfo?.Source;
        if(!OwnExtensionDocument(id,source??""))return true;
        bool background=e.Name==marker+"-background";
        if(e.IsUserInitiated||background||e.Name==marker+"-open"||source==core.Source)
            QueueExtensionTab(id,e.Uri,background,opener);
        return true;
    }

    // Read the content box, not the document viewport. A fixed-size popup may
    // have a transparent backdrop or a gradient that repeats below its body.
    const string MeasurePopup="""
        (()=>{
          const b=document.body
          if(!b)return null
          const r=b.getBoundingClientRect(),css=getComputedStyle(b)
          const px=s=>parseFloat(s)||0
          let w=r.right+px(css.marginRight),h=r.bottom+px(css.marginBottom)
          if(Math.abs(w-innerWidth)<2&&b.childElementCount===1){
            const child=b.firstElementChild.getBoundingClientRect()
            if(child.width>160&&child.width<w-16)w=child.right+r.left
          }
          if(b.scrollWidth>b.clientWidth+2)w=Math.max(w,b.scrollWidth+r.left)
          if(b.scrollHeight>b.clientHeight+2)h=Math.max(h,b.scrollHeight+r.top)
          return [Math.ceil(w),Math.ceil(h)]
        })()
        """;
    async Task FitPopup(WebView2 view,string id,int serial,ulong navigation){
        bool Current()=>IsLive&&!closing&&serial==extensionSerial&&extensionView==view&&
            !view.IsDisposed&&extensionPopup&&navigation==popupNavigation;
        try{
            int lastW=0,lastH=0;
            double zoom=1;
            for(int i=0;Current();i++){
                if(i>0)await Task.Delay(i<5?130:650);
                if(!Current())return;
                var raw=await view.CoreWebView2.ExecuteScriptAsync(MeasurePopup);
                if(!Current())return;
                var size=JsonSerializer.Deserialize<int[]>(raw);
                if(size is not [int w,int h]||w<1||h<1)continue;
                if(i==0||Math.Abs(w*zoom-lastW)>4)
                    zoom=Math.Clamp(352.0/w,1,1.5);
                int width=Math.Clamp((int)Math.Ceiling(w*zoom),170,820);
                int height=Math.Clamp((int)Math.Ceiling(h*zoom),48,960);
                if(Math.Abs(width-lastW)<2&&Math.Abs(height-lastH)<2)continue;
                lastW=width;lastH=height;
                if(Math.Abs(view.ZoomFactor-zoom)>.005)view.ZoomFactor=zoom;
                Send(new{kind="extensionSize",id,width,height});
            }
        }catch(Exception e) when(e is InvalidOperationException or System.Runtime.InteropServices.COMException or JsonException or ArgumentException){}
    }
    ulong popupNavigation;

    // Profiles created before this flag was introduced still get a discovery pass.
    bool ShouldLoadExtensions()=>m.HasExtensions!=false||m.ExtensionFolders.Count>0||m.Get("sponsorId")!=""||
        m.Prefs.Keys.Any(k=>k.StartsWith("storeFolder.",StringComparison.Ordinal));
    async Task LoadExtensionButtons(){
        await Task.Delay(250);
        // Reuse the controller being restored on startup, if it is almost ready.
        for(int i=0;i<24&&IsLive&&!closing&&pending.Count>0&&Active.Core==null;i++)await Task.Delay(50);
        if(!IsLive||closing)return;
        try{await Extensions("extensions","");}
        catch(Exception ex){if(IsLive&&!closing)Program.Error(ex);}
    }
    static string ExtensionFile(string file){
        file=file.TrimStart('/');
        if(file==""||file.Length>1024||file.Contains('\\')||file.Contains(':')||file.Contains('%')||
           file.Any(char.IsControl)||file.Split('/').Any(s=>s is ".." or "."))return "";
        return file;
    }
    static string IconData(string path,string relative){
        if(path==""||relative==""||!relative.EndsWith(".png",StringComparison.OrdinalIgnoreCase))return "";
        try{
            foreach(var segment in relative.Split('/')){
                if(segment==""||segment.EndsWith(' ')||segment.EndsWith('.'))return "";
                path=Path.Combine(path,segment);
                if((File.GetAttributes(path)&FileAttributes.ReparsePoint)!=0)return "";
            }
            using var stream=File.OpenRead(path);
            if(stream.Length is <24 or >262144)return "";
            var bytes=new byte[stream.Length];stream.ReadExactly(bytes);
            if(!bytes.AsSpan(0,8).SequenceEqual(new byte[]{137,80,78,71,13,10,26,10}))return "";
            return "data:image/png;base64,"+Convert.ToBase64String(bytes);
        }catch{return "";}
    }
    static ExtensionEntry ReadEntry(ExtensionEntry entry,string folder,string json=""){
        try{
            if(json.Length==0){
                var manifest=new FileInfo(Path.Combine(folder,"manifest.json"));
                if(folder==""||!Path.IsPathFullyQualified(folder)||!manifest.Exists||manifest.Length>2097152||
                   (manifest.Attributes&FileAttributes.ReparsePoint)!=0)return entry;
                json=File.ReadAllText(manifest.FullName);
            }
            using var doc=JsonDocument.Parse(json,new(){AllowTrailingCommas=true,CommentHandling=JsonCommentHandling.Skip});
            JsonElement At(JsonElement el,string key)=>el.ValueKind==JsonValueKind.Object&&el.TryGetProperty(key,out var v)?v:default;
            string PathOf(JsonElement el)=>el.ValueKind==JsonValueKind.String?ExtensionFile(el.GetString()!):"";
            var root=doc.RootElement;
            var action=At(root,"action");
            if(action.ValueKind!=JsonValueKind.Object)action=At(root,"browser_action");
            var popup=PathOf(At(action,"default_popup"));
            if(popup=="")popup=PathOf(At(At(root,"side_panel"),"default_path"));
            var options=PathOf(At(At(root,"options_ui"),"page"));
            if(options=="")options=PathOf(At(root,"options_page"));
            string icon="";
            foreach(var icons in new[]{At(action,"default_icon"),At(root,"icons")}){
                if(icons.ValueKind==JsonValueKind.Object){
                    foreach(var size in new[]{"32","24","38","48","64","19","16","96","128"}){
                        icon=IconData(folder,PathOf(At(icons,size)));
                        if(icon!="")break;
                    }
                }else icon=IconData(folder,PathOf(icons));
                if(icon!="")break;
            }
            return entry with {Popup=popup,Options=options,Icon=icon};
        }catch{return entry;}
    }
    // Older, manually installed extensions may not have a recorded source folder.
    async Task<ExtensionEntry> LegacyEntry(ExtensionEntry entry){
        if(!entry.IsEnabled||!IsLive||closing)return entry;
        try{
            using var view=await CreateView();
            var core=view.CoreWebView2;
            core.Settings.IsWebMessageEnabled=false;
            core.Settings.AreHostObjectsAllowed=false;
            var address="chrome-extension://"+entry.Id+"/manifest.json";
            var done=new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            core.NavigationStarting+=(_,e)=>e.Cancel=e.Uri!=address;
            core.NavigationCompleted+=(_,e)=>done.TrySetResult(e.IsSuccess);
            core.NewWindowRequested+=(_,e)=>e.Handled=true;
            core.DownloadStarting+=(_,e)=>e.Cancel=true;
            core.Navigate(address);
            if(await done.Task.WaitAsync(TimeSpan.FromSeconds(3))&&core.Source==address){
                var json=await core.ExecuteScriptAsync("globalThis.chrome?.runtime?.getManifest?.() ?? JSON.parse(document.querySelector('pre')?.textContent || document.body.innerText)");
                return ReadEntry(entry,"",json);
            }
        }catch{}
        return entry;
    }
    async Task SendButtons(CoreWebView2BrowserExtension[] installed){
        int next=++extensionGeneration;
        var entries=installed.Where(x=>StorePackage.ValidId(x.Id))
            .Select(x=>new ExtensionEntry(x.Id,x.Name,x.IsEnabled,m.On("extPin."+x.Id,true),"","","")).ToArray();
        var paths=entries.Select(x=>(Token:m.Get("storeFolder."+x.Id),Folder:m.ExtensionFolders.GetValueOrDefault(x.Id,""))).ToArray();
        for(int i=0;i<entries.Length;i++){
            var entry=entries[i];var (token,folder)=paths[i];
            if(token!="")try{folder=ManagedFolder(dir,entry.Id,token);}catch{}
            if(folder=="")entries[i]=await LegacyEntry(entry);
            else entries[i]=await Task.Run(()=>ReadEntry(entry,folder));
            if(extensionGeneration!=next||!IsLive||closing)return;
        }
        if(!IsLive||closing||next!=extensionGeneration)return;
        if(m.HasExtensions!=(entries.Length>0)){m.HasExtensions=entries.Length>0;Dirty();}
        extensionEntries=entries.ToDictionary(x=>x.Id);
        Send(new{kind="extensions",items=entries.OrderBy(x=>x.Name).Select(x=>new{x.Id,x.Name,x.IsEnabled,x.Pin,x.Icon,sitePanel=x.Id==CookieEditorId,hasPanel=x.Popup!="",hasOptions=x.Options!=""})});
    }
    void LayoutExtension(Rectangle area){
        extensionArea=Rectangle.Intersect(ClientRectangle,area);
        if(extensionView is not {} view)return;
        if(extensionArea.Width<50||extensionArea.Height<30){view.Visible=false;return;}
        view.Bounds=extensionArea;view.BringToFront();view.Visible=true;
    }
    void CloseExtensionView(){
        extensionSerial++;
        var view=extensionView;
        editorPage=null;editorSource="";
        extensionView=null;extensionPopup=false;extensionId="";view?.Dispose();
    }
    async Task OpenExtensionView(string id,bool options){
        CloseExtensionView();
        if(guest||!extensionEntries.TryGetValue(id,out var entry)||!entry.IsEnabled){Panel("extensions");return;}
        string path=options?entry.Options:entry.Popup;
        if(path==""){Panel("extensions");return;}
        if(id==CookieEditorId&&!options){
            if(Active.Busy||Active.Error!=""||Active.DownloadOnly||Active.Core?.Source is not string source||!Addresses.Http(source)){
                Panel("");
                Toast(Active.Busy?T("Дождитесь загрузки сайта и откройте Cookie-Editor ещё раз.","Wait for the site to finish loading, then reopen Cookie-Editor."):
                    T("Откройте сайт в этой вкладке, затем нажмите Cookie-Editor.","Open a website in this tab, then click Cookie-Editor."));
                return;
            }
            editorPage=Active;editorSource=source;
        }
        if(!options&&editorPage==null&&Active.Core is {} active&&!Active.Busy&&Addresses.Http(active.Source)){
            editorPage=Active;editorSource=active.Source;
        }
        var serial=extensionSerial;
        var marker="ayana-ext-"+Guid.NewGuid().ToString("N");
        var prefix="chrome-extension://"+id+"/";
        void Failure(){
            if(!IsLive||closing||serial!=extensionSerial)return;
            CloseExtensionView();Panel("extensions");
            Toast(T("Не удалось открыть интерфейс расширения.","Could not open extension panel."),2);
        }
        try{
            extensionId=id;extensionPopup=!options;
            var view=await CreateView();
            if(serial!=extensionSerial||!IsLive||closing){view.Dispose();return;}
            extensionView=view;
            view.KeyDown+=(_,e)=>{if(e.KeyCode==Keys.Escape&&serial==extensionSerial){e.Handled=true;Panel("");}};
            var core=view.CoreWebView2;
            core.Settings.IsWebMessageEnabled=false;
            core.Settings.AreHostObjectsAllowed=false;
            core.Settings.IsStatusBarEnabled=false;
            core.PermissionRequested+=(_,e)=>e.State=CoreWebView2PermissionState.Deny;
            core.DownloadStarting+=(_,e)=>e.Cancel=true;
            core.NavigationStarting+=(_,e)=>{
                if(OwnExtensionDocument(id,e.Uri)){popupNavigation=e.NavigationId;return;}
                e.Cancel=true;
                if(serial==extensionSerial&&e.IsUserInitiated&&!e.IsRedirected&&OwnExtensionDocument(id,core.Source)&&Addresses.Http(e.Uri))
                    QueueExtensionTab(id,e.Uri,false,Active);
            };
            core.NewWindowRequested+=(_,e)=>{
                e.Handled=true;
                if(serial==extensionSerial)ExtensionWindow(core,e,id,marker,Active);
            };
            core.WindowCloseRequested+=(_,_)=>{if(IsLive&&serial==extensionSerial)Panel("");};
            core.NavigationCompleted+=(_,e)=>{
                if(e.IsSuccess&&IsLive&&serial==extensionSerial&&e.NavigationId==popupNavigation){
                    if(!options)_=FitPopup(view,id,serial,e.NavigationId);
                    if(!Program.Test&&Form.ActiveForm==this)view.Focus();
                    Send(new{kind="extensionReady",id});
                }
                if(!e.IsSuccess&&e.NavigationId==popupNavigation&&e.WebErrorStatus!=CoreWebView2WebErrorStatus.OperationCanceled&&IsLive&&serial==extensionSerial)
                    BeginInvoke(Failure);
            };
            core.ProcessFailed+=(_,e)=>{if(IsLive&&e.ProcessFailedKind==CoreWebView2ProcessFailedKind.RenderProcessExited)BeginInvoke(Failure);};
            LayoutExtension(extensionArea);
            await core.AddScriptToExecuteOnDocumentCreatedAsync(TabRequests(id,marker,entry.Options));
            if(!IsLive||closing||serial!=extensionSerial)return;
            if(editorPage!=null){
                await core.AddScriptToExecuteOnDocumentCreatedAsync(EditorTabScript(id,editorSource,path));
                if(!IsLive||closing||serial!=extensionSerial)return;
            }
            core.Navigate(prefix+path);
        }catch{Failure();}
    }
}
