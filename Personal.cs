using System.Security.Cryptography;
using System.Text;
using System.Drawing.Imaging;
namespace Ayana;

internal sealed partial class Browser
{
    const int MaxPicture=12*1024*1024;
    sealed record WallpaperItem(string Key,string File,string Url);
    readonly List<WallpaperItem> gallery=[];
    string WallFolder=>Path.Combine(dir,"walls");
    string SelectedWall=>m.Get("wallId","original");
    string? clipboardImage;
    string clipboardUrl="";
    static string ImageType(string data){
        if(data.Length>MaxPicture*4/3+40)throw new IOException("Max 12 MB");
        foreach(var type in new[]{"png","jpeg","gif","webp"})
            if(data.StartsWith("data:image/"+type+";base64,",StringComparison.Ordinal))return type;
        throw new FormatException("PNG, JPG, GIF, WebP");
    }
    static string ImageData(byte[] bytes,string type){
        if(bytes.Length>MaxPicture)throw new IOException("Max 12 MB");
        var data="data:image/"+type+";base64,"+Convert.ToBase64String(bytes);
        ImageType(data);return data;
    }
    void ShowClipboard(string data){
        ImageType(data);
        clipboardImage=data;clipboardUrl="image/"+Guid.NewGuid().ToString("N");
        Send(new{kind="picture",url=clipboardUrl});
    }
    void ReadPicture(){
        if(Clipboard.GetData("PNG") is MemoryStream png){ShowClipboard(ImageData(png.ToArray(),"png"));return;}
        using var bitmap=Clipboard.GetImage();
        if(bitmap==null){Toast(T("Скопируйте изображение и повторите.","Copy an image first."));return;}
        using var buffer=new MemoryStream();
        bitmap.Save(buffer,ImageFormat.Png);
        ShowClipboard(ImageData(buffer.ToArray(),"png"));
    }
    void ExportPicture(string data){
        var ext=ImageType(data);
        using var dlg=new SaveFileDialog{FileName="Ayana."+ext,Filter=$"{ext.ToUpperInvariant()}|*.{ext}",OverwritePrompt=false};
        if(!ConfirmSave(dlg))return;
        File.WriteAllBytes(dlg.FileName,Convert.FromBase64String(data[(data.IndexOf(',')+1)..]));
    }
    void ReadGallery(){
        var old=gallery.ToDictionary(x=>x.Key);
        gallery.Clear();
        void Add(string key,string file)=>gallery.Add(old.GetValueOrDefault(key)??new(key,file,"image/"+Guid.NewGuid().ToString("N")));
        if(Directory.Exists(WallFolder)){
            foreach(var file in new DirectoryInfo(WallFolder).EnumerateFiles("*.img").OrderByDescending(f=>f.LastWriteTimeUtc)){
                var key=Path.GetFileNameWithoutExtension(file.Name);
                if(key.Length==64&&key.All(Uri.IsHexDigit)&&!file.Attributes.HasFlag(FileAttributes.ReparsePoint))Add(key,file.FullName);
            }
        }
        var original=Path.Combine(dir,"wall");
        if(File.Exists(original))Add("original",original);
        wallPath=gallery.Find(x=>x.Key==SelectedWall)?.Url??gallery.FirstOrDefault()?.Url??"";
    }
    void SaveWall(string data){
        if(guest)return;
        ImageType(data);
        var bytes=Encoding.ASCII.GetBytes(data);
        string key=Convert.ToHexString(SHA256.HashData(bytes));
        Directory.CreateDirectory(WallFolder);
        var file=Path.Combine(WallFolder,key+".img");
        if(!File.Exists(file))Program.Atomic(file,bytes);
        ChooseWall(key);
    }
    void ChooseWall(string key){
        m.Prefs["wallId"]=key;m.Prefs["wallMode"]="custom";m.Prefs["decor"]="1";
        RefreshGallery();
    }
    void RefreshGallery(){
        foreach(var win in Siblings().Prepend(this)){win.ReadGallery();win.State(true);}
        Dirty();
    }
    void Wallpaper(string cmd="",string key=""){
        if(cmd==""){ReadGallery();return;}
        if(guest)return;
        if(cmd=="wall"){
            using var dlg=new OpenFileDialog{Filter="PNG, JPG, GIF, WebP|*.png;*.jpg;*.jpeg;*.gif;*.webp",Multiselect=true};
            if(dlg.ShowDialog(this)!=DialogResult.OK)return;
            foreach(var file in dlg.FileNames){
                if(new FileInfo(file).Length>MaxPicture)throw new IOException("Max 12 MB");
                SaveWall(ImageData(File.ReadAllBytes(file),Path.GetExtension(file)[1..].ToLowerInvariant().Replace("jpg","jpeg")));
            }
            return;
        }
        var item=gallery.Find(x=>x.Key==(cmd=="wallReset"?"original":key));
        if(item==null)return;
        if(cmd=="wallSelect"){ChooseWall(item.Key);return;}
        if(cmd=="wallExport"){ExportPicture(File.ReadAllText(item.File));return;}
        if(cmd!="wallReset"&&cmd!="wallDelete")return;
        if(cmd!="wallReset"&&!Confirm(T("Удалить этот фон из галереи? Исходный файл останется на компьютере.","Remove this wallpaper from your gallery? The original file stays on your computer."),T("Мои фоны","My wallpapers"),T("Удалить","Remove")))return;
        File.Delete(item.File);
        if(item.Url==wallPath){
            m.Prefs.Remove("wallId");
            if(m.Get("wallMode","custom")=="custom")m.Prefs["wallMode"]="auto";
        }
        RefreshGallery();
    }

    bool ProfileInUse(string key)=>Program.Windows.Values.Any(win=>win.id==key);
    void DeleteProfile(string key){
        if(guest||ProfileInUse(key))return;
        var item=Program.Profiles().FirstOrDefault(p=>p.Id==key);
        if(item==null)return;
        var path=Path.Combine(Program.Root,key);
        if(item.Locked&&!Program.Verify(Path.Combine(path,"gate"),this,m))return;
        if(!Confirm(T($"Все местные данные профиля «{item.Name}», включая пароли, закладки, cookies и фоны, будут удалены без возможности восстановления.",
                      $"All local data for “{item.Name}”, including passwords, bookmarks, cookies and wallpapers, will be permanently deleted."),
                    T("Удалить профиль?","Delete profile?"),T("Удалить","Delete")))return;
        RemoveClosedProfile(key);
        Profiles();
    }
    void RemoveClosedProfile(string key){
        if(guest||ProfileInUse(key)||!Program.Profiles().Any(p=>p.Id==key))return;
        var root=Path.GetFullPath(Program.Root);
        var folder=new DirectoryInfo(Path.Combine(root,key));
        if(folder.Parent?.FullName!=root||folder.Attributes.HasFlag(FileAttributes.ReparsePoint))return;
        var last=Path.Combine(root,"last");
        if(File.Exists(last)&&File.ReadAllText(last)==key)File.WriteAllText(last,id);
        // Keep the profile marker until other data is removed, so a locked file can be retried.
        foreach(var entry in folder.EnumerateFileSystemInfos()){
            if(entry.Name is "name" or "gate")continue;
            if(Path.GetDirectoryName(entry.FullName)!=folder.FullName)throw new IOException();
            if(entry is DirectoryInfo sub)sub.Delete(!sub.Attributes.HasFlag(FileAttributes.ReparsePoint));
            else entry.Delete();
        }
        File.Delete(Path.Combine(folder.FullName,"gate"));
        File.Delete(Path.Combine(folder.FullName,"name"));
        folder.Delete();
    }
}
