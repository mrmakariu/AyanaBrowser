using Microsoft.Data.Sqlite;
using AngleSharp.Html.Parser;
using System.Text;
using System.Text.Json;
using System.Net;
using System.Runtime.InteropServices;
namespace Ayana;

internal record Source(string Name,string Path,bool Firefox);
internal static partial class Transfer
{
    internal static List<Source> Detect(){
        string local=Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        string roaming=Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        var found=new List<Source>();
        var paths=new Dictionary<string,string>{
            ["Chrome"]=@"Google\Chrome\User Data",["Edge"]=@"Microsoft\Edge\User Data",
            ["Brave"]=@"BraveSoftware\Brave-Browser\User Data",["Vivaldi"]=@"Vivaldi\User Data",
            ["Яндекс"]=@"Yandex\YandexBrowser\User Data",["Chromium"]=@"Chromium\User Data",
            ["Opera"]=Path.Combine(roaming,@"Opera Software\Opera Stable"),["Opera GX"]=Path.Combine(roaming,@"Opera Software\Opera GX Stable"),
            ["Firefox"]=Path.Combine(roaming,@"Mozilla\Firefox\Profiles")
        };
        foreach(var (name,relative) in paths)found.AddRange(Profiles(name,Path.Combine(local,relative)));
        return found;
    }
    internal static IEnumerable<Source> Profiles(string name,string root){
        if(!Directory.Exists(root))yield break;
        static string[] Children(string path){
            try{return Directory.Exists(path)?Directory.GetDirectories(path):[];}
            catch(Exception e) when(e is IOException or UnauthorizedAccessException){return [];}
        }
        bool opera=name is "Opera" or "Opera GX";
        bool firefox=name=="Firefox";
        var dirs=new List<string>{root};
        dirs.AddRange(Children(root));
        if(opera){
            foreach(var child in Children(Path.Combine(root,"_side_profiles"))){
                dirs.Add(child);dirs.Add(Path.Combine(child,"Default"));
            }
        }
        foreach(var dir in dirs.Distinct(StringComparer.OrdinalIgnoreCase)){
            var folder=Path.GetFileName(dir);
            if(!Directory.Exists(dir)||folder is "System Profile" or "Guest Profile")continue;
            if(firefox?!File.Exists(Path.Combine(dir,"places.sqlite")):
               !File.Exists(Path.Combine(dir,"Bookmarks"))&&!File.Exists(Path.Combine(dir,"History"))&&
               !File.Exists(Path.Combine(dir,"Preferences")))continue;
            string label=dir==root?"Default":dir.StartsWith(Path.Combine(root,"_side_profiles")+Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase)
                ?"GX · "+Path.GetFileName(folder=="Default"?Path.GetDirectoryName(dir):dir):folder;
            if(dir==root&&Directory.Exists(Path.Combine(root,"Default")))label=folder;
            yield return new(name+" · "+label,dir,firefox);
        }
    }
    internal static (bool Marks,bool History,bool Prefs,int? Bookmarks,int? Tiles) Inventory(Source src){
        bool Has(string file)=>File.Exists(Path.Combine(src.Path,file));
        var marks=Has(src.Firefox?"places.sqlite":"Bookmarks");
        var history=Has(src.Firefox?"places.sqlite":"History");
        var prefs=!src.Firefox&&Has("Preferences");
        int? count=null,tiles=null;
        if(marks&&!src.Firefox){
            try{
                var file=new FileInfo(Path.Combine(src.Path,"Bookmarks"));
                if(file.Length<=16_000_000){
                    List<Link> quick=[];
                    var links=Chromium(file.FullName,quick);
                    count=links.Select(x=>x.Url).Distinct().Count();
                    tiles=quick.Select(x=>x.Url).Distinct().Count();
                }
            }catch(Exception e) when(e is IOException or UnauthorizedAccessException or JsonException or InvalidOperationException or KeyNotFoundException){}
        }
        return (marks,history,prefs,count,tiles);
    }
    internal static List<Link> Html(string content){
        using var doc=new HtmlParser().ParseDocument(content);
        return doc.QuerySelectorAll("a[href]").Select(x=>new Link(x.TextContent,x.GetAttribute("href")??"")).Where(x=>Addresses.Http(x.Url)).Take(50000).ToList();
    }
    internal static string Export(List<Link> links)=>"""
        <!DOCTYPE NETSCAPE-Bookmark-file-1>
        <META HTTP-EQUIV="Content-Type" CONTENT="text/html; charset=UTF-8">
        <TITLE>AyanaBrowser</TITLE>
        <DL><p>
        """+"\n"+string.Join("\n",links.Select(x=>"<DT><A HREF=\""+WebUtility.HtmlEncode(x.Url)+"\">"+WebUtility.HtmlEncode(x.Title)+"</A>"))+"\n</DL><p>";
    internal static List<Link> Sql(string path,bool firefox,bool marks){
        try{
            using var db=new SqliteConnection(new SqliteConnectionStringBuilder{DataSource=path,Mode=SqliteOpenMode.ReadOnly,Pooling=false,DefaultTimeout=1}.ToString());
            db.Open();
            return Query(db,firefox,marks);
        }catch(SqliteException ex) when(ex.SqliteErrorCode is 5 or 6){
            // Some Chromium builds keep an exclusive lock between transactions.
            // Never ignore locks on a live SQLite connection or alter its journal.
            return Snapshot(path,firefox,marks);
        }
    }
    static bool JournalPresent(string path){
        foreach(var suffix in new[]{"-journal","-wal"}){
            try{if(new FileInfo(path+suffix).Length>0)return true;}
            catch(FileNotFoundException){}
        }
        return false;
    }
    static List<Link> Snapshot(string path,bool firefox,bool marks){
        const int maxSize=256*1024*1024;
        const FileShare sharing=FileShare.ReadWrite|FileShare.Delete;
        byte[] scratch=new byte[128*1024];
        try{
            for(int attempt=0;attempt<3;attempt++){
                if(attempt>0)Thread.Sleep(250*attempt);
                if(JournalPresent(path))continue;
                var stamp=File.GetLastWriteTimeUtc(path);
                using var input=new FileStream(path,FileMode.Open,FileAccess.Read,sharing);
                if(input.Length<100||input.Length>maxSize)break;
                int size=(int)input.Length;
                // SQLite recommends guard space after a deserialized image.
                var image=new byte[size+32];
                try{
                    input.ReadExactly(image.AsSpan(0,size));
                    // This path accepts rollback-mode files only. A WAL cannot
                    // be discarded safely even when the main file looks valid.
                    if(image[18]!=1||image[19]!=1||JournalPresent(path))continue;
                    using var verify=new FileStream(path,FileMode.Open,FileAccess.Read,sharing);
                    if(verify.Length!=size)continue;
                    int offset=0;
                    while(offset<size){
                        var block=scratch.AsSpan(0,Math.Min(size-offset,scratch.Length));
                        verify.ReadExactly(block);
                        if(!block.SequenceEqual(image.AsSpan(offset,block.Length)))break;
                        offset+=block.Length;
                    }
                    if(offset!=size||verify.Length!=size||File.GetLastWriteTimeUtc(path)!=stamp||JournalPresent(path))continue;
                    var pin=GCHandle.Alloc(image,GCHandleType.Pinned);
                    try{
                        using var db=new SqliteConnection("Data Source=:memory:;Pooling=False");
                        db.Open();
                        int rc=SQLitePCL.raw.sqlite3_deserialize(db.Handle!,"main",pin.AddrOfPinnedObject(),size,size,SQLitePCL.raw.SQLITE_DESERIALIZE_READONLY);
                        if(rc!=0)throw new IOException("Snapshot unavailable");
                        using var check=db.CreateCommand();
                        check.CommandText="PRAGMA temp_store=MEMORY; PRAGMA trusted_schema=OFF; PRAGMA quick_check(1);";
                        if(check.ExecuteScalar() as string!="ok")throw new InvalidDataException("Invalid snapshot");
                        return Query(db,firefox,marks);
                    }finally{pin.Free();}
                }finally{Array.Clear(image);}
            }
        }finally{Array.Clear(scratch);}
        throw new IOException("Source database busy");
    }
    static List<Link> Query(SqliteConnection db,bool firefox,bool marks){
        using var q=db.CreateCommand();
        q.CommandText=marks?"select coalesce(b.title,p.title,''),p.url,'' from moz_bookmarks b join moz_places p on b.fk=p.id where b.type=1 limit 50000":
        firefox?"select coalesce(title,''),url,datetime(last_visit_date/1000000,'unixepoch','localtime') from moz_places where last_visit_date>0 order by last_visit_date desc limit 5000":
        "select coalesce(title,''),url,datetime(last_visit_time/1000000-11644473600,'unixepoch','localtime') from urls where last_visit_time>0 order by last_visit_time desc limit 5000";
        using var r=q.ExecuteReader();
        List<Link> rows=[];
        while(r.Read())if(!r.IsDBNull(1)&&Addresses.Http(r.GetString(1)))rows.Add(new(r.GetString(0),r.GetString(1),r.IsDBNull(2)?"":r.GetString(2)));
        return rows;
    }
    internal static int Merge(List<Link> list,IEnumerable<Link> rows,int max=50000){
        var seen=new HashSet<string>(list.Select(x=>x.Url));
        var n=0;
        foreach(var link in rows){
            if(list.Count>=max)break;
            if(Addresses.Http(link.Url)&&seen.Add(link.Url)){list.Add(link);n++;}
        }
        return n;
    }
}
internal sealed partial class Browser
{
    List<Source> sources=[];
    bool migrating;
    void Sources(){
        CancelHandoff();
        candidates.Clear();searchSerial++;
        if(!Program.Test)sources=Transfer.Detect().OrderByDescending(x=>x.Name=="Opera GX · Default").ThenByDescending(x=>x.Name.StartsWith("Opera GX")).ToList();
        Send(new{kind="sources",items=sources.Select(x=>x.Name)});
    }
    async Task Migrate(string index,bool marks,bool history,bool prefs=false,string logins="",string sessions=""){
        if(guest){logins=sessions="";}
        if(migrating||WaitingForOpera||(!marks&&!history&&!prefs&&logins==""&&sessions=="")||!int.TryParse(index,out int i)||i<0||i>=sources.Count)return;
        migrating=true;
        var src=sources[i];var f=src.Firefox;
        var requested=candidates.Where(x=>x.Id==(x.Passwords?logins:sessions)).ToList();
        var handoff=logins=="opera"&&src.Name.StartsWith("Opera GX · ")&&!guest;
        int expected=(logins!=""&&!handoff?1:0)+(sessions!=""?1:0);
        var db=Path.Combine(src.Path,f?"places.sqlite":"History");
        var book=Path.Combine(src.Path,"Bookmarks");
        var report=new List<string>();
        bool failed=false;
        async Task Read(bool bookmarks){
            var label=bookmarks?T("Закладки","Bookmarks"):T("История","History");
            try{
                var path=bookmarks&&!f?book:db;
                if(!File.Exists(path)){
                    failed=true;
                    report.Add(label+T(" — файл не найден."," — file not found."));
                    return;
                }
                List<Link> quick=[];
                Dictionary<string,string> art=new();
                var links=await Task.Run(()=>bookmarks&&!f?Transfer.Chromium(book,quick,art):Transfer.Sql(db,f,bookmarks));
                if(!IsLive||closing)return;
                var list=bookmarks?m.Marks:m.History;
                if(quick.Count>0){
                    var count=Transfer.SpeedDial(m,quick,art);
                    report.Add(T($"Экспресс-панель — {count} плиток.",$"Speed Dial — {count} tiles."));
                    Dirty();
                }
                int limit=bookmarks?50000:5000;
                int added=Transfer.Merge(list,links,limit);
                report.Add(label+T($" — добавлено {added}.",$" — added {added}.")+
                    (list.Count==limit?T($" Достигнут лимит {limit}.",$" Limit reached ({limit})."):""));
                if(added>0)Dirty();
            }catch(Exception e) when(e is IOException or SqliteException or UnauthorizedAccessException or InvalidDataException or JsonException or KeyNotFoundException or InvalidOperationException){
                failed=true;
                bool busy=e is IOException or UnauthorizedAccessException or SqliteException{SqliteErrorCode:5 or 6 or 10 or 14};
                report.Add(label+(busy?
                    T($" — файл занят или недоступен. Полностью закройте {src.Name.Split(" · ")[0]} и повторите перенос.",$" — file busy or inaccessible. Exit {src.Name.Split(" · ")[0]} and retry."):
                    T(" — не удалось прочитать формат файла."," — unsupported or invalid data file.")));
            }
        }
        try{
            Send(new{kind="progress",value=10,busy=true,text=T("Читаю данные…","Reading data…")});
            if(marks)await Read(true);
            if(prefs&&IsLive&&!closing){
                try{
                    int count=f?0:Transfer.Preferences(src.Path,m);
                    report.Add(T($"Совместимые настройки и стартовые ссылки — {count}.",$"Compatible settings and start links — {count}."));
                    if(count>0)Dirty();
                }catch(Exception e) when(e is IOException or JsonException or UnauthorizedAccessException){
                    failed=true;report.Add(T("Настройки недоступны.","Preferences unavailable."));
                }
            }
            if(history&&IsLive&&!closing){
                Send(new{kind="progress",value=55,busy=true,text=T("Читаю историю…","Reading history…")});
                await Read(false);
            }
            if(expected>0&&IsLive&&!closing){
                if(requested.Count!=expected||candidatesSource!=src){
                    failed=true;report.Add(T("Список источников изменился. Повторите поиск.","Sources changed. Scan again."));
                }else if(!await ImportSelected(requested,report))failed=true;
            }
        }finally{
            migrating=false;
            if(IsLive&&!closing){
                var text=string.Join("\n",report);
                if(text==""&&handoff)text=T("Подключаю Opera GX…","Connecting to Opera GX…");
                Send(new{kind="progress",value=failed?0:100,busy=false,text=src.Name+"\n"+text,failed});
                State(true);
                if(text.Length>0)Toast(text,failed?3:1);
            }
        }
        if(handoff&&IsLive&&!closing&&wizardVisible)await BeginOperaHandoff(i);
    }
    async Task Files(string cmd){
        bool backup=cmd=="backup"||cmd=="restoreBackup";
        using FileDialog dlg=(cmd=="html"||cmd=="restoreBackup")?new OpenFileDialog():new SaveFileDialog{FileName=backup?"Ayana.ayana":"Ayana.html"};
        dlg.Filter=backup?"AyanaBrowser|*.ayana":"HTML|*.html;*.htm";
        if(!ConfirmSave(dlg))return;
        string path=dlg.FileName;
        switch(cmd){
            case "backup":m.Save(path);break;
            case "restoreBackup":
                var data=Model.Read(path);
                if(!Confirm(T("Заменить вкладки и данные оболочки копией?","Replace tabs and application data with backup?"),T("Восстановить копию?","Restore backup?"),T("Восстановить","Restore")))return;
                ReturnShorts();
                foreach(var t in m.Tabs)t.Drop();
                m.Marks=data.Marks;m.History=data.History;m.HistoryIcons=data.HistoryIcons;m.Closed=data.Closed;m.Note=data.Note;m.Todos=data.Todos;m.Quick=data.Quick;m.QuickArt=data.QuickArt;
                m.Spaces=data.Spaces;m.Prefs=data.Prefs;m.Space=data.Space;m.Tabs=data.Tabs;m.Active=data.Active;
                m.Visits=data.Visits;m.Blocked=data.Blocked;
                SelectPage(Active);break;
            case "export":File.WriteAllText(path,Transfer.Export(m.Marks),Encoding.UTF8);break;
            case "html":
                if(new FileInfo(path).Length>30000000)throw new IOException("Max 30 MB");
                int n=Transfer.Merge(m.Marks,await Task.Run(()=>Transfer.Html(File.ReadAllText(path))));
                Toast(T("Добавлено закладок · ","Bookmarks added · ")+n,1);return;
        }
        Toast(T("Готово","Done"),1);
    }
}
