namespace Ayana;

internal sealed partial class Browser
{
    bool wizardVisible;
    Source? candidatesSource;
    CancellationTokenSource? handoffStop;
    bool WaitingForOpera=>handoffStop!=null;
    void HandoffStatus(string text,bool waiting){
        if(IsLive&&!closing)Send(new{kind="handoff",text,waiting});
    }
    void CancelHandoff(){
        var stop=handoffStop;
        handoffStop=null;
        if(stop!=null){
            stop.Cancel();
            HandoffStatus(T("Ожидание остановлено.","Stopped waiting."),false);
        }
    }
    List<string> SearchFolders(Source? source)=>Program.Test?
        [Path.Combine(dir,"ExportSamples")]:ExportFinder.Folders(source);
    List<string> HandoffFolders(Source source){
        var items=SearchFolders(source);
        if(chosenExports is string path&&ExportFinder.LocalFolder(path)&&!items.Contains(path,StringComparer.OrdinalIgnoreCase))items.Add(path);
        return items;
    }

    async Task BeginOperaHandoff(int index){
        if(guest||!wizardVisible||migrating||WaitingForOpera||index<0||index>=sources.Count)return;
        var source=sources[index];
        if(!source.Name.StartsWith("Opera GX · ",StringComparison.Ordinal)||(!Program.Test&&ExportFinder.OperaExe()==null)){
            HandoffStatus(T("Opera GX не найдена. Выберите экспорт вручную.","Opera GX was not found. Choose an export manually."),false);return;
        }
        using var cancel=new CancellationTokenSource(TimeSpan.FromMinutes(3));
        handoffStop=cancel;
        var watch=new List<FileSystemWatcher>();
        bool Valid()=>handoffStop==cancel&&!cancel.IsCancellationRequested&&IsLive&&!closing&&wizardVisible;
        HandoffStatus(T("Готовлю перенос паролей…","Preparing password transfer…"),true);
        try{
            var folders=await Task.Run(()=>HandoffFolders(source));
            var before=await Task.Run(()=>ExportFinder.Find(folders).Where(x=>x.Passwords)
                .Select(x=>(x.Path,x.Bytes,x.Modified)).ToHashSet());
            if(!Valid())return;
            int changed=0;
            foreach(string path in folders){
                try{
                    var observer=new FileSystemWatcher(path,"*.csv"){
                        IncludeSubdirectories=false,NotifyFilter=NotifyFilters.LastWrite|NotifyFilters.Size|NotifyFilters.FileName};
                    watch.Add(observer);
                    observer.Created+=(_,_)=>Interlocked.Exchange(ref changed,1);
                    observer.Renamed+=(_,_)=>Interlocked.Exchange(ref changed,1);
                    observer.Changed+=(_,_)=>Interlocked.Exchange(ref changed,1);
                    observer.EnableRaisingEvents=true;
                }catch(Exception e) when(e is IOException or ArgumentException or UnauthorizedAccessException){}
            }
            OpenOpera();
            HandoffStatus(T("Жду экспорт Opera GX. Подтвердите «Скачать файл» в Opera. Ayana сама найдёт сохранённый CSV.",
                "Waiting for Opera GX. Confirm Download file in Opera. Ayana will detect the saved CSV."),true);
            int ticks=0;
            while(Valid()){
                await Task.Delay(550,cancel.Token);
                if(!Valid())return;
                if(!Program.Test&&(!FocusedOrActive()||!Enabled))continue;
                // Recheck the selected profile's save directory on return, even after a missed file event.
                if(Interlocked.Exchange(ref changed,0)==0&&ticks++%6!=0)continue;
                var incoming=await Task.Run(()=>ExportFinder.Find(HandoffFolders(source))
                    .Where(x=>x.Passwords&&!before.Contains((x.Path,x.Bytes,x.Modified))&&
                        ExportFinder.BelongsTo(x,source)).ToList());
                if(!Valid())return;
                if(incoming.Count==0)continue;
                if(incoming.Count!=1){
                    HandoffStatus(T("Найдено несколько экспортов. Выберите нужный в списке.","Multiple exports found. Choose one from the list."),false);
                    await FindExports(index.ToString());return;
                }
                var item=incoming[0];
                await Task.Delay(600,cancel.Token);
                if(!Valid())return;
                if(!ExportFinder.Unchanged(item)||(!Program.Test&&!FocusedOrActive())){changed=1;continue;}
                var results=new List<string>();
                migrating=true;
                bool ok;
                try{ok=await ImportSelected([item],results);}
                finally{migrating=false;}
                if(!Valid())return;
                HandoffStatus("",false);
                ImportStatus(string.Join("\n",results),!ok);
                State(true);
                await FindExports(index.ToString());
                return;
            }
        }catch(OperationCanceledException){}
        catch(Exception e){
            if(Program.Test)Program.Report("FAIL migration handoff "+e.GetType().Name);
            if(Valid())HandoffStatus(T("Не удалось открыть Opera GX. Доступен выбор файла.","Could not open Opera GX. Choose a file instead."),false);
        }finally{
            foreach(var observer in watch)observer.Dispose();
            if(handoffStop==cancel){
                handoffStop=null;
                if(cancel.IsCancellationRequested)HandoffStatus(T("Время ожидания истекло. Повторите поиск.","Timed out. Scan again."),false);
            }
        }
    }

    async Task<bool> ImportSelected(List<ExportCandidate> files,List<string> result){
        if(guest||files.Count==0)return false;
        var names=string.Join("\n\n",files.Select(f=>(f.Passwords?T("Пароли","Passwords"):"Cookies")+" · "+f.Path));
        string why=T("Пароли будут доступны в «Моих аккаунтах». Повторяющиеся записи пропускаются.",
            "Find imported logins in My accounts. Duplicates are skipped.");
        if(!files.Any(x=>x.Passwords))why="";
        if(files.Any(x=>!x.Passwords))why+=T("\nСовпадающие cookies будут заменены. Используйте только свой экспорт.",
            "\nMatching cookies will be replaced. Use only your own export.");
        if(!Confirm(names+"\n\n"+why.Trim(),T("Перенести данные входа?","Import sign-in data?"),T("Перенести","Import"))){
            result.Add(T("Перенос данных входа отменён.","Sign-in import canceled."));return false;
        }
        bool success=true;
        foreach(var file in files){
            var label=file.Passwords?T("Пароли и аккаунты","Passwords and accounts"):"Cookies";
            if(!IsLive||closing)return false;
            if(!ExportFinder.Unchanged(file)){
                success=false;
                result.Add(label+T(" — файл изменился. Найдите его заново."," — file changed. Scan again."));continue;
            }
            try{
                var (added,skipped)=file.Passwords?ImportLogins(file.Path):await ImportCookies(file.Path);
                result.Add(label+T($" — добавлено {added}, пропущено {skipped}.",$" — imported {added}, skipped {skipped}."));
            }catch(Exception){
                success=false;result.Add(label+T(" — не удалось прочитать экспорт."," — cannot read this export."));
            }
        }
        if(success)result.Add(T("После переноса уберите файлы экспорта в защищённое место.","Store exported files securely after import."));
        return success;
    }
}
