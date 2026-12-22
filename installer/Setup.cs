using System;
using System.IO;
using System.IO.Compression;
using System.Reflection;
using System.Windows.Forms;
using System.Drawing;
using System.Diagnostics;
using System.Linq;
using System.Threading.Tasks;
using System.Security.Cryptography;

internal class Setup:Form
{
    static string Product="AyanaBrowser";
    readonly TextBox path=new TextBox();
    readonly Button go=new Button();
    readonly CheckBox link=new CheckBox();
    readonly Label state=new Label();
    bool busy;
    Setup(){
        Text=Product+" · Установка"; ClientSize=new Size(525,254);
        AutoScaleMode=AutoScaleMode.Dpi;FormBorderStyle=FormBorderStyle.FixedDialog;
        StartPosition=FormStartPosition.CenterScreen;MaximizeBox=false;
        BackColor=Color.FromArgb(29,26,34);ForeColor=Color.WhiteSmoke;Font=new Font("Segoe UI",10);
        Icon=Icon.ExtractAssociatedIcon(Application.ExecutablePath);
        var heading=new Label{Left=20,Top=15,Width=480,Height=39,Text=Product+"  0.10.10",Font=new Font("Segoe UI",18,FontStyle.Bold),ForeColor=Color.FromArgb(255,146,185)};
        state.SetBounds(23,65,480,37);state.Text="Выберите пустую папку. Для работы нужен WebView2 Runtime.";
        path.SetBounds(24,111,420,32);
        path.Text=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"Programs",Product);
        var browse=new Button{Text="…",FlatStyle=FlatStyle.Flat};browse.SetBounds(454,109,45,29);
        browse.Click+=delegate{using(var dlg=new FolderBrowserDialog{Description="Папка AyanaBrowser",SelectedPath=path.Text})if(dlg.ShowDialog()==DialogResult.OK)path.Text=dlg.SelectedPath;};
        link.SetBounds(25,149,390,28);link.Text="Создать ярлык на рабочем столе";link.Checked=true;
        go.SetBounds(335,193,164,39);go.FlatStyle=FlatStyle.Flat;go.Text="Установить";
        go.BackColor=Color.FromArgb(255,146,185);go.ForeColor=Color.FromArgb(33,22,32);
        go.Click+=async delegate{
            if(busy)return;
            var target=path.Text;
            try{
                busy=true;go.Enabled=path.Enabled=browse.Enabled=link.Enabled=false;
                state.Text="Распаковка и проверка файлов…";
                await Task.Run(delegate{Extract(target);});
                if(link.Checked){
                    string output=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory),Product+".lnk");
                    if(!File.Exists(output)){
                        dynamic shell=Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell"));
                        dynamic shortcut=shell.CreateShortcut(output);
                        shortcut.TargetPath=Path.Combine(target,Product+".exe");shortcut.WorkingDirectory=target;shortcut.Save();
                    }
                }
                busy=false;
                path.Visible=browse.Visible=link.Visible=go.Visible=false;
                heading.Text="AyanaBrowser готов";
                state.Text="Установка завершена. Открыть браузер сейчас?";
                var launch=new Button{Text="Открыть",FlatStyle=FlatStyle.Flat,BackColor=Color.FromArgb(255,146,185),ForeColor=Color.FromArgb(33,22,32)};
                var done=new Button{Text="Закрыть",FlatStyle=FlatStyle.Flat,BackColor=Color.FromArgb(53,47,60),ForeColor=ForeColor};
                launch.SetBounds(336,175,160,40);done.SetBounds(164,175,158,40);
                launch.FlatAppearance.BorderSize=done.FlatAppearance.BorderSize=0;
                launch.Click+=delegate{try{Process.Start(Path.Combine(target,Product+".exe"));Close();}catch(Exception error){state.Text=error.Message;}};
                done.Click+=delegate{Close();};
                Controls.AddRange(new Control[]{launch,done});AcceptButton=launch;CancelButton=done;done.Focus();
            }catch(Exception e){busy=false;go.Enabled=path.Enabled=browse.Enabled=link.Enabled=true;state.Text=e.Message;}
        };
        FormClosing+=delegate(object sender,FormClosingEventArgs e){e.Cancel=busy;};
        Controls.AddRange(new Control[]{heading,path,state,go,link,browse});
    }
    static void Extract(string dest){
        if(!Path.IsPathRooted(dest))throw new IOException("Введите полный путь.");
        dest=Path.GetFullPath(dest);
        if(Directory.Exists(dest)&&Directory.EnumerateFileSystemEntries(dest).Any())throw new IOException("Папка не пуста. Выберите другую папку.");
        using(var stream=Assembly.GetExecutingAssembly().GetManifestResourceStream("Payload.zip")){
            using(var sha=SHA256.Create()){
                var digest=BitConverter.ToString(sha.ComputeHash(stream)).Replace("-","");
                if(digest!=Payload.Sha256)throw new IOException("Архив повреждён.");
            }
            stream.Position=0;
            using(var zip=new ZipArchive(stream,ZipArchiveMode.Read))zip.ExtractToDirectory(dest);
        }
    }
    [STAThread] static int Main(string[] args){
        if(args.Length==2&&args[0]=="--extract"){
            try{Extract(args[1]);return 0;}catch(Exception ex){Console.Error.WriteLine(ex.Message);return 1;}
        }
        Application.EnableVisualStyles();Application.Run(new Setup());return 0;
    }
}
