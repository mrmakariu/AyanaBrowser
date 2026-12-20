using System.Drawing.Drawing2D;
using Microsoft.Web.WebView2.Core;
namespace Ayana;

// A native owner keeps decisions, permission prompts and passwords outside all web documents.
internal sealed class AyanaDialog : Form
{
    readonly Color background,foreground,muted,edge,field,accent,ink;
    readonly float scale;
    readonly int w;
    int y;
    readonly Button submit,back;
    readonly TextBox? entry;
    readonly CheckBox? remember;
    bool explicitDecision;
    internal bool Remember=>explicitDecision&&remember?.Checked==true;
    internal string Value=>entry?.Text??"";
    internal bool Masked=>entry?.UseSystemPasswordChar==true;
    static readonly Lazy<Bitmap?> Face=new(()=>{
        try{using var icon=Icon.ExtractAssociatedIcon(Application.ExecutablePath);return icon?.ToBitmap();}catch{return null;}
    });
    int D(int units)=>(int)Math.Round(units*scale);
    Font Type(int size,bool bold=false)=>new("Segoe UI",D(size),bold?FontStyle.Bold:FontStyle.Regular,GraphicsUnit.Pixel);
    static GraphicsPath Round(Rectangle r,int radius){
        var path=new GraphicsPath();
        int d=radius*2;
        path.AddArc(r.Left,r.Top,d,d,180,90);path.AddArc(r.Right-d,r.Top,d,d,270,90);
        path.AddArc(r.Right-d,r.Bottom-d,d,d,0,90);path.AddArc(r.Left,r.Bottom-d,d,d,90,90);
        path.CloseFigure();return path;
    }
    static void Corners(Control c,int r){
        using var path=Round(c.ClientRectangle,r);
        c.Region=new Region(path);
    }
    static Color Mix(Color a,Color b,int weight)=>Color.FromArgb(
        (a.R*(100-weight)+b.R*weight)/100,(a.G*(100-weight)+b.G*weight)/100,(a.B*(100-weight)+b.B*weight)/100);
    internal AyanaDialog(Form? owner,string title,string text,string accept,string? cancel,
        string? value=null,bool secret=false,string? rememberText=null,string? site=null,Model? model=null){
        DoubleBuffered=true;AutoScaleMode=AutoScaleMode.None;
        FormBorderStyle=FormBorderStyle.None;MinimizeBox=MaximizeBox=ShowInTaskbar=false;
        StartPosition=owner==null?FormStartPosition.CenterScreen:FormStartPosition.CenterParent;
        Text=title;AccessibleName=title;
        var area=owner==null?Screen.PrimaryScreen!.WorkingArea:Screen.FromControl(owner).WorkingArea;
        scale=Math.Min((owner?.DeviceDpi??DeviceDpi)/96f,Math.Min((area.Width-16)/470f,(area.Height-16)/370f));
        w=D(470);
        bool light=model?.On("light")==true;
        background=light?Color.FromArgb(255,251,254):Color.FromArgb(31,29,39);
        foreground=light?Color.FromArgb(42,31,47):Color.FromArgb(250,243,250);
        muted=Mix(foreground,background,21);edge=Mix(background,foreground,19);
        field=light?Color.FromArgb(242,236,244):Color.FromArgb(22,20,29);
        accent=light?Color.FromArgb(183,37,97):Color.FromArgb(255,146,185);
        var tint=model?.Get("accent");
        if(tint is {Length:7}&&tint[0]=='#'&&tint.Skip(1).All(Uri.IsHexDigit))accent=ColorTranslator.FromHtml(tint);
        ink=accent.R*.299+accent.G*.587+accent.B*.114>152?Color.FromArgb(32,19,32):Color.White;
        BackColor=background;ForeColor=foreground;Font=Type(14);
        var brand=new Label{Text=site==null?"AyanaBrowser":(model?.Get("lang")=="en"?"Website  •  AyanaBrowser":"Сайт  •  AyanaBrowser"),
            AutoSize=false,Bounds=new(D(75),D(22),D(310),D(32)),ForeColor=muted,BackColor=Color.Transparent,Font=Type(14,true),
            TextAlign=ContentAlignment.MiddleLeft,UseMnemonic=false};
        Controls.Add(brand);
        var close=Make("×",DialogResult.Cancel,false);
        close.AccessibleName=cancel??accept;close.Font=Type(21);close.SetBounds(w-D(56),D(21),D(32),D(32));Corners(close,D(15));
        close.TabIndex=9;
        y=D(72);
        Label Block(string caption,Font font,Color color,int max){
            var size=TextRenderer.MeasureText(caption,font,new Size(w-D(54),int.MaxValue),TextFormatFlags.NoPrefix|TextFormatFlags.WordBreak|TextFormatFlags.TextBoxControl);
            var label=new Label{Text=caption,UseMnemonic=false,BackColor=Color.Transparent,Font=font,ForeColor=color,AutoEllipsis=true,
                Bounds=new(D(25),y,w-D(50),Math.Min(max,size.Height+D(5)))};
            Controls.Add(label);y+=label.Height+D(8);return label;
        }
        Block(title,Type(21,true),foreground,D(66));
        if(site!=null){
            var origin=new TextBox{ReadOnly=true,BorderStyle=BorderStyle.None,BackColor=field,ForeColor=muted,Font=Type(13,true),
                Text=site,TabStop=false,AccessibleName="Origin",Bounds=new(D(35),y+D(8),w-D(70),D(22))};
            var box=new Panel{Bounds=new(D(25),y,w-D(50),D(34)),BackColor=field};
            origin.Location=new(D(10),D(8));box.Controls.Add(origin);Controls.Add(box);Corners(box,D(9));y+=box.Height+D(12);
        }
        if(text.Length>0){
            int available=Math.Max(D(58),Math.Min(D(230),area.Height-y-D(115)-(value!=null?D(60):0)-(rememberText!=null?D(42):0)));
            var description=Block(text,Type(15),muted,available);
            if(description.Height>=available){
                Controls.Remove(description);
                var scroller=new RichTextBox{ReadOnly=true,BorderStyle=BorderStyle.None,BackColor=background,ForeColor=muted,
                    Bounds=description.Bounds,Text=text,DetectUrls=false,Font=description.Font,ScrollBars=RichTextBoxScrollBars.Vertical,
                    WordWrap=true,TabStop=true,ShortcutsEnabled=false};
                description.Dispose();Controls.Add(scroller);
            }
        }
        if(value!=null){
            var block=new Panel{Bounds=new(D(25),y+D(4),w-D(50),D(44)),BackColor=field};
            entry=new TextBox{UseSystemPasswordChar=secret,BorderStyle=BorderStyle.None,BackColor=field,ForeColor=foreground,Text=value,
                Font=Type(16),AccessibleName=title,Bounds=new(D(13),D(11),w-D(76),D(26)),TabIndex=0,MaxLength=8192};
            block.Controls.Add(entry);Controls.Add(block);Corners(block,D(10));y+=D(56);
        }
        if(rememberText!=null){
            remember=new CheckBox{Bounds=new(D(27),y,w-D(54),D(33)),Text=rememberText,UseMnemonic=false,ForeColor=muted,TabIndex=1};
            Controls.Add(remember);y+=D(38);
        }
        y+=D(16);
        submit=Make(accept,DialogResult.OK,true);submit.TabIndex=3;
        submit.Location=new(w-D(25)-submit.Width,y);
        back=Make(cancel??"",DialogResult.Cancel,false);back.TabIndex=2;
        back.Location=new(submit.Left-back.Width-D(10),y);back.Visible=cancel!=null;
        submit.Click+=(_,_)=>explicitDecision=true;
        back.Click+=(_,_)=>explicitDecision=true;
        CancelButton=remember!=null?close:cancel!=null?back:close;
        AcceptButton=entry!=null||cancel==null?submit:back;
        ClientSize=new Size(w,y+D(66));Corners(this,D(20));
        Shown+=(_,_)=>{
            if(entry!=null){entry.Focus();entry.SelectAll();}
            else if(cancel!=null)back.Focus();else submit.Focus();
        };
    }
    Button Make(string caption,DialogResult result,bool primary){
        var b=new Button{Text=caption,Font=Type(14,true),FlatStyle=FlatStyle.Flat,UseVisualStyleBackColor=false,
            BackColor=primary?accent:Mix(background,foreground,8),ForeColor=primary?ink:foreground,Cursor=Cursors.Hand,
            DialogResult=result,Height=D(40),UseMnemonic=false,TextAlign=ContentAlignment.MiddleCenter};
        b.Width=Math.Clamp(TextRenderer.MeasureText(caption,b.Font).Width+D(32),D(104),D(203));
        b.FlatAppearance.BorderSize=0;b.FlatAppearance.MouseOverBackColor=Mix(b.BackColor,b.ForeColor,12);
        bool hover=false,pressed=false;
        b.MouseEnter+=(_,_)=>{hover=true;b.Invalidate();};
        b.MouseLeave+=(_,_)=>{hover=pressed=false;b.Invalidate();};
        b.MouseDown+=(_,_)=>{pressed=true;b.Invalidate();};
        b.MouseUp+=(_,_)=>{pressed=false;b.Invalidate();};
        b.Paint+=(_,e)=>{
            var g=e.Graphics;g.Clear(background);g.SmoothingMode=SmoothingMode.AntiAlias;
            int r=caption=="×"?D(15):D(11);
            using var shape=Round(new Rectangle(0,0,b.Width-1,b.Height-1),r);
            using var fill=new SolidBrush(pressed?Mix(b.BackColor,b.ForeColor,18):hover?b.FlatAppearance.MouseOverBackColor:b.BackColor);
            g.FillPath(fill,shape);
            if(b.Focused){
                using var ring=new Pen(Mix(b.ForeColor,b.BackColor,34),D(2));
                g.DrawPath(ring,shape);
            }
            TextRenderer.DrawText(g,caption,b.Font,b.ClientRectangle,b.ForeColor,
                TextFormatFlags.NoPrefix|TextFormatFlags.SingleLine|TextFormatFlags.VerticalCenter|TextFormatFlags.HorizontalCenter);
        };
        Controls.Add(b);return b;
    }
    protected override void OnPaint(PaintEventArgs e){
        base.OnPaint(e);
        var g=e.Graphics;g.SmoothingMode=SmoothingMode.AntiAlias;
        using var outline=Round(new Rectangle(0,0,Width-1,Height-1),D(20));
        using var stroke=new Pen(edge,Math.Max(1,D(1)));g.DrawPath(stroke,outline);
        var rect=new Rectangle(D(25),D(18),D(39),D(39));
        using var glow=new SolidBrush(Mix(background,accent,18));g.FillEllipse(glow,rect);
        using var ring=new Pen(accent,Math.Max(1,D(1)));g.DrawEllipse(ring,rect);
        if(Face.Value is Bitmap bitmap){
            var clip=g.Save();
            using var circle=Round(Rectangle.Inflate(rect,-D(1),-D(1)),D(18));
            g.SetClip(circle);g.DrawImage(bitmap,Rectangle.Inflate(rect,-D(1),-D(1)));g.Restore(clip);
        }
    }
    internal DialogResult Run(Form? owner)=>owner==null?ShowDialog():ShowDialog(owner);
    internal static void Info(Form? owner,string title,string message,Model? model=null){
        using var box=new AyanaDialog(owner,title,message,"OK",null,model:model);
        box.Run(owner);
    }
}

internal sealed partial class Browser
{
    bool Confirm(string msg,string? title=null,string? accept=null){
        using var box=new AyanaDialog(this,title??T("Подтверждение","Confirm action"),msg,
            accept??T("Продолжить","Continue"),T("Отмена","Cancel"),model:m);
        return box.Run(this)==DialogResult.OK;
    }
    bool ConfirmSave(FileDialog dialog){
        if(dialog is SaveFileDialog save)save.OverwritePrompt=false;
        if(dialog.ShowDialog(this)!=DialogResult.OK)return false;
        return dialog is not SaveFileDialog||!File.Exists(dialog.FileName)||
            Confirm(dialog.FileName,T("Заменить существующий файл?","Replace existing file?"),T("Заменить","Replace"));
    }
    static string Origin(string address){
        if(!Addresses.Http(address))return "";
        var uri=new Uri(address);
        return uri.Scheme+"://"+uri.IdnHost+(uri.IsDefaultPort?"":":"+uri.Port);
    }
    static string LimitedText(string message)=>message.Length<12000?message:message[..12000]+"…";
    void WebDialogs(CoreWebView2 core){
        core.Settings.AreDefaultScriptDialogsEnabled=false;
        core.ScriptDialogOpening+=(_,e)=>{
            var pending=e.GetDeferral();
            var origin=Origin(e.Uri);
            void Show(){
                try{
                    if(!IsLive||closing||Active.Core!=core||!Enabled||origin=="")return;
                    bool alert=e.Kind==CoreWebView2ScriptDialogKind.Alert;
                    bool input=e.Kind==CoreWebView2ScriptDialogKind.Prompt;
                    bool leaving=e.Kind==CoreWebView2ScriptDialogKind.Beforeunload;
                    var title=leaving?T("Покинуть страницу?","Leave this page?"):
                        alert?T("Сообщение сайта","Website message"):input?T("Сайт запрашивает ввод","Website input request"):T("Подтверждение на сайте","Website confirmation");
                    var text=leaving?T("Несохранённые изменения могут быть потеряны.","Unsaved changes may be lost."):LimitedText(e.Message);
                    using var box=new AyanaDialog(this,title,text,leaving?T("Покинуть","Leave"):"OK",
                        alert?null:leaving?T("Остаться","Stay"):T("Отмена","Cancel"),input?LimitedText(e.DefaultText??""):null,site:origin,model:m);
                    if(box.Run(this)!=DialogResult.OK||Active.Core!=core)return;
                    if(input)e.ResultText=box.Value;
                    e.Accept();
                }catch(Exception ex){if(Program.Test)Program.Report("FAIL web dialog "+ex.GetType().Name);}
                finally{pending.Complete();}
            }
            try{BeginInvoke(Show);}catch(InvalidOperationException){pending.Complete();}
        };
    }
    void RequestPermission(CoreWebView2 core,CoreWebView2PermissionRequestedEventArgs e){
        var deferral=e.GetDeferral();
        var origin=Origin(e.Uri);
        var request=e.PermissionKind;
        var doc=Active.NavigationId;
        void Show(){
            try{
                e.SavesInProfile=false;
                e.State=CoreWebView2PermissionState.Deny;
                if(!IsLive||closing||Active.Core!=core||Active.NavigationId!=doc||!FocusedOrActive()||origin=="")return;
                string detail=request.ToString() switch{
                    "Camera"=>T("доступ к камере","use the camera"),
                    "Microphone"=>T("доступ к микрофону","use the microphone"),
                    "Geolocation"=>T("определение местоположения","access location"),
                    "Notifications"=>T("отправку уведомлений","send notifications"),
                    "ClipboardRead"=>T("чтение буфера обмена","read the clipboard"),
                    _=>request.ToString()
                };
                using var box=new AyanaDialog(this,T("Запрос разрешения","Permission request"),
                    T("Сайт запрашивает ","This site requests permission to ")+detail+".",T("Разрешить","Allow"),T("Запретить","Deny"),
                    rememberText:guest?null:T("Запомнить выбор для этого сайта","Remember for this website"),site:origin,model:m);
                var response=box.Run(this);
                if(!IsLive||Active.Core!=core||Active.NavigationId!=doc)return;
                e.SavesInProfile=box.Remember&&!guest;
                if(response==DialogResult.OK)e.State=CoreWebView2PermissionState.Allow;
            }catch(Exception ex){if(Program.Test)Program.Report("FAIL permission "+ex.GetType().Name);}
            finally{deferral.Complete();}
        }
        try{BeginInvoke(Show);}catch(InvalidOperationException){deferral.Complete();}
    }
}
