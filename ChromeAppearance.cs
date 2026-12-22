using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
namespace Ayana;

internal sealed partial class Browser
{
    // Match the even-odd paths in logo.svg, including the transparent eyes.
    static byte[] RabbitIcon(Color tint){
        using var path=new GraphicsPath(FillMode.Alternate);
        path.AddBezier(22,30,15,20,9,2,14,2);
        path.AddBezier(14,2,19,1,28,16,32,25);
        path.AddBezier(32,25,36,16,45,1,50,2);
        path.AddBezier(50,2,55,2,49,20,42,30);
        path.AddBezier(42,30,49,33,54,40,54,46);
        path.AddBezier(54,46,54,55,43,61,32,61);
        path.AddBezier(32,61,21,61,10,55,10,46);
        path.AddBezier(10,46,10,40,15,33,22,30);
        path.CloseFigure();
        path.AddPolygon(new Point[]{new(18,39),new(29,45),new(26,50),new(16,44)});
        path.AddPolygon(new Point[]{new(46,39),new(35,45),new(38,50),new(48,44)});
        path.AddPolygon(new Point[]{new(29,53),new(32,56),new(35,53),new(32,51)});
        using var brush=new SolidBrush(tint);
        using var buffer=new MemoryStream();
        using var output=new BinaryWriter(buffer);
        int[] sizes=[16,20,24,32,40,48,64,128,256];
        output.Write((ushort)0);output.Write((ushort)1);output.Write((ushort)sizes.Length);
        int pos=6+16*sizes.Length;
        foreach(int size in sizes){
            using var image=new Bitmap(size,size);
            using(var g=Graphics.FromImage(image)){
                g.SmoothingMode=SmoothingMode.AntiAlias;g.PixelOffsetMode=PixelOffsetMode.HighQuality;
                g.ScaleTransform(size/64f,size/64f);g.FillPath(brush,path);
            }
            long start=buffer.Position;
            buffer.Position=pos;image.Save(buffer,ImageFormat.Png);
            int next=(int)buffer.Position;
            buffer.Position=start;
            output.Write((byte)size);output.Write((byte)size);output.Write((ushort)0);
            output.Write((ushort)1);output.Write((ushort)32);
            output.Write(next-pos);output.Write(pos);pos=next;
        }
        return buffer.ToArray();
    }
    Color usedTint;
    Icon? activeIcon;
    MemoryStream? iconData;
    void ApplyAccent(){
        var value=m.Get("accent",m.On("light")?"#b92669":"#ff92b9");
        var tint=value.Length==7&&value[0]=='#'&&value.Skip(1).All(Uri.IsHexDigit)?ColorTranslator.FromHtml(value):Color.FromArgb(255,146,185);
        if(tint==usedTint)return;
        var bytes=RabbitIcon(tint);
        var stream=new MemoryStream(bytes);
        var icon=new Icon(stream,32,32);
        Icon=icon;
        if(shortsWindow!=null)shortsWindow.Icon=icon;
        activeIcon?.Dispose();iconData?.Dispose();
        usedTint=tint;activeIcon=icon;iconData=stream;
        if(!guest&&!child&&!Program.Test){
            try{UpdateShortcut(bytes);}catch(Exception ex){System.Diagnostics.Debug.WriteLine(ex.Message);}
        }
    }
    static void UpdateShortcut(byte[] bytes){
        var link=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory),"AyanaBrowser.lnk");
        if(!File.Exists(link))return;
        object? shell=null,shortcut=null;
        try{
            shell=Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell")!);
            shortcut=((dynamic)shell!).CreateShortcut(link);
            dynamic item=shortcut!;
            if(!string.Equals((string)item.TargetPath,Application.ExecutablePath,StringComparison.OrdinalIgnoreCase))return;
            var file=Path.Combine(Program.Root,"accent.ico");
            if(File.Exists(file)&&File.ReadAllBytes(file).SequenceEqual(bytes)&&((string)item.IconLocation).StartsWith(file,StringComparison.OrdinalIgnoreCase))return;
            Program.Atomic(file,bytes);
            item.IconLocation=file+",0";item.Save();
            SHChangeNotify(0x2000,5,link,IntPtr.Zero);
        }finally{
            if(shortcut!=null)Marshal.ReleaseComObject(shortcut);
            if(shell!=null)Marshal.ReleaseComObject(shell);
        }
    }
    [DllImport("shell32.dll",CharSet=CharSet.Unicode,ExactSpelling=true)]
    static extern void SHChangeNotify(int id,uint flags,string path,IntPtr unused);

    // Native web surfaces are siblings of the shell. Their clicks never bubble to the drawer.
    readonly System.Windows.Forms.Timer outsideWatch=new(){Interval=25};
    MouseButtons previousButtons;
    void MonitorDrawer(){
        if(overlay.Width<=0||Active.Url==""&&Other==null){outsideWatch.Stop();return;}
        if(outsideWatch.Enabled)return;
        previousButtons=MouseButtons;
        outsideWatch.Tick-=CheckOutside;
        outsideWatch.Tick+=CheckOutside;
        if(!Program.Test)outsideWatch.Start();
    }
    void CheckOutside(object? sender,EventArgs args){
        var buttons=MouseButtons;
        var down=buttons&~previousButtons;
        previousButtons=buttons;
        if(down!=MouseButtons.None&&Form.ActiveForm==this&&Enabled&&IsLive)OutsidePage();
    }
    void OutsidePage()=>OutsidePage(PointToClient(Cursor.Position));
    void OutsidePage(Point point){
        if(overlay.Contains(point)||!viewport.Contains(point))return;
        if(Active.View?.Visible==true&&Active.View.Bounds.Contains(point)||
           Other?.View?.Visible==true&&Other.View.Bounds.Contains(point)||divider.Visible&&divider.Bounds.Contains(point))
            Send(new{kind="outside"});
    }
    void ReleaseAppearance(){
        outsideWatch.Dispose();activeIcon?.Dispose();iconData?.Dispose();
        CloseVolume();
    }
}
