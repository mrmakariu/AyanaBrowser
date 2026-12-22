namespace Ayana;

internal sealed partial class Browser
{
    async Task TestPersonal(){
        var shell=ui.CoreWebView2;
        async Task<bool> Is(string expression)=>await shell.ExecuteScriptAsync("(()=>{"+expression+"})()")=="true";
        Check(Program.ProfileName("  ")==null&&Program.ProfileName("  Аяна ")=="Аяна"&&Program.ProfileName(new string('x',40))?.Length==32,"First-run name normalization and skip");
        if(!Program.Test||!Path.GetFileName(Program.Root).StartsWith("AyanaTest-"))throw new InvalidOperationException();
        var key=Guid.NewGuid().ToString("N");var sample=Path.Combine(Program.Root,key);
        Directory.CreateDirectory(sample);
        File.WriteAllText(Path.Combine(sample,"name"),"Пробный");
        await shell.ExecuteScriptAsync("show('profiles')");
        for(int i=0;i<60&&!await Is("return !!$('#body [data-cmd=deleteProfile]:enabled')");i++)await Task.Delay(60);
        Check(await Is("return !!$('#body [data-cmd=deleteProfile]:disabled')&&!!$('#body [data-cmd=deleteProfile]:enabled')"),"Only closed profiles have an enabled delete action");
        RemoveClosedProfile(id);RemoveClosedProfile("../");RemoveClosedProfile(key);
        Check(!Directory.Exists(sample)&&File.Exists(Path.Combine(dir,"name")),"Delete only an inactive profile from the temporary root");
        await shell.ExecuteScriptAsync("show();post('pref','#2fc880','accent')");
        await Until(()=>usedTint.G==200);
        await Task.Delay(200);
        using(var rabbit=Icon!.ToBitmap()){
            var pixel=rabbit.GetPixel(16,18);
            Check(pixel.G==200&&pixel.R==47&&await Is("return getComputedStyle($('#brand .brandMark')).backgroundColor==='rgb(47, 200, 128)'"),"Window and toolbar icons follow the selected accent");
        }
        Check(await Is("""
            for(const name of ['extensions','menu','appearance','profiles','settings','tools']){
                show(name)
                $('#body').dispatchEvent(new PointerEvent('pointerdown',{bubbles:true}))
                if(panel!==name)return false
                $('#url').dispatchEvent(new PointerEvent('pointerdown',{bubbles:true}))
                if(panel)return false
            }
            return true
            """),"Inside presses keep panels open and outside presses dismiss them");
        await shell.ExecuteScriptAsync("""
            const transfer=new DataTransfer()
            const canvas=document.createElement('canvas');canvas.width=360;canvas.height=120
            const ctx=canvas.getContext('2d'),grad=ctx.createLinearGradient(0,0,320,120)
            grad.addColorStop(0,'#1b2132');grad.addColorStop(1,'#29aa91')
            ctx.fillStyle=grad;ctx.fillRect(0,0,360,120)
            canvas.toBlob(blob=>{
                transfer.items.add(new File([blob],'test.png',{type:'image/png'}))
                $('#url').dispatchEvent(new ClipboardEvent('paste',{clipboardData:transfer,bubbles:true,cancelable:true}))
            })
            """);
        await Until(()=>clipboardImage!=null);
        for(int i=0;i<80&&!await Is("return $('.clipPhoto')?.naturalWidth===360");i++)await Task.Delay(85);
        Check(gallery.Count==0&&await Is("return panel==='picture'&&$('.clipPhoto')?.naturalWidth===360"),"Pasted PNG previews locally without being persisted");
        await shell.ExecuteScriptAsync("run('pictureWall')");
        await Until(()=>gallery.Count==1&&clipboardImage==null);
        var selected=gallery[0];
        using var buffer=new MemoryStream();
        using(var icon=Icon!.ToBitmap())icon.Save(buffer,System.Drawing.Imaging.ImageFormat.Png);
        SaveWall(ImageData(buffer.ToArray(),"png"));SaveWall(ImageData(buffer.ToArray(),"png"));
        Wallpaper("wallSelect",selected.Key);
        ReadGallery();
        for(int i=0;i<80&&!await Is("return D.walls.length===2&&$('.wallShot[aria-pressed=true] img')?.naturalWidth===360");i++)await Task.Delay(85);
        Check(gallery.Count==2&&wallPath==selected.Url&&await Is("return D.walls.length===2&&$('#hero').dataset.art===D.wallPath&&$('.wallShot[aria-pressed=true] img').naturalWidth===360"),"Reopen saved backgrounds, deduplicate and select from the gallery");
        using(var output=File.Create(Path.Combine(AppContext.BaseDirectory,"personal-preview.png")))await shell.CapturePreviewAsync(Microsoft.Web.WebView2.Core.CoreWebView2CapturePreviewImageFormat.Png,output);
        await shell.ExecuteScriptAsync("show()");
        foreach(var item in gallery)File.Delete(item.File);
        foreach(var k in new[]{"accent","wallId","wallMode","decor"})m.Prefs.Remove(k);
        ApplyAccent();RefreshGallery();await Task.Delay(350);
    }
}
