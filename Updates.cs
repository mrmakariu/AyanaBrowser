using System.Diagnostics;
using System.Net.Http;
using System.Text.Json;
namespace Ayana;

internal static class Versions
{
    internal const string Repo="https://github.com/mrmakariu/AyanaBrowser";
    internal const string Download=Repo+"/tree/downloads";
    internal static readonly Version Current=new(typeof(Program).Assembly.GetName().Version!.ToString(3));
    internal static Version? Latest(IEnumerable<string> names)=>names.Where(x=>x.StartsWith('v')&&x.Count(c=>c=='.')==2)
        .Select(x=>Version.TryParse(x.AsSpan(1),out var v)?v:null).Max();
    internal static async Task<Version?> Check(){
        using var limit=new CancellationTokenSource(TimeSpan.FromSeconds(24));
        var git=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),@"Git\cmd\git.exe");
        if(File.Exists(git)){
            var args=new ProcessStartInfo(git){
                UseShellExecute=false,CreateNoWindow=true,WorkingDirectory=Environment.SystemDirectory,
                RedirectStandardOutput=true,RedirectStandardError=true,
                ArgumentList={"ls-remote","--tags","--refs",Repo+".git","refs/tags/v*"}
            };
            args.Environment["GIT_TERMINAL_PROMPT"]="0";
            args.Environment["GCM_INTERACTIVE"]="Never";
            args.Environment["GIT_ASKPASS"]="";
            using var proc=Process.Start(args)!;
            try{
                var refs=proc.StandardOutput.ReadToEndAsync(limit.Token);
                var errors=proc.StandardError.ReadToEndAsync(limit.Token);
                await proc.WaitForExitAsync(limit.Token);
                await errors;
                var text=await refs;
                if(proc.ExitCode==0)return Latest(text.Split('\n').Select(x=>x.Split('/').Last().Trim()));
            }finally{if(!proc.HasExited)proc.Kill(true);}
        }
        // Public repositories also work on machines without Git.
        using var http=new HttpClient();
        http.DefaultRequestHeaders.UserAgent.ParseAdd("AyanaBrowser/"+Current);
        using var json=JsonDocument.Parse(await http.GetStringAsync("https://api.github.com/repos/mrmakariu/AyanaBrowser/tags?per_page=100",limit.Token));
        return Latest(json.RootElement.EnumerateArray().Select(x=>x.GetProperty("name").GetString()??""));
    }
}
internal sealed partial class Browser
{
    bool checking;
    string updateStatus="";
    bool newer;
    async Task Updates(bool auto){
        if(checking||auto&&(guest||!m.On("updates",true)||Program.Test||
            long.TryParse(m.Get("checked"),out var stamp)&&Math.Abs((double)DateTime.UtcNow.Ticks-stamp)<TimeSpan.TicksPerDay))return;
        checking=true;
        updateStatus=T("Проверяю GitHub…","Checking GitHub…");State();
        try{
            var latest=await Versions.Check();
            newer=latest!=null&&latest>Versions.Current;
            updateStatus=latest==null?T("На GitHub ещё нет версий.","No versions on GitHub yet."):
                newer?T("Доступна версия ","Update available ")+latest:T("Установлена актуальная версия ","Up to date · ")+Versions.Current;
        }catch{
            updateStatus=T("Нет доступа к версиям. Для закрытого репозитория войдите в Git для Windows с доступом к AyanaBrowser.","Cannot check versions. For private repositories, sign into Git for Windows with repository access.");
        }finally{
            checking=false;
            if(IsLive){
                m.Prefs["checked"]=DateTime.UtcNow.Ticks.ToString();Dirty();State();
                if(!auto||newer)Toast(updateStatus);
            }
        }
    }
}
