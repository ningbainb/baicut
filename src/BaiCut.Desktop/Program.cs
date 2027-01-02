using System.Runtime.InteropServices;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace BaiCut.Desktop;

internal static class Program
{
    internal static string? Inspect { get; private set; }
    internal static bool Editing { get; private set; }
    internal static bool UpdateProbe { get; private set; }
    internal static int StudioMode { get; private set; }
    internal static Guid? ControlSession {get;private set;}
    internal static bool StartInBoard {get;private set;}
    internal static string? EditorPath { get; private set; }
    internal static string? EditorCheck { get; private set; }
    internal static uint FixturePid { get; private set; }
    internal static bool SurfaceCheck { get; private set; }
    internal static bool MotionCheck { get; private set; }
#if BAICUT_DIAGNOSTICS
    internal static bool LivePortraitPreview {get;private set;}
    internal static bool LiveStudioPreview { get; private set; }
#endif
    private static RecorderApp? _app;
    internal static void Trace(string s)
    {
        if (Inspect != null && !UpdateProbe) File.AppendAllText(Path.Combine(Inspect, "trace.txt"), s + Environment.NewLine);
    }

    [STAThread]
    private static int Main(string[] args)
    {
        if (args is ["--baicut-update-probe"])
        {
            // Exercise the real WinUI startup in an empty, never-saved profile. Do not
            // contend with another user's recorder, acquire input devices or show a tour.
            UpdateProbe=true;
            Inspect=Path.Combine(Path.GetTempPath(),"BaiCut-Readiness-"+Guid.NewGuid().ToString("N"));
            Environment.ExitCode=1;
        }
        if (args is [var dropped] && dropped.EndsWith(".dogscproject", StringComparison.OrdinalIgnoreCase) && Directory.Exists(dropped))
            args = ["--editor", Path.Combine(Path.GetFullPath(dropped), "project.json")];
        if (args is ["--editor",var folder] && folder.EndsWith(".dogscproject", StringComparison.OrdinalIgnoreCase) && Directory.Exists(folder))
            args = ["--editor", Path.Combine(Path.GetFullPath(folder), "project.json")];
        if(args is ["--baicut-mcp"])return Intelligence.EditorBridge.Launcher(Environment.ProcessPath!).GetAwaiter().GetResult();
        if(args is ["--agent-window",var session]&&Guid.TryParseExact(session,"N",out var control))
        {Editing=true;ControlSession=control;}
        if (args is ["--baicut-mcp", var channel]) return Intelligence.EditorBridge.Stdio(channel).GetAwaiter().GetResult();
        if (args is ["--baicut-inference"]) return Intelligence.LocalLanguageModel.Worker().GetAwaiter().GetResult();
        if (args.Length == 0 && BaiCut.Media.Windows.AppStorage.Portable &&
            string.Equals(Path.GetFileName(Environment.ProcessPath), "BaiCut.Editor.exe", StringComparison.OrdinalIgnoreCase))
            Editing = true;
#if BAICUT_DIAGNOSTICS
        if(args is ["--verify-portrait-camera",var preview] && Directory.Exists(preview))
        {
            LivePortraitPreview=true;
            Inspect=Path.GetFullPath(preview);
        }
        if (args is ["--check-studio" or "--verify-studio-preview",var check] && Directory.Exists(check))
        {
            LiveStudioPreview=args[0]=="--verify-studio-preview";
            Editing=true;
            StudioMode=1;
            Inspect=Path.GetFullPath(check);
            Environment.SetEnvironmentVariable(StudioRequest.Variable,null);
        }
#endif
        if (args.Length > 0 && args[0] == "--check-editor")
        {
#if BAICUT_DIAGNOSTICS
            if (args.Length != 2 || !Directory.Exists(args[1])) return 2;
            Inspect = EditorCheck = Path.GetFullPath(args[1]);
            Editing = true;
#else
            return 2;
#endif
        }
        else if (args.Length > 0 && args[0] == "--editor")
        {
            Editing = true;
            if (args is ["--editor", "--camera-studio"]) StudioMode = 1;
            else if (args is ["--editor", "--camera-device"]) StudioMode = 2;
            else if(args is ["--editor","--board",var board]){StartInBoard=true;EditorPath=board;}
            else if (args.Length == 2) EditorPath = args[1];
        }
        else if (!UpdateProbe && args.Length == 1 && File.Exists(args[0]))
        {
            Editing = true;
            EditorPath = Path.GetFullPath(args[0]);
        }
        if (args.Length > 0 && args[0] is "--check-ui" or "--check-actions" or "--check-surface")
        {
#if BAICUT_DIAGNOSTICS
            if (args.Length < 2 || !Directory.Exists(args[1])) return 2;
            if (args[0] == "--check-actions")
            {
                if (args.Length != 3 || !uint.TryParse(args[2], out var id) || id == 0 ||
                    !Guid.TryParseExact(Path.GetFileName(args[1]), "N", out _)) return 2;
                using var source = System.Diagnostics.Process.GetProcessById((int)id);
                if (source.ProcessName != "BaiCut.Probe") return 2;
                FixturePid = id;
            }
            else if (args.Length != 2) return 2;
            SurfaceCheck = args[0] == "--check-surface";
            Inspect = Path.GetFullPath(args[1]);
#else
            return 2;
#endif
        }
#if BAICUT_DIAGNOSTICS
        MotionCheck = Inspect!=null && File.Exists(Path.Combine(Inspect,"motion.bench"));
#endif
        using var single = new Mutex(true, Inspect == null && !Editing ? (BaiCut.Media.Windows.AppStorage.Portable ? @"Local\BaiCut.Desktop.Portable" : @"Local\BaiCut.Desktop.Main") : null, out bool first);
        if (!first && Inspect == null)
        {
            Native.RevealExisting();
            return 0;
        }
        try
        {
            Trace("Main");
            WinRT.ComWrappersSupport.InitializeComWrappers();
            Trace("COM wrappers");
            Application.Start(_ =>
            {
                Trace("Application.Start");
                var queue = DispatcherQueue.GetForCurrentThread();
                SynchronizationContext.SetSynchronizationContext(new DispatcherQueueSynchronizationContext(queue));
                Trace("New app");
                _app = new RecorderApp();
                Trace("App created");
            });
            GC.KeepAlive(_app);
            return Environment.ExitCode;
        }
        catch (Exception error)
        {
            Failure(error);
            return 1;
        }
    }

    internal static void Failure(Exception error)
    {
        Environment.ExitCode = 1;
        if (UpdateProbe) return;
        if (Inspect is not null)
        {
            File.WriteAllText(Path.Combine(Inspect, "failure.txt"), error.ToString());
            return;
        }
        MessageBox(0, UiF($"无法继续运行 BaiCut。\n{error.Message}\n错误码 0x{error.HResult:X8}"), "BaiCut", 0x10);
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int MessageBox(nint parent, string message, string caption, uint flags);
}

public sealed partial class RecorderApp : Application
{
    private RecorderWindow? _window;
    private EditorWindow? _editor;

    internal RecorderApp()
    {
        UnhandledException += (_, args) =>
        {
            Program.Failure(args.Exception);
            args.Handled = true;
            Exit();
        };
        Program.Trace("Resources");
        InitializeComponent();
        Program.Trace("Resources ready");
    }

    private void OpenEditor(string? path)
    {
        var editor = UiText.CreateEditor();
        editor.ShowEditor(path);
        _editor = editor;
    }

    protected override void OnLaunched(LaunchActivatedEventArgs args)
    {
        try
        {
            Program.Trace("Launch");
            InterfaceMotion.Initialize();
            Program.Trace("Motion ready");
            UiText.Reload();
            if (Program.Editing)
            {
                if (Program.StudioMode != 0)
                {
                    _editor = new EditorWindow(studioOnly:true);
                    _editor.ShowStudio(Program.StudioMode==2,StudioRequest.Take(),OpenEditor);
                }
                else OpenEditor(Program.EditorPath);
                return;
            }
            _window = new RecorderWindow();
            Program.Trace("Window ready");
            _window.ShowBar();
            Program.Trace("Bar ready");
        }
        catch (Exception error)
        {
            Program.Failure(error);
            Exit();
        }
    }
}
