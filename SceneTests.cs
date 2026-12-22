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
        Check(await Is("wallpaperMode()==='auto' && films.size===27"),"Combined art schedule is the default");
        await core.ExecuteScriptAsync("""
            window.oldClock=clock;clock=(d)=>{oldClock(d);clearTimeout(sceneTimer);sceneTimer=sceneDue=0}
            window.testYear=function(month,hour,day=15){
              clock(new Date(2026,month,day,hour,15))
              const hero=$('#hero')
              window.checkArt=new Image();checkArt.src=hero.dataset.art
              window.checkFilm=films.get(hero.dataset.art)
            }
            window.yearFrame=(el,key)=>{
              const file='life-'+key+'.gif'
              const canvas=el.querySelector(':scope > canvas.film')
              return checkFilm===file&&(motionOK()?el.dataset.film===file&&
                (canvas?canvas.width===1536&&canvas.height===512:getComputedStyle(el).backgroundImage.includes(file)):!el.dataset.film)
            }
            """);
        Check(await Is("""
            [new Date(2026,11,30,23,59,59),new Date(2026,11,31,0),new Date(2027,0,1,23,59,59),new Date(2027,0,2,0)]
              .map(d=>wallKey(d.getHours(),d)).join(',')==='winter-night,newyear,newyear,winter-night'
            """),"New Year starts Dec 31 and ends before Jan 2 at local midnight");
        Check(await Is("""
            [2027,2028].every(y=>{
              let days=[]
              for(let d=new Date(y,0,1,12);d.getFullYear()===y;d.setDate(d.getDate()+1)){
                let k=wallKey(12,d)
                if(holidays.some(h=>h.key===k))days.push((d.getMonth()+1)*100+d.getDate()+'-'+k)
              }
              return days.join(',')==='101-newyear,107-christmas,214-valentine,308-march,412-cosmos,501-mayday,601-carnival,707-kupala,901-knowledge,1011-birthday,1031-halloween,1225-christmas,1231-newyear'
            })
            """),"Holiday calendar in ordinary and leap years");
        Check(await Is("""
            holidays.every(h=>h.days.every(k=>{
              const m=Math.floor(k/100)-1,d=k%100
              return [0,23].every(t=>wallKey(t,new Date(2028,m,d,t, t?59:0,t?59:0))===h.key)
            }))
            """),"Every holiday starts at midnight and lasts the entire local day");
        await core.ExecuteScriptAsync("show('menu')");
        foreach(var (month,day,key) in new[]{(11,31,"newyear"),(0,7,"christmas"),(1,14,"valentine"),(2,8,"march"),
            (3,12,"cosmos"),(4,1,"mayday"),(5,1,"carnival"),(6,7,"kupala"),(8,1,"knowledge"),(9,11,"birthday"),(9,31,"halloween")}){
            await core.ExecuteScriptAsync($"testYear({month},19,{day})");
            string ready=$"checkArt.complete&&checkArt.naturalWidth===2172&&yearFrame($('#hero'),'{key}')&&yearFrame($('#menuScene'),'{key}')";
            for(int i=0;i<180&&!await Is(ready);i++)await Task.Delay(50);
            Check(ValidFilm(key)&&await Is(ready),"Holiday artwork and synchronized looping GIF for "+key);
            Check(await Is($"$('#menuScene strong').innerText===t(...holidays.find(h=>h.key==='{key}').greeting) && $('#talk').innerText.trim()===$('#menuScene strong').innerText"),"Holiday greeting for "+key);
            if(key is "cosmos" or "christmas" or "birthday")
                Check(await Is("!document.querySelector('.seasonFX i')"),"No duplicate seasonal particles on "+key);
            if(key is "knowledge" or "birthday"){
                await core.ExecuteScriptAsync($"show();testYear({month},19,{day})");
                await Task.Delay(760);await Shot("banner-"+key);
                await core.ExecuteScriptAsync($"show('menu');testYear({month},19,{day})");
            }
            if(capture||key=="newyear"){
                await Task.Delay(750);
                await Shot("holiday-"+key);
            }
        }
        Check(await Is("""
            [new Date(2027,9,10,23,59,59),new Date(2027,9,11),new Date(2027,9,11,23,59,59),new Date(2027,9,12)]
              .map(d=>wallKey(d.getHours(),d)).join(',')==='autumn-night,birthday,birthday,autumn-night'
            """),"Birthday occupies only October 11 in local time");
        await core.ExecuteScriptAsync("show();S.guest=true;show('menu')");
        foreach(var (hour,minute,variant) in new[]{(21,59,"dusk"),(22,0,"midnight"),(0,0,"midnight"),(5,59,"midnight"),(6,0,"dusk")}){
            await core.ExecuteScriptAsync($"clock(new Date(2026,9,11,{hour},{minute}));window.checkArt=new Image();checkArt.src=$('#hero').dataset.art");
            for(int i=0;i<60&&!await Is("checkArt.complete");i++)await Task.Delay(50);
            Check(await Is($"checkArt.naturalWidth===2172&&checkArt.naturalHeight===724&&$('#hero').dataset.art==='inc-{variant}.webp'&&$('#menuScene').dataset.art===$('#hero').dataset.art&&!$('#hero').dataset.film"),
                $"Private artwork overrides holidays at {hour:D2}:{minute:D2}");
            if(hour is 22 or 6){
                await core.ExecuteScriptAsync($"show();clock(new Date(2026,9,11,{hour},{minute}))");
                await Task.Delay(700);await Shot("private-"+variant);
                await core.ExecuteScriptAsync("show('menu')");
            }
        }
        await core.ExecuteScriptAsync("S.guest=false;show('appearance');$('.holidayGrid').scrollIntoView({block:'center'})");
        for(int i=0;i<60&&!await Is("[...document.querySelectorAll('.holidayTile img')].every(x=>x.naturalWidth===444)");i++)await Task.Delay(50);
        Check(await Is("document.querySelectorAll('.holidayTile small').length===11&&[...document.querySelectorAll('.holidayTile img')].every(x=>x.naturalWidth===444)"),"Holiday picker includes all thumbnails and dates");
        await Task.Delay(330);await Shot("holiday-picker");
        await core.ExecuteScriptAsync("$('[data-pref=holidays]').click()");
        await Until(()=>m.Get("holidays")=="0");await Task.Delay(180);
        Check(await Is("sceneSource(8,new Date(2026,11,31))==='scene-winter-morning.webp'"),"Holiday calendar switch returns to seasonal schedule");
        Check(await Is("holidays.every(h=>h.days.every(k=>!holidays.some(x=>x.key===wallKey(8,new Date(2028,Math.floor(k/100)-1,k%100,8)))))"),"Disabling the calendar skips every holiday");
        await core.ExecuteScriptAsync("$('.holidayTile[data-v=birthday]').click()");
        await Until(()=>m.Get("wallMode")=="birthday");await Task.Delay(220);
        Check(await Is("sceneSource(8,new Date(2026,8,1))==='scene-birthday.webp'"),"Pin birthday outside October with calendar disabled");
        await core.ExecuteScriptAsync("$('.holidayTile[data-v=cosmos]').click()");
        await Until(()=>m.Get("wallMode")=="cosmos");await Task.Delay(180);
        Check(await Is("sceneSource(9,new Date(2027,0,1))==='scene-cosmos.webp'"),"A new holiday can be pinned outside its date");
        await core.ExecuteScriptAsync("$('.holidayTile[data-v=newyear]').click()");
        await Until(()=>m.Get("wallMode")=="newyear");await Task.Delay(180);
        Check(await Is("sceneSource(14,new Date(2027,6,1))==='scene-newyear.webp'"),"Pinned holiday works year-round even with calendar disabled");
        m.Prefs.Remove("holidays");m.Prefs.Remove("wallMode");State(true);
        await Task.Delay(200);
        await core.ExecuteScriptAsync("show();testYear(3,8)");
        Check(await Is("!motionOK()||getComputedStyle($('.seasonFX .swallow')).animationName==='glide'"),"Daytime animated flight");
        await core.ExecuteScriptAsync("testYear(3,23)");
        Check(await Is("!motionOK()||getComputedStyle($('.seasonFX .meteor')).animationName==='meteor'"),"Nighttime animated sky");
        foreach(var (month,season) in new[]{(3,"spring"),(6,"summer"),(9,"autumn"),(11,"winter")}){
            foreach(var (hour,part) in new[]{(8,"morning"),(14,"day"),(19,"evening"),(23,"night")}){
                var key=season+"-"+part;
                var file=key=="spring-morning"?"morning":key;
                await core.ExecuteScriptAsync($"testYear({month},{hour})");
                for(int i=0;i<220;i++){
                    await Task.Delay(50);
                    if(await Is($"checkArt.complete&&checkArt.naturalWidth>1800&&yearFrame($('#hero'),'{key}')"))break;
                }
                Check(await Is($"checkArt.naturalWidth>1800 && $('#hero').dataset.art==='scene-{file}.webp' && document.body.dataset.season==='{season}' && document.body.dataset.tone==='{part}'"),"Decoded and selected "+key);
                bool valid=ValidFilm(key),visible=await Is($"yearFrame($('#hero'),'{key}')");
                if(!visible||!valid)Program.Report("GIF "+key+" structure="+valid+" "+await core.ExecuteScriptAsync("JSON.stringify([checkFilm,document.hidden,$('#hero').dataset,getComputedStyle($('#hero')).backgroundImage])"));
                Check(valid&&visible,"Decoded looping 8-second GIF for "+key);
                if(capture){
                    await Task.Delay(750);
                    await Shot(key+"-film");
                    if(key=="spring-morning"){await Task.Delay(470);await Shot("spring-motion");}
                }
            }
        }
        await core.ExecuteScriptAsync("show('menu');testYear(3,8)");
        for(int i=0;i<120&&!await Is("yearFrame($('#menuScene'),'spring-morning')&&yearFrame($('#hero'),'spring-morning')");i++)await Task.Delay(50);
        Check(await Is("yearFrame($('#menuScene'),'spring-morning')&&yearFrame($('#hero'),'spring-morning')"),"Animated spring morning in menu and hero");
        if(await Is("motionOK() && 'ImageDecoder' in window && gifPlayback.position()!==undefined")){
            Check(await Is("!!$('#hero > canvas.film')&&!!$('#menuScene > canvas.film')"),"Both surfaces use the original GIF decoder");
            var before=await core.ExecuteScriptAsync("gifPlayback.position()");
            await Task.Delay(540);
            var after=await core.ExecuteScriptAsync("gifPlayback.position()");
            Check(before!=after,"Original GIF frames advance during playback");
        }
        if(capture)await Shot("year-menu");
        await core.ExecuteScriptAsync("show('appearance');document.querySelector('[data-cmd=wallSeason][data-v=summer]').click()");
        if(capture){await Task.Delay(750);await Shot("year-picker");}
        await core.ExecuteScriptAsync("document.querySelector('[data-cmd=scene][data-v=summer-night]').click()");
        await Until(()=>m.Get("wallMode")=="summer-night");await Task.Delay(150);
        Check(await Is("sceneSource(8,new Date(2026,0,1))==='scene-summer-night.webp'&&seasonFor(new Date(2026,0,1))==='summer'"),"Pinned season and time override the date");
        await core.ExecuteScriptAsync("post('pref','0','liveScene')");
        await Until(()=>!m.On("liveScene",true));await Task.Delay(150);
        Check(await Is("!$('#hero').dataset.film&&!$('#hero > canvas.film')&&!$('#hero').style.backgroundImage.includes('.gif')&&$('#hero').style.backgroundImage.includes('scene-summer-night.webp')"),"Live effects can be turned off independently");
        m.Prefs.Remove("wallMode");m.Prefs.Remove("liveScene");State(true);
        await core.ExecuteScriptAsync("clock=oldClock;show();clock()");
        await Task.Delay(350);
    }
}
