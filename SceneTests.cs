using Microsoft.Web.WebView2.Core;
namespace Ayana;

internal sealed partial class Browser
{
    static bool ValidFilm(string key){
        using var s=typeof(Browser).Assembly.GetManifestResourceStream("Assets.life-"+key+".gif");
        if(s==null)return false;
        using var r=new BinaryReader(s);
        if(new string(r.ReadChars(6))!="GIF89a"||r.ReadUInt16()!=1536||r.ReadUInt16()!=512)return false;
        void Palette(int flags){if((flags&128)!=0)s.Position+=6L<<(flags&7);}
        void Blocks(){int length;while((length=r.ReadByte())!=0)s.Position+=length;}
        int packed=r.ReadByte();s.Position+=2;Palette(packed);
        int frames=0,duration=0,delay=0;bool repeats=false;
        while(s.Position<s.Length){
            switch(r.ReadByte()){
                case 0x21:
                    switch(r.ReadByte()){
                        case 0xFF:
                            if(r.ReadByte()!=11||new string(r.ReadChars(11))!="NETSCAPE2.0")return false;
                            repeats=r.ReadByte()==3&&r.ReadByte()==1&&r.ReadUInt16()==0&&r.ReadByte()==0;
                            if(!repeats)return false;
                            break;
                        case 0xF9:
                            if(r.ReadByte()!=4)return false;
                            r.ReadByte();delay=r.ReadUInt16();s.Position+=2;
                            break;
                        default:Blocks();break;
                    }
                    break;
                case 0x2C:
                    int x=r.ReadUInt16(),y=r.ReadUInt16(),width=r.ReadUInt16(),height=r.ReadUInt16();
                    if(width==0||height==0||x+width>1536||y+height>512||delay is <3 or >4)return false;
                    Palette(r.ReadByte());r.ReadByte();Blocks();
                    frames++;duration+=delay;delay=0;break;
                case 0x3B:return repeats&&frames==206&&duration==800&&s.Position==s.Length;
                default:return false;
            }
        }
        return false;
    }
    async Task CheckYear(bool capture){
        var core=ui.CoreWebView2;
        async Task<bool> Is(string expression)=>await core.ExecuteScriptAsync(expression)=="true";
        async Task Shot(string name){
            await Task.Delay(130);
            using var png=File.Create(Path.Combine(AppContext.BaseDirectory,name+".png"));
            await core.CapturePreviewAsync(CoreWebView2CapturePreviewImageFormat.Png,png);
        }
        Check(await Is("wallpaperMode()==='auto' && films.size===16"),"Combined art schedule is the default");
        await core.ExecuteScriptAsync("""
            window.oldClock=clock;clock=(d)=>{oldClock(d);clearTimeout(sceneTimer);sceneTimer=sceneDue=0}
            window.testYear=function(month,hour){
              clock(new Date(2026,month,12,hour,15))
              const hero=$('#hero')
              window.checkArt=new Image();checkArt.src=hero.dataset.art
              window.checkFilm=new Image();checkFilm.src=films.get(hero.dataset.art)
            }
            window.yearFrame=(el,key)=>{
              const file='life-'+key+'.gif'
              return !el.querySelector('canvas')&&checkFilm.naturalWidth===1536&&checkFilm.naturalHeight===512&&
                (motionOK()?el.dataset.film===file&&getComputedStyle(el).backgroundImage.includes(file):!el.dataset.film)
            }
            """);
        foreach(var (month,season) in new[]{(3,"spring"),(6,"summer"),(9,"autumn"),(11,"winter")}){
            foreach(var (hour,part) in new[]{(8,"morning"),(14,"day"),(19,"evening"),(23,"night")}){
                var key=season+"-"+part;
                var file=key=="spring-morning"?"morning":key;
                await core.ExecuteScriptAsync($"testYear({month},{hour})");
                for(int i=0;i<220;i++){
                    await Task.Delay(50);
                    if(await Is("checkArt.complete&&checkArt.naturalWidth>1800&&checkFilm.naturalWidth>0"))break;
                }
                Check(await Is($"checkArt.naturalWidth>1800 && $('#hero').dataset.art==='scene-{file}.webp' && document.body.dataset.season==='{season}' && document.body.dataset.tone==='{part}'"),"Decoded and selected "+key);
                bool valid=ValidFilm(key),visible=await Is($"yearFrame($('#hero'),'{key}')");
                if(!visible||!valid)Program.Report("GIF "+key+" structure="+valid+" "+await core.ExecuteScriptAsync("JSON.stringify([checkFilm.complete,checkFilm.src,checkFilm.naturalWidth,checkFilm.naturalHeight,document.hidden,$('#hero').dataset,getComputedStyle($('#hero')).backgroundImage])"));
                Check(valid&&visible,"Decoded looping 8-second GIF for "+key);
                if(capture){
                    await Task.Delay(750);
                    await Shot(key+"-film");
                    if(key=="spring-morning"){await Task.Delay(470);await Shot("spring-motion");}
                }
            }
        }
        await core.ExecuteScriptAsync("show('menu');testYear(3,8)");
        await Task.Delay(400);
        Check(await Is("yearFrame($('#menuScene'),'spring-morning')&&yearFrame($('#hero'),'spring-morning')"),"Animated spring morning in menu and hero");
        if(capture)await Shot("year-menu");
        await core.ExecuteScriptAsync("show('appearance');document.querySelector('[data-cmd=wallSeason][data-v=summer]').click()");
        if(capture){await Task.Delay(750);await Shot("year-picker");}
        await core.ExecuteScriptAsync("document.querySelector('[data-cmd=scene][data-v=summer-night]').click()");
        await Until(()=>m.Get("wallMode")=="summer-night");await Task.Delay(150);
        Check(await Is("sceneSource(8,new Date(2026,0,1))==='scene-summer-night.webp'&&seasonFor(new Date(2026,0,1))==='summer'"),"Pinned season and time override the date");
        await core.ExecuteScriptAsync("post('pref','0','liveScene')");
        await Until(()=>!m.On("liveScene",true));await Task.Delay(150);
        Check(await Is("!$('#hero').dataset.film&&!$('#hero').style.backgroundImage.includes('.gif')&&$('#hero').style.backgroundImage.includes('scene-summer-night.webp')"),"Live effects can be turned off independently");
        m.Prefs.Remove("wallMode");m.Prefs.Remove("liveScene");State(true);
        await core.ExecuteScriptAsync("clock=oldClock;show();clock()");
        await Task.Delay(350);
    }
}
