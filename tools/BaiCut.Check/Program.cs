using BaiCut.Media.Windows;
using System.Diagnostics;
using System.Reflection;
using System.Text;

namespace BaiCut.Check;

internal static class Program
{
    internal static readonly string Version=typeof(Program).Assembly
        .GetCustomAttribute<AssemblyInformationalVersionAttribute>()!.InformationalVersion.Split('+')[0];

    [STAThread]
    private static int Main(string[] args)
    {
        ApplicationConfiguration.Initialize();
        if(args.Length==4 && args[0]=="--pattern" && args[1] is "1080" or "2160" && args[3] is "auto" or "system" &&
            Guid.TryParseExact(args[2],"N",out var id))
        {
            // A worker can only open its own new test window. It accepts
            // no input files, device names, external HWND or arbitrary paths.
            Console.OutputEncoding=new UTF8Encoding(false);
            return Worker.Run(Folder(id),args[1]=="2160",args[3]=="system");
        }
        if(args.Length!=0)return 2;
        using var mutex=new Mutex(true,@"Local\BaiCut.CompatibilityCheck",out bool first);
        if(!first){MessageBox.Show("自检已经打开。","BaiCut");return 2;}
        using var window=new CheckWindow();
        Application.Run(window);
        return 0;
    }

    internal static string Folder(Guid id)=>Path.Combine(Path.GetTempPath(),"BaiCut-Check-"+id.ToString("N"));
}

internal sealed class CheckWindow : Form
{
    private readonly Label _state=new();
    private readonly ProgressBar _progress=new();
    private readonly TextBox _report=new();
    private readonly Button _start=new(),_copy=new(),_save=new();
    private readonly CheckBox _uhd=new();
    private readonly ComboBox _gpu=new(){DropDownStyle=ComboBoxStyle.DropDownList};
    private CancellationTokenSource? _running;
    private bool _closeWhenDone;
    private readonly Color _ink=Color.FromArgb(27,27,29);

    internal CheckWindow()
    {
        SuspendLayout();
        AutoScaleDimensions=new SizeF(96,96);
        AutoScaleMode=AutoScaleMode.Dpi;
        Text="BaiCut 设备自检";
        Icon=Icon.ExtractAssociatedIcon(Environment.ProcessPath!);
        Font=new Font("Microsoft YaHei UI",10f);
        ForeColor=_ink;
        BackColor=Color.White;
        AutoScroll=true;
        FormBorderStyle=FormBorderStyle.FixedSingle;
        ClientSize=new Size(590,508);
        MaximizeBox=false;
        StartPosition=FormStartPosition.CenterScreen;

        void Place(Control control,string text,int x,int y,int w,int h)
        {
            control.Text=text;
            control.SetBounds(x,y,w,h);
            Controls.Add(control);
        }
        void ButtonStyle(Button button,bool primary=false)
        {
            button.UseVisualStyleBackColor=false;
            button.FlatStyle=FlatStyle.Flat;
            button.FlatAppearance.BorderSize=0;
            button.BackColor=primary?_ink:Color.FromArgb(241,241,243);
            button.ForeColor=primary?Color.White:_ink;
            button.Cursor=Cursors.Hand;
            button.Padding=Padding.Empty;
        }
        Place(new Label{Font=new Font(Font.FontFamily,17f,FontStyle.Bold)},"BaiCut  /  设备自检",22,17,340,39);
        Place(new Label{TextAlign=ContentAlignment.MiddleRight,ForeColor=Color.DimGray},Program.Version,345,17,220,36);
        Place(new Label{ForeColor=Color.DimGray},"只录自带测试图。不开摄像头、麦克风，不采集桌面或系统声音。",24,64,551,26);
        Place(_uhd,"加测 4K60 HEVC 录制和多轨导出",24,102,335,29);
        _gpu.Items.AddRange(["录制显卡 · 高性能优先","录制显卡 · 系统默认"]);
        _gpu.AccessibleName="录制显卡";
        Place(_gpu,"",370,102,195,30);
        _gpu.SelectedIndex=0;
        _uhd.Checked=true;
        Place(_state,"先测 1080p60。全程约 20 秒，可随时停止。",24,146,540,25);
        Place(_progress,"",25,176,540,6);
        _progress.Maximum=100;
        _report.Multiline=true;
        _report.ReadOnly=true;
        _report.ScrollBars=ScrollBars.Vertical;
        _report.BorderStyle=BorderStyle.None;
        _report.Font=new Font(Font.FontFamily,9.5f);
        _report.BackColor=Color.FromArgb(247,247,249);
        _report.ForeColor=_ink;
        var panel=new Panel{BackColor=_report.BackColor,Padding=new Padding(12,9,8,8)};
        Place(panel,"",25,199,540,205);
        _report.Dock=DockStyle.Fill;
        panel.Controls.Add(_report);
        _report.Text="结果仅在本机显示，不自动上传。\r\n\r\n可先查看报告，再决定是否分享。\r\n报告包含系统版本、显卡型号和测试数据，不含素材和文件路径。\r\n\r\n建议接通电源，关闭大型游戏和其他录屏程序后再测。";
        Place(new Label{ForeColor=Color.DimGray,Font=new Font(Font.FontFamily,9f)},"临时视频会在检查结束后清理。",25,411,540,23);
        Place(_copy,"复制报告",25,449,104,39);
        Place(_save,"另存为…",139,449,100,39);
        Place(_start,"开始自检",413,449,152,39);
        ButtonStyle(_copy);ButtonStyle(_save);ButtonStyle(_start,true);
        _save.Enabled=_copy.Enabled=false;
        _start.Click+=async(_,_)=>await ToggleAsync();
        _copy.Click+=(_,_)=>{
            try{Clipboard.SetText(_report.Text);_state.Text="已复制上面显示的文字。";}
            catch(Exception){_state.Text="剪贴板暂时不可用，请用另存为。";}
        };
        _save.Click+=(_,_)=>{
            using var picker=new SaveFileDialog{FileName="BaiCut-自检报告.txt",Filter="文本文件|*.txt",OverwritePrompt=true};
            if(picker.ShowDialog(this)!=DialogResult.OK)return;
            try{File.WriteAllText(picker.FileName,_report.Text,new UTF8Encoding(true));_state.Text="已保存本地报告。";}
            catch(Exception){_state.Text="没能保存，请换一个文件夹。";}
        };
        FormClosing+=(_,e)=>{
            if(_running==null)return;
            e.Cancel=true;
            _closeWhenDone=true;
            _running.Cancel();
        };
        AcceptButton=_start;
        ResumeLayout(false);
        PerformLayout();
    }

    private void Log(string line)=>_report.AppendText(line+Environment.NewLine);

    private async Task ToggleAsync()
    {
        if(_running!=null){_running.Cancel();return;}
        if(EditorMedia.RecordingActive){_state.Text="检测到 BaiCut 在录制，请结束录制后再测。";return;}
        using var deadline=new CancellationTokenSource(TimeSpan.FromMinutes(2));
        _running=deadline;
        _start.Text="停止检查";
        _save.Enabled=_copy.Enabled=_uhd.Enabled=_gpu.Enabled=false;
        _progress.Value=1;
        _state.Text="准备测试窗口…";
        _report.Clear();
        Log($"BaiCut {Program.Version}    Windows 构建 {Environment.OSVersion.Version.Build} · x64");
        var id=Guid.NewGuid();
        var folder=Program.Folder(id);
        bool created=false;
        using var child=new Process{StartInfo=new ProcessStartInfo(Environment.ProcessPath!){
            UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true,StandardOutputEncoding=Encoding.UTF8}};
        child.StartInfo.ArgumentList.Add("--pattern");
        child.StartInfo.ArgumentList.Add(_uhd.Checked?"2160":"1080");
        child.StartInfo.ArgumentList.Add(id.ToString("N"));
        child.StartInfo.ArgumentList.Add(_gpu.SelectedIndex==1?"system":"auto");
        Log(_gpu.SelectedIndex==1?"录制显卡 · 系统默认":"录制显卡 · 高性能优先");
        try
        {
            if(Directory.Exists(folder))throw new IOException();
            var work=Directory.CreateDirectory(folder);
            if(work.Attributes.HasFlag(FileAttributes.ReparsePoint))throw new IOException();
            created=true;
            if(!child.Start())throw new InvalidOperationException();
            try
            {
                while(await child.StandardOutput.ReadLineAsync(deadline.Token) is { } line)
                {
                    if(line.StartsWith("# ") && line.Length<160)Log(line[2..]);
                    else if(line.StartsWith("@ ") && line.Split(' ',3) is [_,var percent,var label] &&
                        int.TryParse(percent,out int value) && value is >=0 and <=100)
                    {
                        _state.Text=label;
                        _progress.Value=value;
                    }
                }
                await child.WaitForExitAsync(deadline.Token);
                _progress.Value=100;
                _state.Text=child.ExitCode==0?"检查完成，结果仅保存在这个窗口。":"部分项目未通过，请查看报告。";
                if(child.ExitCode is not (0 or 3))Log($"自检进程提前退出，代码 0x{child.ExitCode:X8}。");
            }
            finally
            {
                if(!child.HasExited)
                {
                    // Only this private child can own our temporary media.
                    try{child.Kill();}catch(InvalidOperationException){}
                    await child.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(5));
                }
            }
        }
        catch(OperationCanceledException){Log("检查已取消或超过两分钟。");_state.Text="已停止检查。";}
        catch(Exception e){Log($"自检未完成，错误 0x{e.HResult:X8}。");_state.Text="请检查可用磁盘空间和系统媒体组件。";}
        finally
        {
            if(created && !await CleanAsync(folder))Log("临时视频未能完全清理，请稍后清理 Windows 临时文件。");
            _running=null;
            _start.Text="重新检查";
            _copy.Enabled=_save.Enabled=_uhd.Enabled=_gpu.Enabled=true;
            _report.Select(0,0);
            _report.ScrollToCaret();
            if(_closeWhenDone)Close();
        }
    }

    private static async Task<bool> CleanAsync(string folder)
    {
        for(int pass=0;pass<4;pass++)
        {
            try
            {
                if(!Directory.Exists(folder))return true;
                if(File.GetAttributes(folder).HasFlag(FileAttributes.ReparsePoint))return false;
                foreach(var path in Directory.EnumerateFiles(folder,"*.mp4",SearchOption.TopDirectoryOnly))
                    if(!File.GetAttributes(path).HasFlag(FileAttributes.ReparsePoint))File.Delete(path);
                Directory.Delete(folder,false);
                return true;
            }
            catch(Exception e) when(e is IOException or UnauthorizedAccessException){await Task.Delay(150);}
        }
        return false;
    }
}
