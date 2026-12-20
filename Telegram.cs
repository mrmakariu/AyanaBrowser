using Microsoft.Web.WebView2.Core;
using System.Runtime.InteropServices;

namespace Ayana;

// Notifications originate in WebView2 after the site's notification permission check.
internal sealed class TelegramBanner:Form
{
    readonly System.Windows.Forms.Timer timer=new(){Interval=8000};
    readonly Action activate;
    internal readonly string Key;
    internal bool FromWeb;
    protected override bool ShowWithoutActivation=>true;
    protected override CreateParams CreateParams{
        get{var p=base.CreateParams;p.ExStyle|=0x08000000|0x80;return p;}
    }
    internal TelegramBanner(string tag,string title,string body,Action clicked){
        Key=tag;activate=clicked;
        StartPosition=FormStartPosition.Manual;
        FormBorderStyle=FormBorderStyle.None;ShowInTaskbar=false;TopMost=true;
        BackColor=Color.FromArgb(34,31,42);ForeColor=Color.White;Cursor=Cursors.Hand;
        int U(int n)=>n*DeviceDpi/96;
        ClientSize=new Size(U(360),U(116));
        Label Line(string value,int x,int y,int w,int h,float em,Color color,bool bold=false){
            var label=new Label{Text=value,UseMnemonic=false,AutoEllipsis=true,ForeColor=color,
                Font=new Font("Segoe UI",em,bold?FontStyle.Bold:FontStyle.Regular),Bounds=new Rectangle(U(x),U(y),U(w),U(h))};
            Controls.Add(label);return label;
        }
        var close=Line("×",326,6,30,30,15,Color.Silver);
        close.Click+=(_,_)=>Close();
        var name=Line("Telegram Web   ·   Ayana",16,11,292,22,9,Color.FromArgb(109,201,255),true);
        var heading=Line(title,16,35,327,24,10.5f,Color.White,true);
        var message=Line(body,16,62,327,45,10,Color.FromArgb(218,215,228));
        foreach(Control item in new Control[]{this,name,heading,message})item.Click+=(_,_)=>OpenChat();
        timer.Tick+=(_,_)=>Close();
        Shown+=(_,_)=>timer.Start();
        MouseEnter+=(_,_)=>timer.Stop();MouseLeave+=(_,_)=>timer.Start();
    }
    internal void OpenChat(){if(IsDisposed)return;try{activate();}finally{Close();}}
    protected override void Dispose(bool disposing){if(disposing)timer.Dispose();base.Dispose(disposing);}
}

internal sealed partial class Browser
{
    readonly List<TelegramBanner> notices=[];
    static bool IsTelegram(string? url)=>SecureHost(url,"web.telegram.org");
    void CloseNotices(){
        foreach(var n in notices.ToArray())n.Close();
    }
    void ArrangeNotices(){
        var area=Screen.FromControl(this).WorkingArea;
        int bottom=area.Bottom-16;
        foreach(var n in notices.AsEnumerable().Reverse()){
            bottom-=n.Height;
            n.Location=Program.Test?new(-25000,-25000):new(area.Right-n.Width-16,bottom);
            bottom-=10;
        }
    }
    void ActivateTelegram(Page page,CoreWebView2 source,Action report){
        if(!IsLive||closing)return;
        var target=m.Tabs.FirstOrDefault(x=>x==page&&x.Core==source&&IsTelegram(x.Url))
            ??m.Tabs.FirstOrDefault(x=>IsTelegram(x.Url));
        if(WindowState==FormWindowState.Minimized)WindowState=FormWindowState.Normal;
        Show();Activate();
        if(target!=null)SelectPage(target);
        else New("https://web.telegram.org/a/");
        report();
    }
    static void NotificationCall(Action action){
        try{action();}catch(Exception e) when(e is COMException or InvalidOperationException){}
    }
    void AttachNotifications(Page page,CoreWebView2 c){
        try{
            c.NotificationReceived+=(_,e)=>{
                if(!IsTelegram(e.SenderOrigin))return;
                e.Handled=true;
                var note=e.Notification;
                if(!IsLive||closing||guest||!m.On("telegramAlerts",true)){
                    NotificationCall(note.ReportClosed);return;
                }
                bool plain=!m.On("telegramText",true);
                string key=note.Tag??"";
                if(key!="")notices.FirstOrDefault(x=>x.Key==key)?.Close();
                while(notices.Count>=3)notices[0].Close();
                var banner=new TelegramBanner(key,plain?"Telegram":Short(note.Title,130),
                    plain?T("Новое сообщение","New message"):Short(note.Body,300),
                    ()=>ActivateTelegram(page,c,()=>NotificationCall(note.ReportClicked)));
                void Dismiss(object? sender,object args){
                    if(!banner.IsDisposed){banner.FromWeb=true;banner.Close();}
                }
                note.CloseRequested+=Dismiss;
                banner.FormClosed+=(_,_)=>{
                    notices.Remove(banner);
                    NotificationCall(()=>note.CloseRequested-=Dismiss);
                    if(!banner.FromWeb)NotificationCall(note.ReportClosed);
                    ArrangeNotices();
                };
                notices.Add(banner);ArrangeNotices();banner.Show();
                NotificationCall(note.ReportShown);
                if(!Program.Test&&!note.IsSilent&&m.On("telegramSound",false))System.Media.SystemSounds.Asterisk.Play();
            };
        }catch(NotImplementedException){/* Older runtimes retain their built-in notification UI. */}
    }
}
