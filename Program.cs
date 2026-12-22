using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Diagnostics;
using System.Runtime.InteropServices;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;

namespace Ayana;

internal static class Program
{
    internal static readonly Stopwatch Watch = Stopwatch.StartNew();
    internal static string Root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"AyanaBrowser");
    internal static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    internal static readonly Dictionary<string,Browser> Windows = new();
    public static bool Test;
    internal static string? UpdatedId;
    internal static bool UpdateFailed;
    [STAThread]
    static void Main(string[] args)
    {
        Watch.Restart();
        ApplicationConfiguration.Initialize();
        Test = args is ["--selftest"];
        if(args is ["--apply-update",var pid,var mode]&&int.TryParse(pid,out int parent)&&mode is "normal" or "test"){
            Environment.ExitCode=Updater.Apply(parent,mode=="test");return;
        }
        if(args is [var restart,var token]&&restart is "--updated" or "--update-failed"&&Guid.TryParseExact(token,"N",out _)){
            UpdatedId=token;UpdateFailed=restart=="--update-failed";
        }
        if(args is ["--register"]){
            try{DefaultBrowser.Register();}catch{Environment.ExitCode=1;}
            return;
        }
        var link=DefaultBrowser.Url(args);
        if(Test) Root=Path.Combine(Path.GetTempPath(),"AyanaTest-"+Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Root);
        var pipe="Ayana-"+Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(Root)))+"-"+Process.GetCurrentProcess().SessionId;
        using var mutex = new Mutex(true,@"Local\"+pipe,out bool first);
        if(!first){
            if(link!=""&&!DefaultBrowser.Forward(pipe,link))AyanaDialog.Info(null,"Не удалось передать ссылку","Повторите попытку.");
            foreach(var p in Process.GetProcessesByName("AyanaBrowser"))
                if(p.Id!=Environment.ProcessId && p.MainWindowHandle!=IntPtr.Zero){
                    if(IsIconic(p.MainWindowHandle)) ShowWindow(p.MainWindowHandle,9);
                    SetForegroundWindow(p.MainWindowHandle); break;
                }
            return;
        }
        try{
            _ = CoreWebView2Environment.GetAvailableBrowserVersionString();
            var id=Profiles().FirstOrDefault()?.Id??"default";
            var last=Path.Combine(Root,"last");
            if(File.Exists(last) && Profiles().Any(p=>p.Id==File.ReadAllText(last))) id=File.ReadAllText(last);
            string? firstName=null;
            if(!Test&&!Profiles().Any()){
                using var welcome=new AyanaDialog(null,"Добро пожаловать в AyanaBrowser","Как назвать ваш первый профиль? Позже имя можно изменить в разделе «Профили».","Начать","Пропустить","Основной");
                if(welcome.Run(null)==DialogResult.OK)firstName=ProfileName(welcome.Value);
            }
            if(!Open(id,firstName))return;
            if(!Test){
                try{DefaultBrowser.Register();}catch{}
                if(link!="")Windows.Values.First().External(link);
                _=DefaultBrowser.Listen(pipe);
            }
            Application.Run();
        }catch(Exception e){Error(e);}
        if(Test) Cleanup(Root);
    }
    [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr handle);
    [DllImport("user32.dll")] static extern bool IsIconic(IntPtr handle);
    [DllImport("user32.dll")] static extern bool ShowWindow(IntPtr handle,int cmd);
    internal static void Error(Exception e){
        if(Test) Report("FAIL "+e);
        else AyanaDialog.Info(Form.ActiveForm,"Ошибка AyanaBrowser",e.Message);
    }
    internal static void Report(string line){
        File.AppendAllText(Path.Combine(AppContext.BaseDirectory,"selftest.log"),line+Environment.NewLine);
    }
    internal static void Cleanup(string path){
        if(!Path.GetFileName(path).StartsWith("guest-")&&!Path.GetFileName(path).StartsWith("AyanaTest-"))return;
        for(var i=0;i<20;i++)try{Directory.Delete(path,true);return;}catch{Thread.Sleep(250);}
    }
    internal static string? ProfileName(string value){
        value=value.Trim();
        return value.Length==0?null:value[..Math.Min(value.Length,32)];
    }
    internal record Identity(string Id,string Name,bool Locked);
    internal static IEnumerable<Identity> Profiles(){
        foreach(var path in Directory.EnumerateDirectories(Root)){
            var id=Path.GetFileName(path);
            if(id!="default"&&!Guid.TryParseExact(id,"N",out _)) continue;
            var name=Path.Combine(path,"name");
            if(File.Exists(name))yield return new(id,File.ReadAllText(name),File.Exists(Path.Combine(path,"gate")));
        }
    }
    internal static bool Open(string id,string? name=null,bool guest=false){
        if(Windows.TryGetValue(id,out var window)){
            if(window.WindowState==FormWindowState.Minimized) window.WindowState=FormWindowState.Normal;
            window.Activate();return true;
        }
        var dir=Path.Combine(Root,id);
        Directory.CreateDirectory(dir);
        var gate=Path.Combine(dir,"gate");
        if(File.Exists(gate)&&!Verify(gate)){
            if(Windows.Count==0)return Open("guest-"+Guid.NewGuid().ToString("N"),"Гость",true);
            return false;
        }
        var nf=Path.Combine(dir,"name");
        if(!File.Exists(nf)) File.WriteAllText(nf,name??"Основной");
        var b=new Browser(id,dir,File.ReadAllText(nf),guest);
        Track(id,b,dir,guest);
        b.Show();return true;
    }
    internal static void Track(string id,Browser b,string dir,bool guest){
        Windows.Add(id,b);
        b.FormClosed+=(_,_)=>{
            Windows.Remove(id);
            if(guest&&!Windows.Values.Any(x=>x.ProfileFolder==dir))new Thread(()=>Cleanup(dir)).Start();
            if(Windows.Count==0)Application.ExitThread();
        };
    }
    internal static string? Password(string title,Form? owner=null,Model? model=null){
        owner??=Form.ActiveForm;
        using var box=new AyanaDialog(owner,title,"","OK",model?.Get("lang")=="en"?"Cancel":"Отмена","",true,model:model);
        return box.Run(owner)==DialogResult.OK?box.Value:null;
    }
    internal static bool Verify(string path,Form? owner=null,Model? model=null){
        var pw=Password("Пароль профиля · Profile password",owner,model);

        if(pw==null)return false;
        var data=File.ReadAllBytes(path);
        if(data.Length==48 && CryptographicOperations.FixedTimeEquals(data[16..],Derive(pw,data[..16])))return true;
        AyanaDialog.Info(owner??Form.ActiveForm,"Неверный пароль","Incorrect password",model);return false;
    }
    internal static byte[] Derive(string pw,byte[] salt)=>Rfc2898DeriveBytes.Pbkdf2(pw,salt,600000,HashAlgorithmName.SHA256,32);
    internal static void Atomic(string path,byte[] bytes){
        File.WriteAllBytes(path+".tmp",bytes);File.Move(path+".tmp",path,true);
    }
}
internal record Link(string Title,string Url,string Date="");
internal sealed record HistoryIcon(string Png)
{
    [JsonIgnore] public string Path{get;}="image/"+Guid.NewGuid().ToString("N");
}
internal sealed record ClosedLink(string Title,string Url,string? Icon=null)
{
    [JsonIgnore] public string Path{get;}=Icon is {Length: <= 32768} && Icon.StartsWith("data:image/png;base64,iVBOR",StringComparison.Ordinal)
        ?"image/"+Guid.NewGuid().ToString("N"):"";
}
internal record Todo(string Text,bool Done);
internal sealed record DocumentNote(string Id,string Title,string Text);
internal sealed class Model
{
    internal Model WindowCopy(List<Page> pages){
        var copy=(Model)MemberwiseClone();copy.Tabs=pages;
        copy.Active=pages[0].Id;copy.Space=pages[0].Space;return copy;
    }
    public bool? HasExtensions{get;set;}
    public Dictionary<string,string> ExtensionFolders{get;set;}=new();
    public Dictionary<string,string> Prefs{get;set;}=new();
    public List<Link> Playlists{get;set;}=[];
    public Dictionary<string,string> MarkIcons{get;set;}=new();
    public List<Link> Marks{get;set;}=[];
    public List<string> Searches{get;set;}=[];
    public List<Link> History{get;set;}=[];
    public Dictionary<string,HistoryIcon> HistoryIcons{get;set;}=new();
    public List<ClosedLink> Closed{get;set;}=[];
    public List<Link> Quick{get;set;}=[new("YouTube","https://www.youtube.com/"),new("Telegram","https://web.telegram.org/"),new("GitHub","https://github.com/"),new("Reddit","https://www.reddit.com/"),new("Twitch","https://www.twitch.tv/"),new("Wikipedia","https://www.wikipedia.org/")];
    public Dictionary<string,string> QuickArt{get;set;}=new();
    public List<string> Spaces{get;set;}=["Личное"];
    public string Space{get;set;}="Личное";
    public List<DocumentNote> Documents{get;set;}=[];
    public List<Todo> Todos{get;set;}=[];
    sealed class SharedText{public string Value="";}
    readonly SharedText sharedNote=new();
    public string Note{get=>sharedNote.Value;set=>sharedNote.Value=value;}
    public List<Page> Tabs{get;set;}=[];
    public string Active{get;set;}="";
    public long Blocked{get;set;}
    public long Visits{get;set;}
    public string Get(string key,string alt="")=>Prefs.GetValueOrDefault(key,alt);
    public bool On(string k,bool value=false)=>Get(k,value?"1":"0")=="1";
    public int Num(string k,int value)=>int.TryParse(Get(k),out int n)?n:value;
    public static Model Read(string path){
        var json=ProtectedData.Unprotect(File.ReadAllBytes(path),null,DataProtectionScope.CurrentUser);
        try{return JsonSerializer.Deserialize<Model>(json,Program.Json)??throw new InvalidDataException();}
        finally{CryptographicOperations.ZeroMemory(json);}
    }
    public void Save(string path)=>SessionWriter.Save(this,path);
}
internal sealed class Page
{
    public string Id{get;set;}=Guid.NewGuid().ToString("N");
    public string Title{get;set;}="";
    public string Url{get;set;}="";
    public string Space{get;set;}="";
    public string Group{get;set;}="";
    public bool Pin{get;set;}
    public bool Muted{get;set;}
    public double Zoom{get;set;}=1;
    [JsonIgnore] public string ExtensionOwner="";
    [JsonIgnore] public bool Sleeping,Suspending,MediaHeld;
    [JsonIgnore] public string? MediaHook;
    public string? SavedIcon{
        get=>icon.Length is >0 and <=32768?icon:null;
        set{if(value is {Length: <=32768}&&value.StartsWith("data:image/png;base64,iVBOR",StringComparison.Ordinal))Icon=value;}
    }
    public bool Asleep=>Sleeping||View==null && Url!="" && Error=="" && !Busy;
    [JsonIgnore] public readonly HashSet<CoreWebView2Frame> Frames=[];
    [JsonIgnore] public WebView2? View;
    [JsonIgnore] public DateTime Used=DateTime.UtcNow;
    [JsonIgnore] public bool LoginForm,Busy,Playing,LowMemory;
    [JsonIgnore] public string Error="";
    string icon="";
    [JsonIgnore] public string Icon{
        get=>icon;
        set{
            if(icon==value)return;
            icon=value;IconPath=icon==""?"":"image/"+Guid.NewGuid().ToString("N");
        }
    }
    [JsonIgnore] public string IconPath{get;private set;}="";
    [JsonIgnore] public ulong NavigationId;
    [JsonIgnore] public int Blocked;
    [JsonIgnore] public bool HasSiteDocument,DownloadOnly;
    [JsonIgnore] readonly HashSet<string> navigationTargets=new(StringComparer.Ordinal);
    [JsonIgnore] string previousIcon="";
    [JsonIgnore] long downloadDeadline;
    [JsonIgnore] bool attachment;
    public bool DownloadStarted(string url,bool empty){
        if((!Busy&&Environment.TickCount64>downloadDeadline)||!navigationTargets.Contains(url.Split('#')[0]))return false;
        navigationTargets.Clear();
        attachment=true;DownloadOnly=empty;
        Busy=false;Error="";Icon=previousIcon;HasSiteDocument=!empty;
        if(empty){Url=Title=Icon="";}
        return true;
    }
    [JsonIgnore] public CancellationTokenSource? Translation;
    [JsonIgnore] public string TranslationInfo="",TranslationKey="",TranslationProvider="";
    [JsonIgnore] public bool TranslationShown,TranslationHidden,SwitchingTranslation;
    [JsonIgnore] public bool GoogleBlocked;
    void ResetDocument(){
        Translation?.Cancel();Translation=null;TranslationKey=TranslationInfo=TranslationProvider="";
        TranslationShown=TranslationHidden=SwitchingTranslation=false;GoogleBlocked=false;
    }
    public void StartNavigation(ulong navigationId,string request=""){
        if(navigationId!=NavigationId){
            previousIcon=Icon;
            navigationTargets.Clear();
        }
        // The download can refer to either end of a redirect chain.
        if(request!="")navigationTargets.Add(request.Split('#')[0]);
        downloadDeadline=0;
        attachment=DownloadOnly=false;
        ResetDocument();
        LoginForm=false;NavigationId=navigationId;
        HasSiteDocument=false;
        Busy=true;
        Error=Icon="";
    }
    public bool CompleteNavigation(ulong navigationId,bool success,int status,CoreWebView2WebErrorStatus reason){
        // A superseded request can finish after the next NavigationStarting.
        // It must not hide that newer document, change its spinner or record a visit.
        if(navigationId!=NavigationId||attachment)return false;
        Busy=false;
        Error="";
        if(!success&&status<400&&reason is CoreWebView2WebErrorStatus.OperationCanceled
            or CoreWebView2WebErrorStatus.ConnectionAborted or CoreWebView2WebErrorStatus.ConnectionReset or CoreWebView2WebErrorStatus.Disconnected)
            downloadDeadline=Environment.TickCount64+5000;
        else navigationTargets.Clear();
        if(success||reason is CoreWebView2WebErrorStatus.OperationCanceled
            or CoreWebView2WebErrorStatus.ValidAuthenticationCredentialsRequired
            or CoreWebView2WebErrorStatus.ValidProxyAuthenticationRequired
            ||reason.ToString().Contains("Certificate",StringComparison.Ordinal))return true;
        if(status>=400 && status<=599){
            // Preserve a site's own response (for instance a custom 404).
            if(!HasSiteDocument)Error="HTTP "+status;
        }else Error=reason.ToString();
        return true;
    }
    [JsonIgnore] public CoreWebView2? Core=>View?.CoreWebView2;
    public void Drop(){
        ResetDocument();
        MediaHook=null;MediaHeld=false;
        Frames.Clear();attachment=DownloadOnly=false;navigationTargets.Clear();previousIcon="";
        var v=View;View=null;v?.Dispose(); LoginForm=Sleeping=Suspending=Busy=Playing=LowMemory=HasSiteDocument=false;NavigationId=0;Icon="";
    }
}
internal static class Addresses
{
    internal static bool Http(string? u)=>Uri.TryCreate(u,UriKind.Absolute,out var uri) && (uri.Scheme=="http"||uri.Scheme=="https")&&uri.UserInfo.Length==0;
    internal static string Resolve(string raw,string search){
        string s=raw.Trim();
        if(s=="")return "";
        if(Http(s))return new Uri(s).AbsoluteUri;
        if(!s.Any(char.IsWhiteSpace)&&Uri.TryCreate("https://"+s,UriKind.Absolute,out var uri) &&
           (uri.Host.Contains('.')||uri.Host=="localhost"||uri.Host.Contains(':'))&&uri.UserInfo==""&&!s.Contains("://"))return uri.AbsoluteUri;
        return Search(s,search);
    }
    internal static string Search(string s,string search){
        if(!Http(search)||!search.Contains("{q}")) search="https://www.google.com/search?q={q}";
        return search.Replace("{q}",Uri.EscapeDataString(s));
    }
}
