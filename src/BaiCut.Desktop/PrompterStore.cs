using System.Text.Json;
using BaiCut.Core;
using BaiCut.Media.Windows;
using Microsoft.UI.Dispatching;

namespace BaiCut.Desktop;

// The recorder and the camera editor are separate processes. The recorder
// flushes before launching the editor and reloads after that process exits.
internal sealed class PrompterStore
{
    private static string FilePath=>Path.Combine(Program.Inspect??AppStorage.Home,"prompter.json");
    private readonly object _gate=new();
    private readonly DispatcherQueueTimer _timer;
    private readonly DispatcherQueue _ui;
    private long _revision,_saved;
    public PrompterDraft Draft {get;private set;}=new();
    public event Action? SaveFailed;

    public PrompterStore(DispatcherQueue ui)
    {
        _ui=ui;
        _timer=ui.CreateTimer();
        _timer.Interval=TimeSpan.FromMilliseconds(300);
        _timer.IsRepeating=false;
        _timer.Tick+=(_,_) =>
        {
            long revision=_revision;
            var snapshot=Draft;
            _=Task.Run(()=>Persist(snapshot,revision));
        };
        Reload();
    }

    public void Reload()
    {
        _timer.Stop();
        lock(_gate)
        {
            _saved=++_revision;
            try
            {
                var file=new FileInfo(FilePath);
                if(file.Exists && file.Length<=1_048_576)
                {
                    var doc=JsonSerializer.Deserialize<PrompterDraft>(File.ReadAllText(file.FullName),JsonSerializerOptions.Web);
                    if(doc!=null)Draft=doc.Normalize();
                }
                else if(!file.Exists)Draft=new();
            }
            catch(Exception e) when(e is IOException or JsonException or UnauthorizedAccessException) { }
        }
    }

    public void Change(PrompterDraft draft)
    {
        if(draft==Draft)return;
        Draft=draft;
        _revision++;
        _timer.Stop();
        _timer.Start();
    }

    public void Flush(){_timer.Stop();Persist(Draft,_revision);}

    private void Persist(PrompterDraft snapshot,long revision)
    {
        lock(_gate)
        {
            if(_saved>=revision)return;
            string file=FilePath,tmp=file+"."+Guid.NewGuid().ToString("N")+".tmp";
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(file)!);
                File.WriteAllText(tmp,JsonSerializer.Serialize(snapshot,JsonSerializerOptions.Web));
                File.Move(tmp,file,true);
                _saved=revision;
            }
            catch(Exception ex) when(ex is UnauthorizedAccessException or IOException)
            {
                try {File.Delete(tmp);}catch(Exception) { }
                _ui.TryEnqueue(()=>SaveFailed?.Invoke());
            }
        }
    }
}
