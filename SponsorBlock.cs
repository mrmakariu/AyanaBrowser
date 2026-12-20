using System.IO.Compression;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.Web.WebView2.Core;
namespace Ayana;

internal sealed partial class Browser
{
    const string SponsorId="mnjggcdmjocbbbhaepdhchncahnbgone";
    const string SponsorUrl="https://github.com/ajayyy/SponsorBlock/releases/download/6.1.7/ChromeExtension.zip";
    const string SponsorHash="7C8E3DC8B5E560B480AE8EFDF28F4F1101FCE0CC32434562A336A89E4962EDA3";
    CancellationTokenSource? sponsorRequest;
    string sponsorStatus="";
    static bool IsSponsorPage(string address)=>Uri.TryCreate(address,UriKind.Absolute,out var uri)
        &&uri.Scheme=="https"&&uri.Host=="chromewebstore.google.com"&&uri.AbsolutePath.StartsWith("/detail/")
        &&uri.AbsolutePath.TrimEnd('/').EndsWith("/"+SponsorId,StringComparison.Ordinal);
    static void CheckPackage(byte[] bytes){
        if(Convert.ToHexString(SHA256.HashData(bytes))!=SponsorHash)throw new InvalidDataException();
    }
    static async Task<string> FetchSponsor(string dir,CancellationToken cancel){
        using var http=new HttpClient(new HttpClientHandler{MaxAutomaticRedirections=4,UseCookies=false}){
            MaxResponseContentBufferSize=16*1024*1024,Timeout=TimeSpan.FromSeconds(45)
        };
        http.DefaultRequestHeaders.UserAgent.ParseAdd("AyanaBrowser/"+Versions.Current);
        using var result=await http.GetAsync(SponsorUrl,cancel);
        result.EnsureSuccessStatusCode();
        var bytes=await result.Content.ReadAsByteArrayAsync(cancel);
        CheckPackage(bytes);
        using var archive=new ZipArchive(new MemoryStream(bytes),ZipArchiveMode.Read);
        if(archive.Entries.Count>6000||archive.Entries.Sum(x=>x.Length)>96_000_000)throw new InvalidDataException();
        using(var manifest=JsonDocument.Parse(archive.GetEntry("manifest.json")!.Open())){
            if(manifest.RootElement.GetProperty("manifest_version").GetInt32()!=3||
               manifest.RootElement.GetProperty("version").GetString()!="6.1.7")throw new InvalidDataException();
        }
        var target=Path.Combine(dir,"Extensions","SponsorBlock-6.1.7-"+Guid.NewGuid().ToString("N"));
        cancel.ThrowIfCancellationRequested();
        archive.ExtractToDirectory(target);
        return target;
    }
    async Task Sponsor(){
        if(guest||sponsorRequest!=null)return;
        if(!Program.Test&&!Confirm(T(
            "Установить SponsorBlock 6.1.7 из официального выпуска ajayyy/SponsorBlock на GitHub?\nРасширение может изменять страницы YouTube, обращаться к sponsor.ajay.app, запускать скрипты и хранить данные.",
            "Install SponsorBlock 6.1.7 from the official ajayyy/SponsorBlock GitHub release?\nIt can modify YouTube pages, access sponsor.ajay.app, run scripts and store data."),"SponsorBlock",T("Установить","Install")))return;
        using var token=new CancellationTokenSource(TimeSpan.FromSeconds(70));
        sponsorRequest=token;sponsorStatus=T("Проверяю установку…","Checking installation…");State();
        try{
            var profile=await Profile().WaitAsync(token.Token);
            var current=(await profile.GetBrowserExtensionsAsync().WaitAsync(token.Token)).FirstOrDefault(x=>x.Id==m.Get("sponsorId")||x.Id==SponsorId);
            if(current==null){
                sponsorStatus=T("Скачиваю и проверяю пакет…","Downloading and verifying…");State();
                var folder=await Task.Run(()=>FetchSponsor(dir,token.Token));
                token.Token.ThrowIfCancellationRequested();
                if(!IsLive||closing)return;
                sponsorStatus=T("Устанавливаю…","Installing…");State();
                // WebView2 keeps using this directory after installation.
                current=await profile.AddBrowserExtensionAsync(folder).WaitAsync(token.Token);
            }
            if(!current.IsEnabled)await current.EnableAsync(true).WaitAsync(token.Token);
            m.Prefs["sponsorId"]=current.Id;Dirty();
            sponsorStatus=T("SponsorBlock включён. Обновите вкладки YouTube.","SponsorBlock enabled. Reload YouTube tabs.");
        }catch(OperationCanceledException){
            sponsorStatus=T("Установка остановлена или истекло время ожидания. Проверьте список расширений.","Installation canceled or timed out. Check installed extensions.");
        }catch(InvalidDataException){
            sponsorStatus=T("Проверка пакета не пройдена. Установка отменена.","Package verification failed. Installation stopped.");
        }catch(Exception e){
            if(Program.Test)Program.Report("SponsorBlock "+e.GetType().Name+" "+e.Message);
            sponsorStatus=T("Не удалось установить. Проверьте доступ к GitHub и версию WebView2.","Install failed. Check GitHub access and WebView2 version.");
        }finally{
            sponsorRequest=null;
            if(IsLive&&!closing){
                State(true);Toast(sponsorStatus);
                try{await Extensions("extensions","").WaitAsync(TimeSpan.FromSeconds(5));}catch{}
            }
        }
    }
}
