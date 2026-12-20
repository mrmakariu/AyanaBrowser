using System.Diagnostics;
using System.IO.Pipes;
using Microsoft.Win32;
using System.Media;
using System.Runtime.InteropServices;
namespace Ayana;

internal static class DefaultBrowser
{
    const string Name="AyanaBrowser";
    const string ProgId=Name+".URL";
    const string Client=@"Software\Clients\StartMenuInternet\"+Name;
    const string Classes=@"Software\Classes\"+ProgId;
    [DllImport("shell32.dll")]static extern void SHChangeNotify(int id,uint flags,IntPtr item1,IntPtr item2);
    internal static void Register(){
        string exe="\""+Application.ExecutablePath+"\"";
        var changed=false;
        void Set(string key,string name,string value){
            using var k=Registry.CurrentUser.CreateSubKey(key);
            if(k.GetValue(name) as string==value)return;
            k.SetValue(name,value);changed=true;
        }
        Set(Classes,"","AyanaBrowser URL");
        Set(Classes,"URL Protocol","");
        Set(Classes+@"\DefaultIcon","",exe+",0");
        Set(Classes+@"\shell\open\command","",exe+" --open \"%1\"");
        Set(Client,"",Name);
        Set(Client+@"\DefaultIcon","",exe+",0");
        Set(Client+@"\shell\open\command","",exe);
        var cap=Client+@"\Capabilities";
        Set(cap,"ApplicationName",Name);
        Set(cap,"ApplicationDescription","AyanaBrowser · Web browser");
        Set(cap,"ApplicationIcon",exe+",0");
        Set(cap+@"\Startmenu","StartMenuInternet",Name);
        foreach(var scheme in new[]{"http","https"})Set(cap+@"\URLAssociations",scheme,ProgId);
        Set(@"Software\RegisteredApplications",Name,cap);
        if(changed)SHChangeNotify(0x08000000,0,IntPtr.Zero,IntPtr.Zero);
    }
    internal static bool IsDefault(){
        try{
            return new[]{"http","https"}.All(s=>Registry.GetValue(
                @"HKEY_CURRENT_USER\Software\Microsoft\Windows\Shell\Associations\UrlAssociations\"+s+@"\UserChoice","ProgId",null) as string==ProgId);
        }catch{return false;}
    }
    internal static void Choose(){
        Register();
        Process.Start(new ProcessStartInfo("ms-settings:defaultapps"+(OperatingSystem.IsWindowsVersionAtLeast(10,0,22621)?"?registeredAppUser="+Name:"")){UseShellExecute=true});
    }
    internal static string Url(string[] args){
        var s=args switch{["--open",var address]=>address,[var address]=>address,_=>""};
        return s.Length<=16000&&!s.Any(char.IsControl)&&Addresses.Http(s)?new Uri(s).AbsoluteUri:"";
    }
    internal static bool Forward(string pipe,string address){
        try{
            using var channel=new NamedPipeClientStream(".",pipe,PipeDirection.Out,PipeOptions.CurrentUserOnly);
            channel.Connect(4000);
            using var writer=new StreamWriter(channel);
            writer.WriteLine(address);return true;
        }catch{return false;}
    }
    internal static async Task Listen(string pipe){
        while(true){
            try{
                await using var channel=new NamedPipeServerStream(pipe,PipeDirection.In,1,PipeTransmissionMode.Byte,PipeOptions.Asynchronous|PipeOptions.CurrentUserOnly);
                await channel.WaitForConnectionAsync();
                using var limit=new CancellationTokenSource(4000);
                using var reader=new StreamReader(channel);
                var input=new char[16003];
                int n=await reader.ReadBlockAsync(input.AsMemory(),limit.Token);
                string url=Url([new string(input,0,n).TrimEnd('\r','\n')]);
                if(url!=""){
                    var target=Program.Windows.Values.LastOrDefault(x=>x.ContainsFocus&&!x.IsGuest)??Program.Windows.Values.FirstOrDefault(x=>!x.IsGuest)??Program.Windows.Values.FirstOrDefault();
                    target?.External(url);
                }
            }catch{await Task.Delay(300);}
        }
    }
}

internal sealed partial class Browser
{
    internal bool IsGuest=>guest;
    bool chosen=DefaultBrowser.IsDefault(),snooze;
    readonly Queue<string> pendingLinks=new();
    internal void External(string url){
        if(!IsLive){pendingLinks.Enqueue(url);return;}
        if(WindowState==FormWindowState.Minimized)WindowState=FormWindowState.Normal;
        Activate();New(url);
    }
    protected override void OnActivated(EventArgs e){
        base.OnActivated(e);
        if(IsLive&&!Program.Test){chosen=DefaultBrowser.IsDefault();State();}
    }

    internal static MemoryStream Chime(bool open){
        const int rate=24000,count=4200;
        var stream=new MemoryStream();
        using var writer=new BinaryWriter(stream,System.Text.Encoding.ASCII,true);
        writer.Write("RIFF"u8);writer.Write(36+count*2);writer.Write("WAVEfmt "u8);
        writer.Write(16);writer.Write((short)1);writer.Write((short)1);writer.Write(rate);writer.Write(rate*2);writer.Write((short)2);writer.Write((short)16);
        writer.Write("data"u8);writer.Write(count*2);
        double Note(double t,double f)=>t<0?0:Math.Sin(Math.Tau*f*t)*Math.Min(1,t*280)*Math.Exp(-30*t);
        for(int i=0;i<count;i++){
            double t=i/(double)rate;
            var wave=Note(t,open?660:784)+.88*Note(t-.042,open?988:523);
            writer.Write((short)(wave*3300*Math.Min(1,(count-i)/300d)));
        }
        stream.Position=0;return stream;
    }
    static readonly Lazy<SoundPlayer> up=new(()=>new(Chime(true))),down=new(()=>new(Chime(false)));
    bool SoundEnabled(bool opening)=>m.On("tabSound",true)&&m.On(opening?"soundOpen":"soundClose",true);
    void TabSound(bool opening){
        if(Program.Test||!SoundEnabled(opening))return;
        try{(opening?up:down).Value.Play();}catch{}
    }
}
