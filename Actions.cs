using System.Text.Json;
using System.Diagnostics;
using System.Security.Cryptography;
using Microsoft.Web.WebView2.Core;
using QRCoder;
namespace Ayana;

internal sealed partial class Browser
{
    internal static readonly Dictionary<string,string> Defaults=new(){
        ["Ctrl+T"]="new",["Ctrl+W"]="close",["Ctrl+Shift+T"]="undo",["Ctrl+L"]="focus",
        ["Ctrl+D"]="mark",["Ctrl+J"]="downloads",["Ctrl+H"]="history",["Ctrl+Shift+B"]="marks",
        ["Ctrl+K"]="palette",["Ctrl+Shift+A"]="tabs",["Ctrl+Shift+N"]="guest",["Ctrl+R"]="reload",
        ["F5"]="reload",["F11"]="full",["Alt+Left"]="back",["Alt+Right"]="forward",["Alt+Home"]="new",
        ["Alt+A"]="aya",["Alt+B"]="toggleRail",["Alt+P"]="pip",["Alt+T"]="translate",
        ["Ctrl+Tab"]="next",["Ctrl+Shift+Tab"]="prev",["Ctrl+Shift+S"]="fullShot",["Ctrl+P"]="print"
    };
    void KeysDown(object? sender,KeyEventArgs e){
        if(!IsLive||e.KeyCode is Keys.Menu or Keys.ShiftKey or Keys.ControlKey)return;
        var key=(e.Control?"Ctrl+":"")+(e.Alt?"Alt+":"")+(e.Shift?"Shift+":"")+e.KeyCode;
        var cmd=m.Get("key."+key,Defaults.GetValueOrDefault(key,""));
        if(cmd=="none"){e.Handled=true;e.SuppressKeyPress=true;return;}
        if(sender!=null&&(sender==shortsPage?.View||sender==shortsSidePage?.View)&&(key=="Escape"||cmd=="pip")){
            e.Handled=e.SuppressKeyPress=true;
            BeginInvoke(async()=>{
                if(key=="Escape"&&CloseDiscussion(sender==shortsPage?.View?shortsPage:shortsSidePage))return;
                if(sender==shortsPage?.View){ReturnShorts();return;}
                if(shortsSidePage is not {} feed||sender!=feed.View)return;
                if(key=="Escape"){Send(new{kind="closeSide"});return;}
                PromoteShorts();await PopShorts(feed);
            });
            return;
        }
        if(key=="Escape"&&full&&Active.Core?.ContainsFullScreenElement!=true)cmd="full";
        if(cmd.Length==0)return;
        e.Handled=true;e.SuppressKeyPress=true;
        BeginInvoke(async()=>{try{await Command(cmd,"");}catch(Exception x){Toast(x.Message,2);}});
    }
    async Task Action(JsonElement j){
        string Get(string k)=>j.TryGetProperty(k,out var val)?val.ToString():"";
        var cmd=Get("cmd");var v=Get("v");var k=Get("k");
        if(cmd=="ready"){
            sentMarks=sentHistory=null;
            ready=true;Wallpaper();State(true);idle.Start();
            onReady?.Invoke();onReady=null;
            if(Program.Test&&!child){_=TestBrowser();return;}
            if(!guest&&ShouldLoadExtensions())_=LoadExtensionButtons();
            if(m.On("warm")&&Active.Url==""&&pendingLinks.Count==0&&!child) _=WarmSite();
            if(Program.UpdatedId is string updated){
                Program.UpdatedId=null;
                Toast(Program.UpdateFailed?T("Не удалось установить обновление. Восстановлена предыдущая версия.","Update failed. Previous version restored."):
                    T("AyanaBrowser обновлён до ","AyanaBrowser updated to ")+Versions.Current);
                _=Task.Run(async()=>{await Task.Delay(3500);Updater.Clean(updated);});
            }
            if(!child)_=Updates(true);
            if(pendingLinks.Count>0){while(pendingLinks.TryDequeue(out var address))External(address);}
            else if(Active.Url!="")await LoadPage(Active);
            else Send(new{kind="focus"});
            if(!m.On("lazyTabs",true)&&m.On("preload")&&!m.On("low")&&!m.On("eco"))
                foreach(var t in m.Tabs.Where(x=>x!=Active&&x.Space==m.Space&&x.Url!="").Take(2).ToList())await LoadPage(t,false);
            return;
        }
        if(!IsLive)return;
        switch(cmd){
            case "music":await MusicAction(k,v,Get("label"));return;
            case "closeComments":CloseDiscussion(shortsSidePage);return;
            case "shortsTab":PromoteShorts();return;
            case "reloadShorts":if(shortsSidePage!=null){SetShortsSide(false);SetShortsSide(true);LayoutViews();}return;
            case "inboxPreview":await PreviewInbox(v);return;
            case "inboxStatus":await InboxStatus();return;
            case "telegramSide":await TelegramSide();return;
            case "telegram":OpenTelegram();return;
            case "previewOff":HideTabCard();return;
            case "preview":
            case "layout":
                int Px(string key)=>(int)Math.Round(j.GetProperty(key).GetDouble()*DeviceDpi/96);
                if(cmd=="preview"){await ShowTabCard(v,new Rectangle(Px("x")+ui.Left,Px("y")+ui.Top,Px("w"),Px("h")),k=="vertical");return;}
                overlay=j.TryGetProperty("dx",out _)?new Rectangle(Px("dx")+ui.Left,Px("dy")+ui.Top,Px("dw"),Px("dh")):Rectangle.Empty;
                if(j.TryGetProperty("ex",out _))LayoutExtension(new Rectangle(Px("ex")+ui.Left,Px("ey")+ui.Top,Px("ew"),Px("eh")));
                sideBox=j.TryGetProperty("sx",out _)?new Rectangle(Px("sx")+ui.Left,Px("sy")+ui.Top,Px("sw"),Px("sh")):Rectangle.Empty;
                bool wantsShorts=j.TryGetProperty("shortsSide",out var sideFlag)&&sideFlag.ValueKind==JsonValueKind.True;
                SetShortsSide(wantsShorts);
                if(sideBox.Width<=0||wantsShorts){
                    if(!wantsShorts)sidePage=null;
                    if(!KeepTelegram)StopTelegram();
                }
                musicBox=j.TryGetProperty("mx",out _)?new Rectangle(Px("mx")+ui.Left,Px("my")+ui.Top,Px("mw"),Px("mh")):Rectangle.Empty;
                viewport=new Rectangle(Px("x")+ui.Left,Px("y")+ui.Top,Px("w"),Px("h"));LayoutViews();return;
            case "extView":await OpenExtensionView(v,k=="options");return;
            case "extClose":CloseExtensionView();return;
            case "writeDoc":{
                var doc=new DocumentNote(k,Short(Get("title"),100),Short(v,100000));
                if(!Guid.TryParse(k,out _))return;
                var pos=m.Documents.FindIndex(o=>o.Id==k);
                if(pos<0)m.Documents.Insert(0,doc);else m.Documents[pos]=doc;
                Dirty();return;
            }
            case "deleteDoc":
                if(Confirm(T("Удалить заметку без возможности восстановления?","Permanently delete this note?"),T("Заметки","Notes"),T("Удалить","Delete"))){
                    m.Documents.RemoveAll(o=>o.Id==k);Dirty();State(true);Send(new{kind="docDeleted",id=k});
                }
                return;
            case "note":m.Note=Short(v,100000);Dirty();return;
            case "todo":m.Todos=j.GetProperty("v").Deserialize<List<Todo>>(Program.Json)??[];Dirty();return;
            case "pref":
                if(k=="autoShorts"){SetAutoShorts(v=="1");return;}
                m.Prefs[k]=v;
                if(k=="backgroundTelegram"&&!KeepTelegram&&sidePage!=telegramPage)StopTelegram();
                if(k=="telegramAlerts"&&!m.On(k,true))CloseNotices();
                if(k=="tabPreview"&&!m.On(k,true))ResetPreviews();
                if(k is "shield" or "hideAds")UpdateShield();
                if(k=="gestures")gestures.Enabled=m.On(k);
                if(k is "keep" or "sleep" or "eco" or "low" or "limit")Hibernate();
                if(k=="passwords"||k=="autofill")
                    foreach(var t in m.Tabs.Where(x=>x.Core!=null)){
                        t.Core!.Settings.IsPasswordAutosaveEnabled=!guest&&m.On("passwords",true);
                        t.Core.Settings.IsGeneralAutofillEnabled=!guest&&m.On("autofill",true);
                    }
                if(k=="lang"&&m.Spaces.Count==1&&m.Space==(En?"Личное":"Personal")){
                    m.Space=m.Spaces[0]=T("Личное","Personal");foreach(var t in m.Tabs)t.Space=m.Space;
                }
                break;
            case "quickMove":{
                var tileFrom=m.Quick.FindIndex(x=>x.Url==v);var tileTo=m.Quick.FindIndex(x=>x.Url==k);
                if(tileFrom<0||tileTo<0||tileFrom==tileTo)return;
                var movedLink=m.Quick[tileFrom];m.Quick.RemoveAt(tileFrom);m.Quick.Insert(tileTo,movedLink);break;
            }
            case "quickEdit":{
                var pos=m.Quick.FindIndex(x=>x.Url==Get("original"));
                var destination=Addresses.Resolve(v,"");
                if(pos<0||!Addresses.Http(destination)||destination==Addresses.Search(v.Trim(),"")||k.Trim()==""){Toast(T("Проверьте название и адрес","Check the name and URL"),3);return;}
                var prev=m.Quick[pos];
                if(prev.Url!=destination){
                    if(m.Quick.Any(x=>x.Url==destination)){Toast(T("Адрес уже есть","Duplicate address"),3);return;}
                    m.QuickArt.Remove(prev.Url);
                }
                m.Quick[pos]=new(Short(k,100),destination);Send(new{kind="quickSaved"});break;
            }
            case "quickAdd":
                var link=Addresses.Resolve(v,"");
                if(Addresses.Http(link)&&m.Quick.All(x=>x.Url!=link))m.Quick.Add(new(Short(k,36),link));break;
            case "rename":
                if(v.Trim().Length>0&&!guest){name=Short(v.Trim(),32);File.WriteAllText(Path.Combine(dir,"name"),name);}Profiles();break;
            case "detach":if(m.Tabs.Find(p=>p.Id==v) is {} moved)Detach(moved);return;
            case "move":
                var src=m.Tabs.Find(x=>x.Id==v);var dest=m.Tabs.Find(x=>x.Id==k);
                if(src!=null&&dest!=null&&src!=dest&&src.Space==dest.Space){
                    m.Tabs.Remove(src);src.Pin=dest.Pin;
                    m.Tabs.Insert(m.Tabs.IndexOf(dest)+(Get("after")=="True"?1:0),src);
                }break;
            case "group":
                if(m.Tabs.Find(x=>x.Id==k) is Page g)g.Group=Short(v,32);break;
            case "fault":if(Program.Test)Program.Report("JS ERROR "+v);return;
            case "suggest":await Suggest(v,k);return;
            case "chatList":case "chatNew":case "chatSwitch":case "chatRename":case "chatDelete":case "chatStop":
                ChatAction(cmd,v,k);return;
            case "ai":await Chat(v,k,Get("thread"));return;
            case "migrate":await Migrate(v,Get("marks")=="True",Get("history")=="True",Get("prefs")=="True",Get("logins"),Get("sessions"));return;
            default:await Command(cmd,v);return;
        }
        State(true);Dirty();
    }
    void Profiles()=>Send(new{kind="profiles",items=Program.Profiles().ToList()});
    async Task Command(string cmd,string v){
        var a=Active;var c=a.Core;
        var t=m.Tabs.Find(p=>p.Id==v)??a;
        switch(cmd){
            case "siteShield":
                var host=ShieldHost(a.Url);
                if(host==""||host!=v||!m.On("shield",true))return;
                if(!m.Prefs.Remove("allowAds."+host))m.Prefs["allowAds."+host]="1";
                UpdateShield();break;
            case "toggleRail":m.Prefs["rail"]=m.On("rail",true)?"0":"1";break;
            case "min":WindowState=FormWindowState.Minimized;return;
            case "max":WindowState=WindowState==FormWindowState.Maximized?FormWindowState.Normal:FormWindowState.Maximized;return;
            case "exit":Close();return;
            case "full":Full();return;
            case "focus":ui.Focus();Send(new{kind="focus"});return;
            case "new":New();return;
            case "background":
                if(v==""||Addresses.Http(v))New(v,background:true,middle:true);
                return;
            case "home":Navigate("");return;
            case "clearSearch":m.Searches.Clear();break;
            case "go":case "open":
                var url=Addresses.Resolve(v,m.Get("engine"));
                if(cmd=="go"&&a.Busy&&url==a.Url)return;
                if(url==Addresses.Search(v.Trim(),m.Get("engine")))RememberSearch(v);
                if(cmd=="open")New(url);else Navigate(url);return;
            case "back":if(c?.CanGoBack==true)c.GoBack();return;
            case "forward":if(c?.CanGoForward==true)c.GoForward();return;
            case "stop":c?.Stop();return;
            case "retry":
            case "reload":
                if(cmd=="reload")t=a;
                t.Error="";LayoutViews();State();
                if(t.Core!=null)t.Core.Reload();else await LoadPage(t);
                return;
            case "editAddress":
                if(t==Other)await Command("swap","");
                ui.Focus();Send(new{kind="focus"});return;
            case "select":SelectPage(t);return;
            case "close":Remove(t);return;
            case "undo":if(m.Closed.Count>0){var closed=m.Closed[0];m.Closed.RemoveAt(0);New(closed.Url);}break;
            case "next":case "prev":
                var pages=m.Tabs.Where(x=>x.Space==m.Space).ToList();
                SelectPage(pages[(pages.IndexOf(a)+(cmd=="next"?1:-1)+pages.Count)%pages.Count]);return;
            case "duplicate":New(t.Url);return;
            case "mute":t.Muted=!t.Muted;if(t.Core!=null)t.Core.IsMuted=t.MediaHeld||t.Muted;break;
            case "pin":t.Pin=!t.Pin;SetMemory(t,CanSleep(t));break;
            case "sleep":if(CanSleep(t))await SleepPage(t);else Toast(T("Вкладка используется или защищена","Tab in use or protected"),3);break;
            case "hibernate":Hibernate(true);return;
            case "splitRatio":if(int.TryParse(v,out var ratio))SetSplitRatio(ratio);return;
            case "splitBar":m.Prefs["splitBar"]=m.On("splitBar",true)?"0":"1";break;
            case "split":
                if(a!=t&&a.Url!=""&&t.Url!=""){split=t.Id;await LoadPage(t,false);}
                else split="";
                LayoutViews();break;
            case "swap":
                if(Other!=null){(m.Active,split)=(split,m.Active);LayoutViews();Active.View?.Focus();}break;
            case "space":
                var label=Short(v.Trim(),30);if(label=="")return;
                if(!m.Spaces.Contains(label))m.Spaces.Add(label);
                if(m.Tabs.Find(x=>x.Space==label) is Page page)SelectPage(page);else New("",label);return;
            case "batch":
                foreach(string u in m.Get("batch").Split('\n').Select(x=>x.Trim()).Where(Addresses.Http).Distinct().Take(10))
                    if(!m.Tabs.Any(t=>t.Space==m.Space&&t.Url==u))New(u,background:true);
                return;
            case "moveSpace":
                if(m.Spaces.Contains(v)){t.Space=v;SelectPage(t);}return;
            case "removeSpace":
                if(m.Spaces.Count>1&&m.Spaces.Contains(v)&&Confirm(T("Переместить вкладки в другое пространство и удалить это?","Move tabs to another space and delete this one?"),T("Удалить пространство?","Remove workspace?"),T("Удалить","Remove"))){
                    m.Spaces.Remove(v);
                    foreach(var p in m.Tabs.Where(x=>x.Space==v))p.Space=m.Spaces[0];m.Space=Active.Space;
                }break;
            case "mark":
                if(!Addresses.Http(a.Url))return;
                if(m.Marks.RemoveAll(x=>x.Url==a.Url)==0){
                    m.Marks.Insert(0,new(a.Title,a.Url));
                    if(a.Icon.StartsWith("data:image/png;base64,"))m.MarkIcons[a.Url]=a.Icon[22..];
                }else m.MarkIcons.Remove(a.Url);
                break;
            case "delMark":m.MarkIcons.Remove(v);m.Marks.RemoveAll(x=>x.Url==v);break;
            case "delQuick":m.QuickArt.Remove(v);m.Quick.RemoveAll(x=>x.Url==v);break;
            case "delHistory":m.History.RemoveAll(x=>x.Url==v);RemoveUnusedIcon(v);break;
            case "clearHistory":
                if(Confirm(T("Удалить журнал и список недавно закрытых вкладок?","Clear history and recently closed tabs?"),T("Очистить историю?","Clear history?"),T("Очистить","Clear"))){
                    translations.Clear();m.History.Clear();m.HistoryIcons.Clear();m.Searches.Clear();m.Closed.Clear();await (await Profile()).ClearBrowsingDataAsync(CoreWebView2BrowsingDataKinds.BrowsingHistory);
                }break;
            case "clear":
                if(Confirm(T("Закрыть страницы, удалить историю, кэш, разрешения и данные сайтов, включая авторизации?","Close pages and delete history, cache, permissions and site data including logins?"),T("Очистить данные?","Clear browsing data?"),T("Очистить","Clear")))await Clear(false);break;
            case "clearPasswords":
                if(!guest&&Confirm(T("Удалить все сохранённые пароли и данные автозаполнения этого профиля?","Delete all saved passwords and autofill data in this profile?"),T("Удалить пароли?","Delete passwords?"),T("Удалить","Delete"))){
                    await (await Profile()).ClearBrowsingDataAsync(CoreWebView2BrowsingDataKinds.PasswordAutosave|CoreWebView2BrowsingDataKinds.GeneralAutofill);
                    File.Delete(VaultPath);State(true);
                    Toast(T("Данные удалены","Data removed"));
                }
                return;
            case "profiles":Profiles();return;
            case "switch":if(Program.Profiles().Any(x=>x.Id==v))Program.Open(v);return;
            case "guest":Program.Open("guest-"+Guid.NewGuid().ToString("N"),T("Инкогнито","Incognito"),true);return;
            case "create":if(v.Trim()!="")Program.Open(Guid.NewGuid().ToString("N"),Short(v.Trim(),32));Profiles();return;
            case "lock":
                if(guest)return;
                var gate=Path.Combine(dir,"gate");
                if(File.Exists(gate)){if(Program.Verify(gate,this,m))File.Delete(gate);}
                else if(Program.Password(T("Новый пароль · от 8 символов","New password · 8 characters minimum"),this,m) is string pw){
                    if(pw.Length<8||pw!=Program.Password(T("Повторите пароль","Repeat password"),this,m)){Toast(T("Проверьте длину и совпадение паролей","Check password length and confirmation"),2);return;}
                    var salt=RandomNumberGenerator.GetBytes(16);Program.Atomic(gate,[..salt,..Program.Derive(pw,salt)]);
                }
                Profiles();return;
            case "backup":case "restoreBackup":case "export":case "html":await Files(cmd);break;
            case "sources":wizardVisible=true;Sources();return;
            case "leaveWizard":wizardVisible=false;CancelHandoff();searchSerial++;chosenExports=null;candidates.Clear();return;
            case "cancelHandoff":CancelHandoff();return;
            case "importPasswords":case "importCookies":await SensitiveImport(cmd=="importPasswords");return;
            case "vault":Vault(v=="current");return;
            case "exportFolder":await ChooseExports(v);return;
            case "findExports":await FindExports(v);return;
            case "chooseDefault":DefaultBrowser.Choose();return;
            case "later":snooze=true;State();return;
            case "updates":await Updates(false);return;
            case "cancelUpdate":updateStop?.Cancel();return;
            case "cancelSuggest":suggestStop?.Cancel();return;
            case "aiSearch":RememberSearch(v);Navigate(Addresses.Search(v.Trim(),"https://www.google.com/search?udm=50&q={q}"));return;
            case "searchText":RememberSearch(v);if(!string.IsNullOrWhiteSpace(v))Navigate(Addresses.Search(v,m.Get("engine")));return;
            case "storeInstall":await InstallStore(v);return;
            case "sponsor":await Sponsor();return;
            case "cancelSponsor":if(!storeAdding)sponsorRequest?.Cancel();return;
            case "translate":await Translate(v);return;
            case "hideTranslation":a.TranslationHidden=true;State();return;
            case "proxySettings":Process.Start(new ProcessStartInfo("ms-settings:network-proxy"){UseShellExecute=true});return;
            case "googleHelp":New("https://support.google.com/websearch/answer/86640?hl="+T("ru","en"));return;
            case "altSearch":
                var query=GoogleQuery(a.Url);
                if(query!="")New("https://duckduckgo.com/?q="+Uri.EscapeDataString(query));
                else New("https://duckduckgo.com/");
                return;
            case "extensions":case "install":case "pinExt":case "toggleExt":case "delExt":await Extensions(cmd,v);return;
            case "permissions":case "resetPerm":await Permissions(v);return;
            case "jobs":case "pause":case "resume":case "cancel":case "reveal":Jobs(cmd,v);return;
            case "tasks":await Tasks();return;
            case "wall":case "wallReset":Wallpaper(cmd);return;
            case "zoom":if(a.View!=null)a.View.ZoomFactor=v=="0"?1:Math.Clamp(a.Zoom+(v=="+"?0.1:-0.1),0.3,4);return;
            case "qr":
                if(Addresses.Http(a.Url))Send(new{kind="qr",data=Convert.ToBase64String(PngByteQRCodeHelper.GetQRCode(a.Url,QRCodeGenerator.ECCLevel.M,6))});return;
            case "reader":
                if(c!=null)Send(new{kind="reader",title=a.Title,text=await TextOf(c)});return;
            case "fullShot":await FullShot(a);return;
            case "showShot":
                if(File.Exists(lastShot))Process.Start("explorer.exe","/select,\""+lastShot+"\"");
                return;
            case "print":c?.ShowPrintUI();return;
            case "pdf":case "shot":
                if(c==null)return;
                using(var dialog=new SaveFileDialog{FileName="Ayana-"+DateTime.Now.ToString("yyyyMMdd-HHmmss"),Filter=cmd=="shot"?"PNG|*.png":"PDF|*.pdf"}){
                    if(!ConfirmSave(dialog))return;
                    if(cmd=="shot"){using var file=File.Create(dialog.FileName);await c.CapturePreviewAsync(CoreWebView2CapturePreviewImageFormat.Png,file);}
                    else if(!await c.PrintToPdfAsync(dialog.FileName))throw new IOException("PDF");
                    Toast(T("Сохранено","Saved"),1);
                }return;
            case "pip":await ToggleMini(a);return;
            case "returnVideo":if(miniPage!=null&&m.Tabs.Contains(miniPage)){var videoPage=miniPage;SelectPage(videoPage);await ToggleMini(videoPage,true);}return;
            case "dev":c?.OpenDevToolsWindow();return;
            case "copy":if(v.Length>0){Clipboard.SetText(v);Toast(T("Скопировано","Copied"),1);}return;
            case "paste":Send(new{kind="paste",text=Short(Clipboard.GetText(),5000)});return;
            case "refresh":State(true);return;
            default:ui.Focus();Panel(cmd);return;
        }
        State(true);Dirty();
    }
    async Task Clear(bool exiting){
        SetShortsSide(false);StopMusic();StopTelegram();CloseNotices();
        ReturnShorts();
        foreach(var t in m.Tabs)t.Drop();
        translations.Clear();m.History.Clear();m.HistoryIcons.Clear();m.Searches.Clear();m.Closed.Clear();m.Visits=m.Blocked=0;m.Tabs=[new Page{Space=m.Space}];m.Active=m.Tabs[0].Id;split="";
        var p=await Profile();
        await p.ClearBrowsingDataAsync(CoreWebView2BrowsingDataKinds.AllSite|CoreWebView2BrowsingDataKinds.DiskCache|CoreWebView2BrowsingDataKinds.BrowsingHistory|CoreWebView2BrowsingDataKinds.DownloadHistory|CoreWebView2BrowsingDataKinds.Settings);
        if(!exiting)State(true);
    }
    void Wallpaper(string cmd=""){
        string path=Path.Combine(dir,"wall");
        if(cmd=="wall"){
            using var dlg=new OpenFileDialog{Filter="PNG, JPG, GIF, WebP|*.png;*.jpg;*.jpeg;*.gif;*.webp"};
            if(dlg.ShowDialog(this)!=DialogResult.OK)return;
            if(new FileInfo(dlg.FileName).Length>12*1024*1024)throw new IOException("Max 12 MB");
            var type=Path.GetExtension(dlg.FileName)[1..].ToLowerInvariant().Replace("jpg","jpeg");
            if(type is not ("png" or "webp" or "gif" or "jpeg"))return;
            var data="data:image/"+type+";base64,"+Convert.ToBase64String(File.ReadAllBytes(dlg.FileName));
            Program.Atomic(path,System.Text.Encoding.ASCII.GetBytes(data));
            m.Prefs["wallMode"]="custom";
        }
        if(cmd=="wallReset"&&File.Exists(path))File.Delete(path);
        if(cmd=="wallReset")m.Prefs["wallMode"]="auto";
        wallPath=File.Exists(path)?"image/"+Guid.NewGuid().ToString("N"):"";
        if(cmd!=""){State(true);Dirty();}
    }
    void RememberSearch(string value){
        var query=value.Trim();
        if(guest||m.On("noHistory")||!m.On("rememberSearch",true)||query.Length is 0 or >180||query.Contains("://"))return;
        m.Searches.RemoveAll(x=>x.Equals(query,StringComparison.OrdinalIgnoreCase));
        m.Searches.Insert(0,query);
        if(m.Searches.Count>150)m.Searches.RemoveRange(150,m.Searches.Count-150);
        Dirty();State(true);
    }
}

