using System.Runtime.InteropServices;
using System.Text;
using Timer=System.Windows.Forms.Timer;
namespace Ayana;

internal sealed partial class Browser
{
    // Native Chromium PiP has no HTML controls surface. Anchor a no-activate control
    // to the topmost player belonging to this WebView2 runtime.
    delegate bool WindowVisitor(IntPtr hwnd,IntPtr data);
    [DllImport("user32.dll")]static extern bool EnumWindows(WindowVisitor visitor,IntPtr data);
    [DllImport("user32.dll")]static extern uint GetWindowThreadProcessId(IntPtr hwnd,out uint pid);
    [DllImport("user32.dll")]static extern bool IsWindowVisible(IntPtr hwnd);
    [DllImport("user32.dll",CharSet=CharSet.Unicode)]static extern int GetClassName(IntPtr hwnd,StringBuilder buffer,int length);
    [DllImport("user32.dll",EntryPoint="GetWindowLongW")]static extern int PlayerStyle(IntPtr hwnd,int index);
    [StructLayout(LayoutKind.Sequential)]struct PlayerBounds{public int Left,Top,Right,Bottom;}
    [DllImport("user32.dll",EntryPoint="GetWindowRect")]static extern bool PlayerRect(IntPtr hwnd,out PlayerBounds rect);
    static bool PlayerPosition(IntPtr hwnd,uint pid,out Rectangle rect){
        rect=Rectangle.Empty;
        if(!IsWindowVisible(hwnd)||!PlayerRect(hwnd,out var r))return false;
        GetWindowThreadProcessId(hwnd,out uint process);
        if(process!=pid||r.Right-r.Left<105||r.Bottom-r.Top<54||(PlayerStyle(hwnd,-20)&8)==0)return false;
        var name=new StringBuilder(80);
        GetClassName(hwnd,name,80);
        if(!name.ToString().StartsWith("Chrome_WidgetWin_",StringComparison.Ordinal))return false;
        rect=Rectangle.FromLTRB(r.Left,r.Top,r.Right,r.Bottom);
        return true;
    }
    static IntPtr FindPlayer(uint pid){
        IntPtr found=IntPtr.Zero;
        EnumWindows((hwnd,data)=>{
            if(!PlayerPosition(hwnd,pid,out _))return true;
            found=hwnd;return false;
        },IntPtr.Zero);
        return found;
    }
    sealed class SoundBar:Form{
        protected override bool ShowWithoutActivation=>true;
        protected override CreateParams CreateParams{
            get{var p=base.CreateParams;p.ExStyle|=0x08000080;return p;}
        }
        public SoundBar(Color color,Action<int> change,string label){
            Text=AccessibleName=label;BackColor=Color.FromArgb(32,29,39);ForeColor=Color.White;
            DoubleBuffered=true;FormBorderStyle=FormBorderStyle.None;ShowInTaskbar=false;
            StartPosition=FormStartPosition.Manual;TopMost=true;
            void Slide(int x)=>change(Math.Clamp((int)Math.Round(100.0*(x-Height)/(Width-Height*2.35)),0,100));
            MouseDown+=(_,e)=>{
                if(e.Button!=MouseButtons.Left)return;
                if(e.X<Height){change(Level>0?0:last);return;}
                dragging=true;Capture=true;Slide(e.X);
            };
            MouseMove+=(_,e)=>{if(dragging&&Capture)Slide(e.X);};
            MouseCaptureChanged+=(_,_)=>dragging=false;
            MouseUp+=(_,_)=>{dragging=false;Capture=false;};
            MouseWheel+=(_,e)=>change(Math.Clamp(Level+Math.Sign(e.Delta)*5,0,100));
            Resize+=(_,_)=>Invalidate();
            tint=color;
        }
        readonly Color tint;
        bool dragging;
        int last=70;
        public int Level{get;private set;}
        public void UpdateLevel(int value){
            if(value==Level)return;
            Level=value;if(value>0)last=value;Invalidate();
        }
        protected override void OnPaint(PaintEventArgs e){
            var g=e.Graphics;g.SmoothingMode=System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            int h=Height,y=h/2,x=h,end=Width-h*135/100,thumb=x+(end-x)*Level/100;
            using var brush=new SolidBrush(tint);
            using var pen=new Pen(tint,Math.Max(2,h/8));
            using var line=new Pen(Color.White,Math.Max(1,h/18));
            g.FillPolygon(Brushes.White,new Point[]{new(h/5,y-h/10),new(h/3,y-h/10),new(h/2,h/4),new(h/2,3*h/4),new(h/3,y+h/10),new(h/5,y+h/10)});
            if(Level>0)g.DrawArc(line,h/3,y-h/5,h/2,2*h/5,-62,124);
            else g.DrawLine(line,h/6,3*h/4,3*h/4,h/4);
            g.DrawLine(Pens.Gray,x,y,end,y);g.DrawLine(pen,x,y,thumb,y);
            g.FillEllipse(brush,thumb-h/6,y-h/6,h/3,h/3);
            TextRenderer.DrawText(g,Level+"%",Font,new Rectangle(end+h/8,0,Width-end-h/8,h),ForeColor,TextFormatFlags.VerticalCenter|TextFormatFlags.HorizontalCenter|TextFormatFlags.NoPadding);
        }
    }
    SoundBar? soundBar;
    Timer? soundWatch;
    IntPtr playerHwnd;
    int soundSerial,level;
    void CloseVolume(){
        soundSerial++;soundWatch?.Dispose();soundWatch=null;soundBar?.Dispose();soundBar=null;playerHwnd=IntPtr.Zero;
    }
    void StartVolume(){
        CloseVolume();
        if(miniPage?.Core is not {} core||closing)return;
        var pid=core.BrowserProcessId;
        soundWatch=new(){Interval=125};
        soundWatch.Tick+=(_,_)=>{
            if(!IsLive||miniPage?.Core!=core||!PlayerPosition(playerHwnd,pid,out var rect)){
                soundBar?.Hide();return;
            }
            if(!rect.Contains(Cursor.Position)&&soundBar?.Capture!=true){soundBar?.Hide();return;}
            if(Program.Test)return;
            soundBar??=new SoundBar(usedTint,SetVolume,T("Громкость мини-плеера","Player volume"));
            var scale=DeviceDpi/96f;
            int width=Math.Min(rect.Width-12,(int)(176*scale)),height=Math.Min((int)(30*scale),rect.Height/3);
            soundBar.Bounds=new Rectangle(rect.Left+6,rect.Bottom-height-7,width,height);
            soundBar.UpdateLevel(level);
            if(!soundBar.Visible)soundBar.Show();
        };
        soundWatch.Start();
        _=ReadVolume();
    }
    async Task ReadVolume(){
        if(miniPage?.Core is not {} core||soundWatch==null)return;
        int token=soundSerial;
        var pid=core.BrowserProcessId;
        if(!PlayerPosition(playerHwnd,pid,out _))playerHwnd=FindPlayer(pid);
        var result=await VideoEval(core,miniFrame,"(()=>{const v=document.pictureInPictureElement;return v?Math.round(v.muted?0:v.volume*100):-1})()");
        if(token!=soundSerial||miniPage?.Core!=core||!int.TryParse(result,out int n)||n is <0 or >100)return;
        level=core.IsMuted?0:n;
        soundBar?.UpdateLevel(level);
        Send(new{kind="volume",level});
    }
    void SetVolume(int n){
        if(n is <0 or >100||miniPage?.Core is not {} core||soundWatch==null)return;
        soundSerial++;level=n;
        if(n>0&&core.IsMuted&&!miniPage.MediaHeld)core.IsMuted=false;
        _=VideoEval(core,miniFrame,"(()=>{const v=document.pictureInPictureElement;if(v){v.volume="+n+"/100;v.muted="+(n==0?"true":"false")+"}})()");
        soundBar?.UpdateLevel(n);Send(new{kind="volume",level});
    }
}
