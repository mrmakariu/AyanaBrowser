using Microsoft.Web.WebView2.Core;
using System.Net.Http;
using System.Security.Cryptography;

namespace Ayana;

internal sealed partial class Browser
{
    // Only the active top-level Web Store detail page can request the item it displays.
    // The pseudo-navigation is canceled locally. No web messages or host objects are enabled.
    const string InstallPath="https://ayana.invalid/install-extension/";
    const string StoreClick="""
        (()=>{
          if(window!==top||location.origin!=='https://chromewebstore.google.com')return
          window.addEventListener('click',event=>{
            if(!event.isTrusted||event.button!==0||event.ctrlKey||event.metaKey||event.altKey||event.shiftKey)return
            const match=location.pathname.match(/^\/detail\/(?:[^/]+\/)?([a-p]{32})\/?$/)
            if(!match)return
            const button=event.composedPath().find(node=>node.matches?.('button,[role="button"]'))
            if(!button||button.disabled||button.getAttribute('aria-disabled')==='true')return
            const label=/^(?:установить(?: в (?:google )?chrome)?|добавить в (?:google )?chrome|add to (?:google )?chrome|add to (?:microsoft )?edge|install(?: extension)?)$/i
            if(![button.innerText,button.getAttribute('aria-label')].some(s=>s&&label.test(s.trim().replace(/\s+/g,' '))))return
            event.preventDefault();event.stopImmediatePropagation()
            location.assign('https://ayana.invalid/install-extension/'+match[1])
          },true)
        })()
        """;
    string storeTarget="",storeStatus="";
    bool storeAdding;
    bool StoreIntent(Page page,CoreWebView2 core,CoreWebView2NavigationStartingEventArgs e){
        if(!e.Uri.StartsWith(InstallPath,StringComparison.Ordinal))return false;
        e.Cancel=true;
        var id=StorePackage.PageId(core.Source);
        if(guest||page!=Active||!StorePackage.ValidId(id)||e.Uri!=InstallPath+id)return true;
        if(e.IsUserInitiated)BeginInvoke(async()=>await InstallStore(id));
        else BeginInvoke(()=>Panel("extensions"));
        return true;
    }
    void StoreUpdate(string message){
        storeStatus=message;
        if(IsLive&&!closing)State();
    }
    static string ManagedFolder(string home,string id,string token){
        if(!StorePackage.ValidId(id)||!Guid.TryParseExact(token,"N",out _))throw new InvalidDataException();
        var root=Path.Combine(home,"Extensions");
        Directory.CreateDirectory(root);
        if((File.GetAttributes(root)&FileAttributes.ReparsePoint)!=0)throw new IOException();
        return Path.Combine(root,"Store-"+id+"-"+token);
    }
    void RemoveStoreFolder(string id,string token){
        if(!Guid.TryParseExact(token,"N",out _)||!StorePackage.ValidId(id))return;
        try{
            var path=ManagedFolder(dir,id,token);
            if(Directory.Exists(path)&&(File.GetAttributes(path)&FileAttributes.ReparsePoint)==0)Directory.Delete(path,true);
        }catch(IOException){}catch(UnauthorizedAccessException){}
    }
    string StoreConsent(string id,StorePackage.Details info){
        var items=new List<string>{
            Short(info.Name,170)+"  ·  "+info.Version,
            "Chrome Web Store\n"+id,
            T("Расширение может читать и менять данные сайтов. Устанавливайте только те расширения, которым доверяете.",
              "Extensions can read and modify site data. Only install extensions you trust.")
        };
        if(info.Sites.Length>0)items.Add(T("Сайты\n","Sites\n")+info.Sites);
        if(info.Permissions.Length>0)items.Add(T("Разрешения\n","Permissions\n")+info.Permissions);
        if(info.Optional.Length>0)items.Add(T("Дополнительные разрешения\n","Optional permissions\n")+info.Optional);
        return string.Join("\n\n",items);
    }
    async Task InstallStore(string id){
        if(guest||closing||!IsLive||sponsorRequest!=null||updating||!StorePackage.ValidId(id)||
            StorePackage.PageId(Active.Url)!=id)return;
        var source=Active;
        bool StillHere()=>IsLive&&!closing&&Active==source&&StorePackage.PageId(Active.Url)==id;
        using var request=new CancellationTokenSource(TimeSpan.FromSeconds(80));
        sponsorRequest=request;
        storeTarget=id;
        StoreUpdate(T("Проверяю установленные расширения…","Checking installed extensions…"));
        var cancel=request.Token;
        string token=Guid.NewGuid().ToString("N");
        bool keep=false,created=false;
        try{
            var profile=await Profile().WaitAsync(cancel);
            var installed=await profile.GetBrowserExtensionsAsync().WaitAsync(cancel);
            var current=installed.FirstOrDefault(x=>x.Id==id||id==SponsorId&&x.Id==m.Get("sponsorId"));
            if(!StillHere())return;
            cancel.ThrowIfCancellationRequested();
            if(current!=null){
                StoreUpdate(current.IsEnabled?T("Расширение уже установлено.","Already installed."):
                    T("Расширение выключено. Включите его в меню «Расширения».","Enable this extension in Extensions."));
                Panel("extensions");return;
            }
            StoreUpdate(T("Скачиваю из Chrome Web Store…","Downloading from Chrome Web Store…"));
            var runtime=CoreWebView2Environment.GetAvailableBrowserVersionString();
            var bytes=await StorePackage.Fetch(id,runtime,cancel);
            if(!StillHere())return;
            StoreUpdate(T("Проверяю подписи и разрешения…","Verifying signatures and permissions…"));
            var folder=ManagedFolder(dir,id,token);
            if(Directory.Exists(folder))throw new IOException();
            Directory.CreateDirectory(folder);created=true;
            var en=En;
            var info=await Task.Run(()=>StorePackage.Unpack(id,bytes,folder,en,cancel),cancel);
            cancel.ThrowIfCancellationRequested();
            if(!StillHere())return;
            request.CancelAfter(Timeout.InfiniteTimeSpan);
            StoreUpdate(T("Проверьте разрешения расширения.","Review extension permissions."));
            if(!Confirm(StoreConsent(id,info),T("Установить расширение?","Install extension?"),T("Установить","Install"))){
                StoreUpdate(T("Установка отменена.","Installation canceled."));return;
            }
            cancel.ThrowIfCancellationRequested();
            if(!StillHere())return;
            storeAdding=true;
            StoreUpdate(T("Устанавливаю расширение…","Adding extension…"));
            var add=profile.AddBrowserExtensionAsync(folder);
            // WebView2 has no cancellation for AddBrowserExtensionAsync. Preserve its files on timeout.
            try{current=await add.WaitAsync(TimeSpan.FromSeconds(35));}
            catch(TimeoutException){keep=true;throw;}
            if(current.Id!=id){
                await current.RemoveAsync();throw new InvalidDataException();
            }
            keep=true;
            m.Prefs["storeFolder."+id]=token;
            if(id==SponsorId)m.Prefs["sponsorId"]=id;
            Dirty();
            StoreUpdate(T("Установлено · ","Installed · ")+Short(info.Name,75)+T(". Обновите открытые страницы.",". Reload open pages."));
        }catch(OperationCanceledException){
            StoreUpdate(T("Загрузка отменена или истекло время ожидания.","Download canceled or timed out."));
        }catch(Exception e){
            if(Program.Test)Program.Report("Store check "+e.GetType().Name+" "+e.Message);
            StoreUpdate(e switch{
                HttpRequestException=>T("Магазин не вернул пакет. Проверьте сеть и доступность расширения.","Package unavailable. Check your connection and store listing."),
                InvalidDataException or CryptographicException or FormatException or System.Text.Json.JsonException=>
                    T("Пакет или подпись не прошли проверку. Установка отменена.","Package or signature verification failed. Installation stopped."),
                NotSupportedException=>T("Поддерживаются расширения Manifest V3 до 48 МБ. Темы и приложения не поддерживаются.","Only Manifest V3 extensions up to 48 MB are supported. Apps and themes are unsupported."),
                TimeoutException=>T("WebView2 не ответил вовремя. Проверьте список расширений.","WebView2 timed out. Check installed extensions."),
                IOException or UnauthorizedAccessException=>T("Не удалось сохранить файлы расширения.","Could not save extension files."),
                _=>T("WebView2 не смог загрузить это расширение. Некоторые функции Chrome недоступны.","WebView2 could not load this extension. Some Chrome features are unavailable.")
            });
        }finally{
            sponsorRequest=null;storeAdding=false;
            if(created&&!keep)RemoveStoreFolder(id,token);
            if(IsLive&&!closing){
                if(!StillHere()&&!keep)storeStatus="";
                State(true);if(storeStatus!="")Toast(storeStatus);
                try{await Extensions("extensions","").WaitAsync(TimeSpan.FromSeconds(5));}catch{}
            }
        }
    }
}
