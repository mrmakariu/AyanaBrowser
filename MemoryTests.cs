using System.Diagnostics;
namespace Ayana;

internal sealed partial class Browser
{
    async Task TestSessionUpdates(){
        var shell=ui.CoreWebView2;
        var path=Path.Combine(dir,"benchmark.ayana");
        var sample=new Model{Note="Яна — тест 🐇",Tabs=[new Page{Title="Profile test"}]};
        var picture=Convert.ToBase64String(new byte[600000]);
        sample.QuickArt[FixtureUrl]=picture;
        sample.Save(path);
        var disk=System.Security.Cryptography.ProtectedData.Unprotect(File.ReadAllBytes(path),null,System.Security.Cryptography.DataProtectionScope.CurrentUser);
        Check(disk.SequenceEqual(System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(sample,Program.Json)),
            "Large encrypted session has the same JSON as the previous writer");
        sample.Note="updated";sample.QuickArt.Clear();sample.Save(path);
        var reread=Model.Read(path);
        Check(reread.Note==sample.Note&&reread.QuickArt.Count==0&&reread.Tabs.Single().Title=="Profile test",
            "A smaller subsequent snapshot has no stale image data");
        File.Delete(path);
        m.Marks.Add(new Link("A",FixtureUrl+"m"));
        m.History.Insert(0,new Link("A",FixtureUrl+"h"));
        State(true);await Task.Delay(180);
        await shell.ExecuteScriptAsync("window.testLists=[D.marks,D.history]");
        State(true);await Task.Delay(180);
        Check(await shell.ExecuteScriptAsync("testLists[0]===D.marks&&testLists[1]===D.history")=="true",
            "Unchanged bookmarks and history stay in the shell");
        m.Marks[^1]=m.Marks[^1] with {Title="B"};
        m.History[0]=m.History[0] with {Title="B"};
        State(true);await Task.Delay(180);
        Check(await shell.ExecuteScriptAsync("D.marks.at(-1).title==='B'&&D.history[0].title==='B'")=="true",
            "Editing a row without changing its list length refreshes the UI");
        m.Marks.RemoveAt(m.Marks.Count-1);m.History.RemoveAt(0);State(true);
        await shell.ExecuteScriptAsync("delete window.testLists");
    }
    // Opt-in comparison. Only reached from --selftest, in a disposable profile.
    async Task MeasureSession(){
        var shell=ui.CoreWebView2;
        async Task Record(string label){
            await Task.Delay(2600);
            long commit=0,ws=0;
            var ids=Pids();
            foreach(var id in ids){
                try{
                    using var p=Process.GetProcessById(id);
                    commit+=p.PrivateMemorySize64;ws+=p.WorkingSet64;
                }catch(ArgumentException){}
            }
            Program.Report($"RAM {label} {commit>>20} {ws>>20} {GC.GetTotalMemory(false)>>20} {GC.GetTotalAllocatedBytes()>>20} {string.Join(',',ids)}");
            await Task.Delay(4100);
        }
        m.Prefs["wallMode"]="winter-day";
        State(true);
        var home=Active;
        if(Environment.GetEnvironmentVariable("AYANA_FILM_TRACE")=="1"){
            var baseline=Stopwatch.StartNew();
            double cpu=0;bool initial=true;
            async Task Trace(){
                double total=0;
                var rows=(await Engine()).GetProcessInfos().Select(info=>{
                    try{
                        using var p=Process.GetProcessById(info.ProcessId);
                        total+=p.TotalProcessorTime.TotalSeconds;
                        return $"{info.Kind}={p.PrivateMemorySize64>>20}";
                    }catch(ArgumentException){return "";}
                }).ToArray();
                var state=await shell.ExecuteScriptAsync("({film:$('#hero').dataset.film,canvas:!!$('#hero > canvas'),menu:!!$('#menuScene > canvas'),frame:gifPlayback.position()})");
                double load=(total-cpu)*100/Environment.ProcessorCount/baseline.Elapsed.TotalSeconds;
                var percent=initial?"startup":load.ToString("F2");
                Program.Report($"TRACE {string.Join(' ',rows)} cpu={percent} {state}");
                initial=false;cpu=total;baseline.Restart();
            }
            for(int i=0;i<5;i++){await Task.Delay(2500);await Trace();}
            await shell.ExecuteScriptAsync("show('menu')");
            await Task.Delay(2300);await Trace();
            await shell.ExecuteScriptAsync("show()");
            if(Environment.GetEnvironmentVariable("AYANA_CHANGE_ART")=="1"){
                await shell.ExecuteScriptAsync("D.prefs.wallMode='auto'");
                for(int i=0;i<16;i++){
                    await shell.ExecuteScriptAsync($"clock(new Date(2026,{3*(i/4)},1,{new[]{8,14,19,23}[i%4]},15))");
                    await Task.Delay(280);
                }
                await Task.Delay(2500);await Trace();
            }
            New(FixtureUrl+"p0");
            for(int i=0;i<2;i++){await Task.Delay(2300);await Trace();}
            return;
        }
        await Record("home");
        for(int i=1;i<=5;i++){
            New(FixtureUrl+"p"+i);
            await Until(()=>Active.Core!=null&&!Active.Busy&&Active.Title=="Ayana web test",20000);
            await Task.Delay(350);
        }
        var sites=m.Tabs.Where(p=>p!=home).ToArray();
        var cores=sites.Select(p=>p.Core).ToArray();
        await Record("pages");
        // Synthetic profile resembling an imported Speed Dial and browsing history.
        // Never read or log the normal browser profile.
        var random=new Random(42);
        for(int i=0;i<28;i++){
            var bytes=new byte[60000];random.NextBytes(bytes);
            m.QuickArt[FixtureUrl+"image"+i]=Convert.ToBase64String(bytes);
        }
        for(int i=0;i<850;i++)m.History.Add(new("Local test "+i,FixtureUrl+"link"+i,"2026-01-01"));
        for(int i=0;i<15;i++){
            SelectPage(sites[i%sites.Length]);
            m.Visits++;Save();State(true);
            await Task.Delay(310);
        }
        Check(cores.SequenceEqual(sites.Select(t=>t.Core))&&sites.All(t=>!t.Asleep),"All five original documents remain loaded and awake");
        await Record("switch");
        SelectPage(home);
        foreach(var page in sites)Remove(page);
        await Record("closed");
        Check(await shell.ExecuteScriptAsync("!document.querySelector('#home').hidden")=="true","Home is visible again");
    }
}
