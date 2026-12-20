using Microsoft.VisualBasic.FileIO;
using Microsoft.Web.WebView2.Core;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Globalization;
using System.Runtime.InteropServices;
namespace Ayana;

internal sealed partial class Browser
{
    record Login(string Site,string User,string Secret);
    string VaultPath=>Path.Combine(dir,"vault.bin");
    List<Login> ReadVault(){
        if(!File.Exists(VaultPath))return [];
        var raw=ProtectedData.Unprotect(File.ReadAllBytes(VaultPath),null,DataProtectionScope.CurrentUser);
        try{return JsonSerializer.Deserialize<List<Login>>(raw)??[];}
        finally{CryptographicOperations.ZeroMemory(raw);}
    }
    (int added,int skipped) ImportLogins(string path){
        using var csv=new TextFieldParser(path,Encoding.UTF8,true){HasFieldsEnclosedInQuotes=true,TrimWhiteSpace=false};
        csv.SetDelimiters(",");
        var header=csv.ReadFields()??throw new InvalidDataException();
        int Index(params string[] names)=>Array.FindIndex(header,h=>names.Contains(h.Trim().ToLowerInvariant()));
        int site=Index("url","origin","website"),user=Index("username","login"),secret=Index("password");
        if(Math.Min(site,Math.Min(user,secret))<0)throw new InvalidDataException();
        var rows=ReadVault();
        var known=rows.Select(x=>(x.Site,x.User)).ToHashSet();
        int added=0,skipped=0;
        while(!csv.EndOfData){
            string[]? fields;
            try{fields=csv.ReadFields();}catch(MalformedLineException){skipped++;continue;}
            if(fields==null||fields.Length<=Math.Max(site,Math.Max(user,secret))||!Addresses.Http(fields[site])||fields[secret].Length==0){skipped++;continue;}
            var origin=new Uri(fields[site]).GetLeftPart(UriPartial.Authority);
            if(!known.Add((origin,fields[user]))){skipped++;continue;}
            rows.Add(new(origin,fields[user],fields[secret]));added++;
        }
        if(added>0){
            var raw=JsonSerializer.SerializeToUtf8Bytes(rows);
            try{Program.Atomic(VaultPath,ProtectedData.Protect(raw,null,DataProtectionScope.CurrentUser));}
            finally{CryptographicOperations.ZeroMemory(raw);}
        }
        return (added,skipped);
    }
    [DllImport("user32.dll")]static extern uint GetClipboardSequenceNumber();
    void Vault(){
        if(guest)return;
        var rows=ReadVault();
        using var form=new Form{Text=T("Импортированные пароли","Imported passwords")+" · "+name,StartPosition=FormStartPosition.CenterParent,ClientSize=new Size(570,400),MinimizeBox=false,MaximizeBox=false};
        var search=new TextBox{Dock=DockStyle.Top,PlaceholderText=T("Поиск по сайту или логину","Find site or login")};
        var list=new ListBox{Dock=DockStyle.Fill};
        var copy=new Button{Dock=DockStyle.Bottom,Height=44,Text=T("Скопировать пароль на 30 секунд","Copy password for 30 seconds")};
        var data=new List<Login>();
        void Filter(){
            list.Items.Clear();
            data=rows.Where(x=>(x.Site+" "+x.User).Contains(search.Text,StringComparison.OrdinalIgnoreCase)).OrderBy(x=>x.Site).ToList();
            foreach(var x in data)list.Items.Add(x.Site+"    ·    "+x.User);
            copy.Enabled=false;
        }
        Filter();
        search.TextChanged+=(_,_)=>Filter();
        list.SelectedIndexChanged+=(_,_)=>copy.Enabled=list.SelectedIndex>=0;
        copy.Click+=(_,_)=>{
            if(list.SelectedIndex<0)return;
            try{
                Clipboard.SetText(data[list.SelectedIndex].Secret);
                var number=GetClipboardSequenceNumber();
                var timer=new System.Windows.Forms.Timer{Interval=30000};
                timer.Tick+=(_,_)=>{timer.Dispose();try{if(GetClipboardSequenceNumber()==number)Clipboard.Clear();}catch(ExternalException){}};
                timer.Start();form.Close();Toast(T("Пароль скопирован","Password copied"));
            }catch(ExternalException){MessageBox.Show(form,T("Буфер обмена занят.","Clipboard is busy."));}
        };
        form.Controls.AddRange([list,copy,search]);form.ShowDialog(this);
    }

    async Task<(int added,int skipped)> ImportCookies(string path){
        using var json=JsonDocument.Parse(await File.ReadAllTextAsync(path));
        var cookies=json.RootElement;
        if(cookies.ValueKind==JsonValueKind.Object)cookies=cookies.GetProperty("cookies");
        if(cookies.ValueKind!=JsonValueKind.Array)throw new InvalidDataException();
        var manager=(await Profile()).CookieManager;
        int added=0,skipped=0;
        foreach(var entry in cookies.EnumerateArray()){
            if((added+skipped)%100==99)await Task.Yield();
            if(!IsLive||closing)break;
            skipped++;
            if(entry.ValueKind!=JsonValueKind.Object)continue;
            string Get(string key,string alt="")=>entry.TryGetProperty(key,out var v)&&v.ValueKind!=JsonValueKind.Null?v.ToString():alt;
            bool Flag(string key,bool d=false)=>bool.TryParse(Get(key),out var value)?value:d;
            var domain=Get("domain").TrimStart('.');
            var hostOnly=Flag("hostOnly",!Get("domain").StartsWith('.'));
            var key=Get("name");var val=Get("value");var route=Get("path","/");
            bool secure=Flag("secure");
            if(Uri.CheckHostName(domain)==UriHostNameType.Unknown||(!hostOnly&&!domain.Contains('.'))||
               !route.StartsWith('/')||Get("partitionKey")!=""||Flag("partitioned")||!entry.TryGetProperty("value",out _)||
               key.Length==0||key.Contains('=')||key.Any(char.IsWhiteSpace)||(key+val+route).Any(c=>char.IsControl(c)||c==';')||
               key.StartsWith("__Host-")&&(!hostOnly||!secure||route!="/")||key.StartsWith("__Secure-")&&!secure)continue;
            try{
                var cookie=manager.CreateCookie(key,val,(hostOnly?"":".")+domain,route);
                cookie.IsSecure=secure;cookie.IsHttpOnly=Flag("httpOnly");
                var same=Get("sameSite").ToLowerInvariant();
                if((same=="none"||same=="no_restriction")&&!secure)continue;
                cookie.SameSite=same switch{
                    "strict"=>CoreWebView2CookieSameSiteKind.Strict,
                    "none" or "no_restriction"=>CoreWebView2CookieSameSiteKind.None,
                    _=>CoreWebView2CookieSameSiteKind.Lax
                };
                var expiry=Get("expirationDate",Get("expires"));
                if(!Flag("session")&&expiry!=""&&expiry!="-1"){
                    if(!double.TryParse(expiry,NumberStyles.Float,CultureInfo.InvariantCulture,out var seconds)||!double.IsFinite(seconds))continue;
                    var dt=DateTime.UnixEpoch.AddSeconds(seconds);
                    if(dt<=DateTime.UtcNow)continue;
                    cookie.Expires=dt;
                }
                manager.AddOrUpdateCookie(cookie);added++;skipped--;
            }catch(Exception e) when(e is ArgumentException or COMException or InvalidOperationException){}
        }
        return (added,skipped);
    }
    async Task SensitiveImport(bool passwords){
        if(guest||migrating)return;
        using var picker=new OpenFileDialog{Title=passwords?T("Выберите экспорт паролей","Select exported passwords"):T("Выберите экспорт cookies","Select exported cookies"),Filter=passwords?"CSV|*.csv":"JSON|*.json"};
        if(picker.ShowDialog(this)!=DialogResult.OK)return;
        if(!passwords&&!Confirm(T("Импортировать cookies из выбранного файла? Совпадающие cookies будут заменены. Используйте только свой экспорт.","Import cookies from this file? Matching cookies will be replaced. Use only your own export.")))return;
        migrating=true;
        try{
            if(new FileInfo(picker.FileName).Length>32_000_000)throw new InvalidDataException();
            var (added,skipped)=passwords?ImportLogins(picker.FileName):await ImportCookies(picker.FileName);
            string text=(passwords?T("Пароли","Passwords"):"Cookies")+T($" · добавлено {added}, пропущено {skipped}.",$" · imported {added}, skipped {skipped}.");
            Send(new{kind="fileResult",text});Toast(text);
        }catch(Exception){
            string text=T("Проверьте формат и размер файла (до 32 МБ).","Check the format and size of the file (32 MB max).");
            Send(new{kind="fileResult",text});Toast(text,3);
        }finally{migrating=false;}
    }
}
