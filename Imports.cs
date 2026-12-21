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
        var first=csv.PeekChars(8192)??throw new InvalidDataException();
        csv.SetDelimiters(first.Contains('\t')?"\t":first.Count(c=>c==';')>first.Count(c=>c==',')?";":",");
        var header=csv.ReadFields()??throw new InvalidDataException();
        int Index(params string[] names)=>Array.FindIndex(header,h=>names.Contains(h.Trim().ToLowerInvariant()));
        int site=Index("url","origin","website","сайт","адрес","веб-сайт","адрес сайта"),
            user=Index("username","login","user name","логин","имя пользователя"),secret=Index("password","пароль");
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
    HashSet<string>? loginSites;
    DateTime loginVersion;
    string LoginOrigin(Page page){
        if(guest||!m.On("autofill",true)||page.Busy||page.Error!=""||page.Core is not {} core||
           !Addresses.Http(page.Url)||!page.Url.StartsWith("https://",StringComparison.OrdinalIgnoreCase)||
           !Addresses.Http(core.Source))return "";
        var origin=new Uri(page.Url).GetLeftPart(UriPartial.Authority);
        return new Uri(core.Source).GetLeftPart(UriPartial.Authority)==origin?origin:"";
    }
    bool HasLogin(Page page){
        if(guest||!page.LoginForm||!m.On("autofill",true)||!File.Exists(VaultPath))return false;
        try{
            var version=File.GetLastWriteTimeUtc(VaultPath);
            if(loginSites==null||version!=loginVersion){
                loginSites=ReadVault().Select(o=>o.Site).ToHashSet();
                loginVersion=version;
            }
            return loginSites.Contains(LoginOrigin(page));
        }catch{return false;}
    }
    const string LoginFormScript="""
        const visible=x=>x&&!x.disabled&&!x.readOnly&&x.getClientRects().length&&getComputedStyle(x).visibility==='visible'&&getComputedStyle(x).opacity!=='0'
        const passwords=[...document.querySelectorAll('input[type=password]')].filter(visible)
        const pw=passwords.length===1&&passwords[0]
        if(!pw||pw.autocomplete.includes('new-password'))return false
        const form=pw.form
        if(form&&(new URL(form.action,location.href).origin!==site||form.method.toLowerCase()!=='post'))return false
        const fields=[...(form?form.elements:document.querySelectorAll('input'))].filter(x=>x instanceof HTMLInputElement&&visible(x)&&['text','email','tel'].includes(x.type)&&x.compareDocumentPosition(pw)&4)
        const user=fields.find(x=>x.autocomplete.includes('username')||x.type==='email'||/login|username|email/i.test(x.name))||fields.at(-1)
        """;
    async Task DetectLogin(Page page){
        if(!File.Exists(VaultPath)||LoginOrigin(page) is not {Length:>0} origin||page.Core is not {} core)return;
        var nav=page.NavigationId;
        try{
            foreach(int delay in new[]{150,1500,4000}){
                await Task.Delay(delay);
                if(!IsLive||page!=Active||page.Core!=core||page.NavigationId!=nav||LoginOrigin(page)!=origin)return;
                var found=await core.ExecuteScriptAsync("(()=>{const site=location.origin;\n"+LoginFormScript+"\nreturn true})()");
                if(found=="true"&&page.Core==core&&page.NavigationId==nav){page.LoginForm=true;State();return;}
            }
        }catch(Exception e) when(e is InvalidOperationException or System.Runtime.InteropServices.COMException){}
    }
    async Task<bool> FillLogin(Page page,Login entry){
        if(page!=Active||LoginOrigin(page)!=entry.Site||entry.Site==""||page.Core is not {} core)return false;
        var origin=JsonSerializer.Serialize(entry.Site);
        var apply="""
            if(pw.value||user?.value&&user.value!==account)return false
            function put(field,value){
                Object.getOwnPropertyDescriptor(HTMLInputElement.prototype,'value').set.call(field,value)
                for(const name of ['input','change'])field.dispatchEvent(new Event(name,{bubbles:true}))
            }
            if(user&&account)put(user,account)
            if(!pw.isConnected||pw.type!=='password'||location.origin!==site||pw.form!==form||!visible(pw))return false
            put(pw,secret)
            return true
            """;
        var script="((site,account,secret)=>{if(location.origin!==site||!isSecureContext||window!==top)return false;\n"+
            LoginFormScript+"\n"+apply+"\n})("+origin+","+JsonSerializer.Serialize(entry.User)+","+JsonSerializer.Serialize(entry.Secret)+")";
        return await core.ExecuteScriptAsync(script)=="true";
    }
    void Vault(bool current=false){
        if(guest)return;
        var page=Active;
        var origin=current?LoginOrigin(page):"";
        var rows=ReadVault();
        if(origin!=""&&rows.Any(x=>x.Site==origin))rows=rows.Where(x=>x.Site==origin).ToList();
        if(rows.Count==0){
            AyanaDialog.Info(this,T("Пока нет аккаунтов","No accounts yet"),T("Выберите «Импорт и экспорт» и загрузите файл паролей CSV из Opera GX.","Open Import and export and choose a password CSV from Opera GX."),m);
            Panel("sources");return;
        }
        var light=m.On("light");
        var background=light?Color.FromArgb(255,251,254):Color.FromArgb(31,29,39);
        var foreground=light?Color.FromArgb(42,31,47):Color.FromArgb(250,243,250);
        var field=light?Color.FromArgb(242,236,244):Color.FromArgb(22,20,29);
        var accent=light?Color.FromArgb(183,37,97):Color.FromArgb(255,146,185);
        var title=T("Мои аккаунты","My accounts")+"  ·  "+name;
        using var form=new Form{Text=title,StartPosition=FormStartPosition.CenterParent,FormBorderStyle=FormBorderStyle.None,
            BackColor=background,ForeColor=foreground,ShowInTaskbar=false,Padding=new Padding(20),Font=new Font("Segoe UI",10),
            ClientSize=new Size(650,458),AutoScaleMode=AutoScaleMode.Dpi,AutoScaleDimensions=new SizeF(96,96)};
        var header=new Label{Dock=DockStyle.Top,Text=title,UseMnemonic=false,Font=new Font("Segoe UI",14,FontStyle.Bold),Height=48,ForeColor=accent};
        var search=new TextBox{Dock=DockStyle.Top,PlaceholderText=T("Поиск по сайту или логину","Find site or login"),BackColor=field,ForeColor=foreground,BorderStyle=BorderStyle.FixedSingle};
        var gap=new Panel{Dock=DockStyle.Top,Height=12};
        var list=new ListBox{Dock=DockStyle.Fill,BackColor=field,ForeColor=foreground,BorderStyle=BorderStyle.None,IntegralHeight=false,HorizontalScrollbar=true};
        var actions=new FlowLayoutPanel{Dock=DockStyle.Bottom,Padding=new Padding(0,12,0,0),Height=68,FlowDirection=FlowDirection.LeftToRight,WrapContents=false};
        Button ActionButton(string caption,bool primary=false){
            var b=new Button{Text=caption,AutoSize=true,Height=38,Padding=new Padding(6,0,6,0),Cursor=Cursors.Hand,
                FlatStyle=FlatStyle.Flat,BackColor=primary?accent:field,ForeColor=primary?background:foreground};
            b.FlatAppearance.BorderSize=0;actions.Controls.Add(b);return b;
        }
        var fill=ActionButton(T("Заполнить","Fill"),true);
        fill.Visible=origin!=""&&rows.Any(x=>x.Site==origin);
        if(fill.Visible){header.Text=T("Вход · ","Sign in · ")+origin;actions.WrapContents=true;actions.Height=116;}
        var copy=ActionButton(T("Скопировать пароль","Copy password"),!fill.Visible);
        var login=ActionButton(T("Скопировать логин","Copy username"));
        var open=ActionButton(T("Открыть сайт","Open website"));
        var close=ActionButton(T("Закрыть","Close"));
        var status=new Label{Dock=DockStyle.Bottom,Height=34,TextAlign=ContentAlignment.MiddleLeft,ForeColor=foreground};
        var data=new List<Login>();
        void Selection(){
            copy.Enabled=open.Enabled=list.SelectedIndex>=0;
            fill.Enabled=list.SelectedIndex>=0&&data[list.SelectedIndex].Site==origin;
            login.Enabled=copy.Enabled&&data[list.SelectedIndex].User.Length>0;
        }
        void Filter(){
            list.BeginUpdate();list.Items.Clear();
            data=rows.Where(x=>(x.Site+" "+x.User).Contains(search.Text,StringComparison.OrdinalIgnoreCase)).OrderBy(x=>x.Site).ToList();
            foreach(var x in data)list.Items.Add(x.Site+"    ·    "+x.User);
            list.EndUpdate();
            if(data.Count==1)list.SelectedIndex=0;
            status.Text=T($"Найдено {data.Count} из {rows.Count}. Выберите аккаунт.",$"Found {data.Count} of {rows.Count}. Select an account.");
            Selection();
        }
        if(current&&Addresses.Http(Active.Url)){
            string site=new Uri(Active.Url).GetLeftPart(UriPartial.Authority);
            if(rows.Any(x=>x.Site==site))search.Text=site;
        }
        Filter();
        search.TextChanged+=(_,_)=>Filter();
        list.SelectedIndexChanged+=(_,_)=>Selection();
        void CopyField(bool password){
            if(list.SelectedIndex<0)return;
            try{
                var row=data[list.SelectedIndex];
                Clipboard.SetText(password?row.Secret:row.User);
                var number=GetClipboardSequenceNumber();
                var timer=new System.Windows.Forms.Timer{Interval=30000};
                timer.Tick+=(_,_)=>{timer.Dispose();try{if(GetClipboardSequenceNumber()==number)Clipboard.Clear();}catch(ExternalException){}};
                timer.Start();form.Close();Toast(T("Скопировано на 30 секунд","Copied for 30 seconds"));
            }catch(ExternalException){AyanaDialog.Info(form,"AyanaBrowser",T("Буфер обмена занят.","Clipboard is busy."),m);}
        }
        fill.Click+=async(_,_)=>{
            if(list.SelectedIndex<0)return;
            var entry=data[list.SelectedIndex];fill.Enabled=false;
            try{
                if(await FillLogin(page,entry)){form.Close();return;}
                status.Text=T("Нужна пустая форма входа на этом же HTTPS-сайте.","Use an empty login form on the same HTTPS site.");
            }catch{status.Text=T("Страница изменилась. Откройте форму ещё раз.","Page changed. Reopen the form.");}
            finally{if(!form.IsDisposed)Selection();}
        };
        login.Click+=(_,_)=>CopyField(false);copy.Click+=(_,_)=>CopyField(true);
        open.Click+=(_,_)=>{if(list.SelectedIndex>=0){var site=data[list.SelectedIndex].Site;form.Close();New(site);}};
        close.Click+=(_,_)=>form.Close();close.DialogResult=DialogResult.Cancel;form.CancelButton=close;
        form.Controls.AddRange([list,gap,search,header,status,actions]);form.Shown+=(_,_)=>search.Focus();form.ShowDialog(this);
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
            var host=Get("domain",Get("host"));
            var domain=host.TrimStart('.');
            var hostOnly=Flag("hostOnly",!host.StartsWith('.'));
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
                var expiry=Get("expirationDate",Get("expires",Get("expiration")));
                if(!Flag("session")&&expiry!=""&&expiry!="-1"){
                    if(!double.TryParse(expiry,NumberStyles.Float,CultureInfo.InvariantCulture,out var seconds)||!double.IsFinite(seconds))continue;
                    if(seconds>=1_000_000_000_000)seconds/=1000;
                    var dt=DateTime.UnixEpoch.AddSeconds(seconds);
                    if(dt<=DateTime.UtcNow)continue;
                    cookie.Expires=dt;
                }
                manager.AddOrUpdateCookie(cookie);added++;skipped--;
            }catch(Exception e) when(e is ArgumentException or COMException or InvalidOperationException){}
        }
        return (added,skipped);
    }
}
