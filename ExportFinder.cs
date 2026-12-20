using Microsoft.Win32;
using System.Diagnostics;
using System.Text.Json;

namespace Ayana;

// Discovery only looks at file names and metadata. Opening a file requires an explicit selection.
internal sealed record ExportCandidate(string Id,string Path,bool Passwords,long Bytes,DateTime Modified);
internal static class ExportFinder
{
    internal static bool LocalFolder(string? path){
        if(string.IsNullOrWhiteSpace(path)||!Path.IsPathFullyQualified(path)||!Path.IsPathRooted(path)||
           path.StartsWith('\\')||path.StartsWith('/')||path.Length<=3||!char.IsAsciiLetter(path[0])||path[1]!=':')return false;
        try{
            var full=Path.GetFullPath(path);
            if(Path.TrimEndingDirectorySeparator(full).Length<=3)return false;
            var drive=new DriveInfo(Path.GetPathRoot(full)!);
            if(drive.DriveType!=DriveType.Fixed)return false;
            var folder=new DirectoryInfo(full);
            for(var parent=folder;parent!=null;parent=parent.Parent)
                if(!parent.Exists||(parent.Attributes&FileAttributes.ReparsePoint)!=0)return false;
            return true;
        }catch{return false;}
    }
    internal static string Downloads(){
        try{
            using var k=Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Explorer\User Shell Folders");
            if(k?.GetValue("{374DE290-123F-4565-9164-39C4925E467B}") is string downloads&&LocalFolder(downloads))return downloads;
        }catch{}
        return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),"Downloads");
    }
    internal static List<string> Folders(Source? source){
        var paths=new List<string>();
        void Add(string? path){
            if(path!=null&&LocalFolder(path)){
                var clean=Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
                if(!paths.Contains(clean,StringComparer.OrdinalIgnoreCase))paths.Add(clean);
            }
        }
        Add(Downloads());
        Add(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory));
        Add(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments));
        if(source is {Firefox:false}){
            try{
                var prefs=new FileInfo(Path.Combine(source.Path,"Preferences"));
                if(prefs.Exists&&prefs.Length<16_000_000){
                    using var data=JsonDocument.Parse(File.ReadAllText(prefs.FullName),new(){MaxDepth=256});
                    foreach(var key in new[]{"download","savefile"})
                        if(data.RootElement.TryGetProperty(key,out var group)&&group.TryGetProperty("default_directory",out var path))
                            Add(path.GetString());
                }
            }catch(Exception e) when(e is IOException or UnauthorizedAccessException or JsonException or InvalidOperationException){}
        }
        return paths;
    }
    internal static List<ExportCandidate> Find(IEnumerable<string> folders,string? chosen=null){
        var found=new List<ExportCandidate>();
        foreach(var folder in folders.Distinct(StringComparer.OrdinalIgnoreCase)){
            if(!LocalFolder(folder))continue;
            try{
                bool explicitFolder=string.Equals(folder,chosen,StringComparison.OrdinalIgnoreCase);
                var options=new EnumerationOptions{IgnoreInaccessible=true,RecurseSubdirectories=false,
                    AttributesToSkip=FileAttributes.Directory|FileAttributes.ReparsePoint|FileAttributes.System|FileAttributes.Hidden|FileAttributes.Offline};
                foreach(var f in new DirectoryInfo(folder).EnumerateFiles("*",options)){
                    var name=f.Name.ToLowerInvariant();
                    if(f.Length<=0||f.Length>32_000_000||name.Any(c=>char.GetUnicodeCategory(c)==System.Globalization.UnicodeCategory.Format))continue;
                    bool passwords=f.Extension.Equals(".csv",StringComparison.OrdinalIgnoreCase)&&
                        (explicitFolder||new[]{"password","парол","login","логин","account","аккаунт","opera gx","opera_gx","opera-gx","operagx","опера gx","учётные данные","учетные данные"}.Any(name.Contains));
                    bool cookies=f.Extension.Equals(".json",StringComparison.OrdinalIgnoreCase)&&
                        (explicitFolder||new[]{"cookie","куки","кука","куков"}.Any(name.Contains));
                    if(passwords||cookies)found.Add(new(Guid.NewGuid().ToString("N"),f.FullName,passwords,f.Length,f.LastWriteTimeUtc));
                }
            }catch(Exception e) when(e is IOException or UnauthorizedAccessException){}
        }
        return found.OrderByDescending(x=>x.Modified).ToList();
    }
    internal static bool Unchanged(ExportCandidate item){
        try{
            var f=new FileInfo(item.Path);
            return LocalFolder(f.DirectoryName)&&f.Exists&&(f.Attributes&(FileAttributes.ReparsePoint|FileAttributes.Offline))==0&&
                   f.Length==item.Bytes&&f.LastWriteTimeUtc==item.Modified;
        }catch{return false;}
    }
    internal static bool BelongsTo(ExportCandidate file,Source source){
        var name=Path.GetFileNameWithoutExtension(file.Path).ToLowerInvariant();
        var known=new[]{"opera","chrome","edge","firefox","brave","vivaldi","chromium","yandex"};
        var parts=System.Text.RegularExpressions.Regex.Split(name,@"[^\p{L}\p{N}]+");
        var brand=known.FirstOrDefault(b=>parts.Contains(b));
        if(parts.Contains("operagx")||parts.Contains("опера"))brand="opera";
        return brand==null||source.Name.StartsWith(brand,StringComparison.OrdinalIgnoreCase)||
            brand=="yandex"&&source.Name.StartsWith("Яндекс");
    }
    internal static string? OperaExe(){
        foreach(var (location,folder) in new[]{
            (Environment.SpecialFolder.LocalApplicationData,@"Programs\Opera GX"),
            (Environment.SpecialFolder.ProgramFiles,"Opera GX"),
            (Environment.SpecialFolder.ProgramFilesX86,"Opera GX")}){
            var root=Environment.GetFolderPath(location);
            if(root.Length==0)continue;
            var exe=Path.Combine(root,folder,"opera.exe");
            if(File.Exists(exe))return exe;
        }
        return null;
    }
}

internal sealed partial class Browser
{
    List<ExportCandidate> candidates=[];
    int searchSerial;
    string? chosenExports;
    async Task ChooseExports(string index){
        if(!wizardVisible||guest||migrating||WaitingForOpera)return;
        using var picker=new FolderBrowserDialog{UseDescriptionForTitle=true,ShowNewFolderButton=false,
            Description=T("Выберите папку с вашими экспортами CSV и JSON","Select the folder with your CSV and JSON exports")};
        if(picker.ShowDialog(this)!=DialogResult.OK||!wizardVisible)return;
        var path=Path.TrimEndingDirectorySeparator(picker.SelectedPath);
        if(!ExportFinder.LocalFolder(path)){
            Toast(T("Выберите локальную папку без ссылок.","Select a local folder without links."));return;
        }
        chosenExports=path;
        await FindExports(index);
    }
    internal static string DisplayPath(string path)=>Path.GetFileName(path)+"  ·  "+Path.GetFileName(Path.GetDirectoryName(path));
    async Task FindExports(string index){
        if(!wizardVisible)return;
        int serial=++searchSerial;
        var source=int.TryParse(index,out int i)&&i>=0&&i<sources.Count?sources[i]:sources.FirstOrDefault(x=>x.Name.StartsWith("Opera GX"));
        var folders=guest?new List<string>():await Task.Run(()=>SearchFolders(source));
        var chosen=chosenExports;
        if(!guest&&chosen!=null&&!folders.Contains(chosen,StringComparer.OrdinalIgnoreCase))folders.Add(chosen);
        var entries=await Task.Run(()=>ExportFinder.Find(folders,chosen).Where(x=>source==null||
            string.Equals(Path.GetDirectoryName(x.Path),chosen,StringComparison.OrdinalIgnoreCase)||ExportFinder.BelongsTo(x,source)).ToList());
        var available=source==null?default:await Task.Run(()=>Transfer.Inventory(source));
        if(serial!=searchSerial||!IsLive||closing)return;
        var prior=candidates.ToDictionary(x=>(x.Path,x.Bytes,x.Modified));
        for(int n=0;n<entries.Count;n++){
            var hit=entries[n];
            if(prior.TryGetValue((hit.Path,hit.Bytes,hit.Modified),out var same))entries[n]=same;
        }
        candidates=entries;candidatesSource=source;
        var opera=!guest&&source?.Name.StartsWith("Opera GX · ")==true&&(Program.Test||ExportFinder.OperaExe()!=null);
        Send(new{kind="exports",source=index,opera,chosen=Path.GetFileName(chosen),hasVault=!guest&&File.Exists(VaultPath),
            available=new{available.Marks,available.History,available.Prefs,available.Bookmarks,available.Tiles},
            folders=folders.Select(f=>Path.GetFileName(f)),items=entries.Select(x=>new{x.Id,x.Passwords,
            label=DisplayPath(x.Path),date=x.Modified.ToLocalTime().ToString("dd.MM.yyyy HH:mm")})});
    }
    void OpenOpera(){
        if(guest||Program.Test||ExportFinder.OperaExe() is not string path)return;
        Process.Start(new ProcessStartInfo(path){UseShellExecute=false,ArgumentList={"opera://password-manager/settings"}});
    }
    void ImportStatus(string text,bool failure=false){
        Send(new{kind="fileResult",text,failure,hasVault=File.Exists(VaultPath)});
        Toast(text,failure?3:1);
    }
    async Task SensitiveImport(bool passwords){
        if(guest||migrating||WaitingForOpera)return;
        string path;
        {
            using var picker=new OpenFileDialog{Title=passwords?T("Выберите экспорт паролей","Select exported passwords"):T("Выберите экспорт cookies","Select exported cookies"),
                Filter=passwords?"CSV|*.csv":"JSON|*.json",InitialDirectory=ExportFinder.Downloads(),RestoreDirectory=true,
                AddToRecent=false};
            if(picker.ShowDialog(this)!=DialogResult.OK)return;
            path=picker.FileName;
        }
        string details=passwords?T("Логины и пароли сохранятся в хранилище этого профиля. Вы сможете выбрать нужный аккаунт и скопировать пароль. Дубликаты пропускаются.",
            "Logins and passwords will be saved in this profile’s vault. Select an account to copy its password. Duplicates are skipped."):
            T("Используйте только свой экспорт. Совпадающие cookies будут заменены. Некоторые сайты могут попросить войти заново.",
            "Only use your own export. Matching cookies will be replaced. Some sites may require a new sign-in.");
        if(!Confirm(path+"\n\n"+details,passwords?T("Импортировать аккаунты?","Import accounts?"):T("Импортировать cookies?","Import cookies?"),T("Импортировать","Import")))return;
        migrating=true;
        try{
            if(new FileInfo(path).Length is <=0 or >32_000_000)throw new InvalidDataException();
            var (added,skipped)=passwords?ImportLogins(path):await ImportCookies(path);
            string text=(passwords?T("Аккаунты","Accounts"):"Cookies")+T($" · добавлено {added}, пропущено {skipped}.",$" · imported {added}, skipped {skipped}.");
            if(passwords&&added>0)text+=T(" Откройте «Мои аккаунты» для входа на сайт."," Open My accounts to sign in.");
            else if(!passwords&&added>0)text+=T(" Обновите вкладки сайтов."," Reload site tabs.");
            ImportStatus(text);
        }catch(Exception){
            ImportStatus(passwords?T("Нужен CSV до 32 МБ с колонками url, username, password. Проверьте доступ к файлу.","Choose an accessible CSV up to 32 MB with url, username, password columns."):
                T("Нужен доступный JSON до 32 МБ с массивом cookies.","Choose an accessible JSON cookie array up to 32 MB."),true);
        }finally{migrating=false;}
    }
}
