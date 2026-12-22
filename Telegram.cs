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
    const string TelegramHome="https://web.telegram.org/a/";
    Page? telegramPage;
    bool KeepTelegram=>!guest&&m.On("backgroundTelegram",true);
    Page? InboxPage()=>telegramPage??m.Tabs.FirstOrDefault(x=>IsTelegram(x.Url)&&x.Core!=null);
    // A one-shot, user-requested preview of rows already loaded by Telegram Web.
    // Never open a chat, fetch more history or retain previews in the profile.
    async Task PreviewInbox(string request){
        var page=InboxPage();
        string[][] rows=[];
        if(page?.Core is {} c&&IsTelegram(c.Source)&&page.Error==""){
            try{
                var result=await c.ExecuteScriptAsync("""
                  (()=>{
                    if(location.origin!=='https://web.telegram.org')return []
                    const list=document.querySelector('#LeftColumn .chat-list,#column-left .chatlist')
                    if(!list)return []
                    const output=[],seen=new Set()
                    for(const badge of list.querySelectorAll('[data-testid="chat-unread"],.unread-count,.UnreadCount,.badge-unread,.unread,.Badge,.badge')){
                      if(!badge.getClientRects().length||!badge.matches('[data-testid="chat-unread"]')&&!/^\s*\d+[KМMК+]?\s*$/i.test(badge.textContent))continue
                      const row=badge.closest('.Chat,.chat-item-clickable,.chatlist-chat,.ListItem,[data-peer-id]')
                      if(!row||seen.has(row)||row.querySelector('.draft,.is-draft'))continue
                      seen.add(row)
                      const read=(selector,limit)=>row.querySelector(selector)?.textContent?.trim().slice(0,limit)||''
                      const name=read('.fullName,.full-name,.peer-title,.chat-title,.title',72)
                      const message=read('.last-message,.last-message-wrapper,.subtitle .message,.dialog-subtitle .message,.user-last-message,.message',130)
                      if(name&&message)output.push([name,message])
                      if(output.length===3)break
                    }
                    return output
                  })()
                  """);
                if(page==InboxPage()&&page.Core==c&&IsTelegram(c.Source)&&result.Length<=6000)
                    rows=System.Text.Json.JsonSerializer.Deserialize<string[][]>(result)??[];
            }catch(Exception e)when(e is InvalidOperationException or COMException or System.Text.Json.JsonException){}
        }
        if(IsLive)Send(new{kind="inboxPreview",request,rows});
    }
    bool readingInbox;
    async Task InboxStatus(){
        if(readingInbox)return;
        readingInbox=true;
        try{
            var page=InboxPage();
            // Only a pinned widget may start a hidden Telegram session.
            if(page==null&&KeepTelegram&&new[]{"menuWidgets","quickWidgets"}.Any(k=>m.Get(k,"").Split(',').Contains("telegram"))){
                page=telegramPage=new Page{Url=TelegramHome,Space=m.Space};
                await LoadPage(page,false);
            }
            int? count=null;
            if(page?.Core is {} c&&IsTelegram(c.Source)&&page.Error==""){
                // Background checks only return a numeric counter.
                var value=await c.ExecuteScriptAsync("""
                  (()=>{
                    if(location.origin!=='https://web.telegram.org')return null
                    const title=document.title.match(/^\s*\(([\d\s,]+)\+?\)/)
                    if(title)return Number(title[1].replace(/\D/g,''))
                    const all=document.querySelector('#LeftColumn .Tab:first-child .badge,.folders-tabs .menu-horizontal-div-item:first-child .badge')
                    const n=all?.textContent?.trim()
                    if(n&&/^\d+$/.test(n))return Number(n)
                    const list=document.querySelector('#LeftColumn .chat-list,#column-left .chatlist')
                    if(!list)return null
                    return [...list.querySelectorAll('[data-testid="chat-unread"],.unread-count,.UnreadCount,.badge-unread,.unread,.Badge,.badge')]
                      .filter(b=>b.getClientRects().length&&/^\d+$/.test(b.textContent.trim()))
                      .reduce((n,b)=>n+Number(b.textContent),0)
                  })()
                  """);
                if(page.Core==c&&IsTelegram(c.Source)&&int.TryParse(value,out int n)&&n>=0)count=n;
            }
            if(IsLive)Send(new{kind="inbox",count,busy=page?.Busy==true});
        }catch(Exception e)when(e is InvalidOperationException or COMException){
            if(IsLive)Send(new{kind="inbox",busy=false});
        }finally{readingInbox=false;}
    }
    void StopTelegram(){
        var old=telegramPage;telegramPage=null;
        if(old==null)return;
        if(sidePage==old){sidePage=null;Send(new{kind="closeSide"});}
        old.Drop();
    }
    void LayoutTelegram(){
        if(telegramPage?.View is not {} view)return;
        bool visible=sidePage==telegramPage&&sideBox.Width>0&&sideBox.Height>0&&telegramPage.Error=="";
        if(visible){
            if(view.Bounds!=sideBox)view.Bounds=sideBox;
            if(!view.Visible)view.BringToFront();
        }
        if(view.Visible!=visible)view.Visible=visible;
    }
    async Task TelegramSide(){
        var page=telegramPage??m.Tabs.FirstOrDefault(x=>IsTelegram(x.Url)&&x.Space==m.Space);
        if(page==Active||page!=null&&page==Other){Send(new{kind="closeSide"});return;}
        if(page==null)page=telegramPage=new Page{Url=TelegramHome,Space=m.Space};
        if(page.Error!=""&&!page.Busy){page.Drop();page.Error="";}
        sidePage=page;page.Space=m.Space;
        LayoutViews();await LoadPage(page,false);
    }
    void OpenTelegram(Page? requested=null){
        var page=requested??telegramPage??m.Tabs.FirstOrDefault(x=>IsTelegram(x.Url));
        if(page==null){New(TelegramHome);return;}
        if(page==sidePage){sidePage=null;Send(new{kind="closeSide"});}
        if(page==telegramPage){
            telegramPage=null;
            page.Space=m.Space;
            if(page.View!=null)page.View.Visible=false;
            m.Tabs.Add(page);
        }
        SelectPage(page);
    }
    void ParkTelegram(Page page){
        if(telegramPage!=null&&telegramPage!=page)StopTelegram();
        telegramPage=page;
        exiting.Remove(page);SetMemory(page,false);
        page.Pin=false;page.Group="";
        if(page.View is {} view){
            if(page.Sleeping){page.Core?.Resume();page.Sleeping=false;}
            view.Visible=false;view.Region=null;view.Tag=null;
        }
    }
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
        var target=page.Core==source&&IsTelegram(page.Url)&&(page==telegramPage||m.Tabs.Contains(page))?page:null;
        if(WindowState==FormWindowState.Minimized)WindowState=FormWindowState.Normal;
        Show();Activate();
        OpenTelegram(target);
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
