using System.Diagnostics;
using System.Security.Cryptography;

namespace Ayana;

// Only a staged copy of the running executable may commit the replacement.
// The caller supplies a PID, never an arbitrary installation or launch path.
internal static class Updater
{
    const string Prefix=".ayana-update-";
    const string Helper="AyanaUpdater.exe";
    static string EventName(string id)=>@"Local\AyanaUpdate-"+id;
    static string Base=>Path.GetDirectoryName(Application.ExecutablePath)!;
    internal static string Stage(string id)=>Path.Combine(Base,Prefix+id);
    static bool Plain(string path)=>(File.GetAttributes(path)&FileAttributes.ReparsePoint)==0;
    internal static void Clean(string id){
        if(!Guid.TryParseExact(id,"N",out _))return;
        var path=Stage(id);
        try{
            if(!Directory.Exists(path)||!Plain(path))return;
            foreach(string name in new[]{"approved","payload.new","update.json",Helper}){
                string item=Path.Combine(path,name);
                if(File.Exists(item)&&Plain(item))File.Delete(item);
            }
            Directory.Delete(path,false);
        }catch(IOException){}catch(UnauthorizedAccessException){}
    }
    internal static async Task Start(string id,CancellationToken cancel){
        if(!Guid.TryParseExact(id,"N",out _))throw new InvalidDataException();
        var stage=Stage(id);
        var helper=Path.Combine(stage,Helper);
        await Task.Run(()=>File.Copy(Application.ExecutablePath,helper),cancel);
        using var ready=new EventWaitHandle(false,EventResetMode.ManualReset,EventName(id));
        using var proc=Process.Start(new ProcessStartInfo(helper){
            WorkingDirectory=stage,UseShellExecute=false,CreateNoWindow=true,
            ArgumentList={"--apply-update",Environment.ProcessId.ToString(),Program.Test?"test":"normal"}
        })??throw new IOException();
        for(int i=0;i<300;i++){
            if(ready.WaitOne(0))return;
            if(proc.HasExited)break;
            await Task.Delay(100,cancel);
        }
        throw new IOException("Updater unavailable");
    }
    static void Launch(string target,string id,bool test,bool rollback){
        var info=new ProcessStartInfo(target){UseShellExecute=false,WorkingDirectory=Path.GetDirectoryName(target)!};
        if(test)info.ArgumentList.Add("--selftest");
        else{
            info.ArgumentList.Add(rollback?"--update-failed":"--updated");
            info.ArgumentList.Add(id);
        }
        using var started=Process.Start(info)??throw new IOException();
    }
    internal static int Apply(int pid,bool test){
        var stage=new DirectoryInfo(Base);
        if(!stage.Name.StartsWith(Prefix,StringComparison.Ordinal)||Path.GetFileName(Application.ExecutablePath)!=Helper||
           !Guid.TryParseExact(stage.Name[Prefix.Length..],"N",out var guid)||!Plain(Base)||stage.Parent==null)return 2;
        string id=guid.ToString("N");
        var target=Path.Combine(stage.Parent.FullName,"AyanaBrowser.exe");
        var payload=Path.Combine(Base,"payload.new");
        var backup=Path.Combine(stage.Parent.FullName,"AyanaBrowser.previous");
        bool replaced=false,closed=false;
        try{
            using var parent=Process.GetProcessById(pid);
            if(!string.Equals(parent.MainModule?.FileName,target,StringComparison.OrdinalIgnoreCase)||!Plain(target)||!Plain(payload))return 3;
            if(File.Exists(backup)&&!Plain(backup))return 3;
            var release=Versions.Parse(File.ReadAllText(Path.Combine(Base,"update.json")));
            if(release.Number<=Versions.Current)return 4;
            release.VerifyFile(payload);
            if(FileVersionInfo.GetVersionInfo(payload).ProductVersion?.Split('+')[0]!=release.Version)return 5;
            using(var ready=EventWaitHandle.OpenExisting(EventName(id)))ready.Set();
            var approved=Path.Combine(Base,"approved");
            for(int i=0;!File.Exists(approved);i++){
                if(i==100||!File.Exists(payload))return 6;
                Thread.Sleep(100);
            }
            if(!parent.WaitForExit(90000)||!File.Exists(approved))return 6;
            closed=true;
            release.VerifyFile(payload);
            for(int i=0;;i++){
                try{File.Replace(payload,target,backup);replaced=true;break;}
                catch(IOException) when(i<24){Thread.Sleep(250);}
            }
            release.VerifyFile(target);
            Launch(target,id,test,false);
            return 0;
        }catch{
            if(closed){
                try{
                    if(replaced&&File.Exists(backup))File.Replace(backup,target,null);
                    Launch(target,id,test,true);
                }catch{if(!test)AyanaDialog.Info(null,"AyanaBrowser","Не удалось перезапустить браузер. Резервный файл сохранён рядом с программой.");}
            }
            return 7;
        }
    }
}

internal sealed partial class Browser
{
    bool checking,newer;
    string updateStatus="";
    int updatePercent=-1;
    CancellationTokenSource? updateStop;
    static bool updating;
    bool CanRestart()=>Program.Windows.Count==1&&!guest&&!closing&&IsLive&&Enabled&&!migrating&&!WaitingForOpera&&
        sponsorRequest==null&&!jobs.Values.Any(x=>x.State==Microsoft.Web.WebView2.Core.CoreWebView2DownloadState.InProgress);
    async Task Updates(bool auto){
        if(checking||updating||auto&&(guest||!m.On("updates",true)||Program.Test||
            long.TryParse(m.Get("checked"),out var stamp)&&Math.Abs((double)DateTime.UtcNow.Ticks-stamp)<TimeSpan.TicksPerDay))return;
        checking=true;
        using var source=new CancellationTokenSource();
        updateStop=source;
        var cancel=source.Token;
        string? id=null;
        bool restart=false;
        updateStatus=T("Проверяю GitHub…","Checking GitHub…");State();
        try{
            var info=await Versions.Get(cancel);
            if(!IsLive||closing)return;
            newer=info.Number>Versions.Current;
            m.Prefs["checked"]=DateTime.UtcNow.Ticks.ToString();Dirty();
            if(!newer){
                updateStatus=T("Установлена последняя версия ","Already up to date · ")+Versions.Current;return;
            }
            updateStatus=T("Доступна версия ","Update available · ")+info.Version;
            if(auto||updating)return;
            if(!CanRestart()){
                updateStatus=T("Закройте другие окна Ayana, завершите загрузки и импорт. Повторите в обычном профиле.","Finish downloads and imports, close other windows and retry in a normal profile.");return;
            }
            if(!Path.GetFileName(Application.ExecutablePath).Equals("AyanaBrowser.exe",StringComparison.OrdinalIgnoreCase)){
                updateStatus=T("Для обновления верните имя AyanaBrowser.exe.","Restore the name AyanaBrowser.exe to update.");return;
            }
            updating=true;
            id=Guid.NewGuid().ToString("N");
            var stage=Updater.Stage(id);
            Directory.CreateDirectory(stage);
            updateStatus=T("Загружаю ","Downloading ")+info.Version;updatePercent=0;State();
            var progress=new Progress<int>(p=>{
                if(!IsLive||updateStop!=source||source.IsCancellationRequested||updatePercent<0)return;
                updatePercent=p;Send(new{kind="updateProgress",percent=p});
            });
            await Versions.Download(info,stage,progress,cancel);
            cancel.ThrowIfCancellationRequested();
            updatePercent=-1;
            if(!CanRestart()){updateStatus=T("Обновление отложено. Завершите другие операции.","Update deferred. Finish other activity first.");return;}
            updateStatus=T("Перезапускаю AyanaBrowser…","Restarting AyanaBrowser…");State();
            m.Save(StateFile);
            await Updater.Start(id,cancel);
            cancel.ThrowIfCancellationRequested();
            if(!CanRestart())throw new IOException();
            using(File.Create(Path.Combine(stage,"approved"))){}
            Close();
            restart=closing;
        }catch(OperationCanceledException){
            updateStatus=source.IsCancellationRequested?T("Обновление отменено.","Update canceled."):T("Время ожидания истекло. Повторите попытку.","Request timed out. Retry.");
        }catch(Exception e){
            if(Program.Test)Program.Report("Update error "+e.GetType().Name+" "+e.Message);
            updateStatus=e switch{
                InvalidDataException or CryptographicException or FormatException or System.Text.Json.JsonException=>T("Проверка обновления не пройдена. Замена отменена.","Update verification failed. Installation stopped."),
                UnauthorizedAccessException=>T("Нет доступа к папке установки.","No write access to the application folder."),
                _=>T("Не удалось обновить приложение. Проверьте сеть и доступ к папке.","Update failed. Check connectivity and folder permissions.")
            };
        }finally{
            checking=false;updateStop=null;updatePercent=-1;
            if(id!=null){
                updating=false;
                if(!restart)Updater.Clean(id);
            }
            if(IsLive&&!closing){
                State();if((!auto||newer)&&!restart)Toast(updateStatus);
            }
        }
    }
}
