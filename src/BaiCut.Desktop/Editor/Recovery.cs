using System.Diagnostics;

namespace BaiCut.Desktop;

internal sealed partial class EditorWindow
{
    // One small, atomically replaced manifest per live editor, never a copy of the recording.
    private readonly string _recoveryId = $"{Environment.ProcessId}-{Guid.NewGuid():N}.baicut.json";
    private bool _autoSave=true,_autoSaved;
    private Microsoft.UI.Dispatching.DispatcherQueueTimer? _saveDelay;
    private string? _saveError;
    private string? _restoreSource;

    private string AutomaticPath()
    {
        string stem=SafeName(_name);
        if(stem.Length>72)stem=stem[..72];
        return Path.Combine(Program.EditorCheck??ProjectHome,"Projects",
            $"{stem} {DateTime.Now:yyyyMMdd-HHmmss}-{Guid.NewGuid().ToString("N")[..8]}.baicut.json");
    }

    private void UpdateSaveLabel()
    {
        _status.Text=_loading?Ui("正在读取…"):_session==null?"":Dirty?
            _saveError??(_autoSave?Ui("等待自动保存"):Ui("有未保存的更改")):
            _project==null?Ui("原片"):_autoSaved?Ui("已自动保存"):Ui("已保存");
    }

    private async Task<bool> AutoSaveNow()
    {
        _saveDelay?.Stop();
        if(!Ready || !_autoSave || !Dirty)return !Dirty;
        try {return await SaveSnapshot(null,true);}
        catch(Exception error)
        {
            if(!_closed)
            {
                bool announce=_saveError==null;
                _saveError=Ui("自动保存失败，请另存");
                UpdateSaveLabel();
                if(announce && Program.Inspect==null)Notify(Ui("自动保存失败。")+error.Message);
            }
            return false;
        }
    }
    private int _recoverySerial;
    private bool _pendingRecovery;
    private static string RecoveryFolder => Path.Combine(ProjectHome,"Recovery");
    private string RecoveryPath => Path.Combine(RecoveryFolder,_recoveryId);
    private static bool IsRecovery(string path) =>
        string.Equals(Path.GetDirectoryName(path),RecoveryFolder,StringComparison.OrdinalIgnoreCase) &&
        Path.GetFileName(path).Split('.') is [var id, "baicut", "json"] &&
        id.Split('-') is [var pid, var token] && int.TryParse(pid,out _) && Guid.TryParseExact(token,"N",out _);

    private static FileInfo[] InterruptedEdits()
    {
        if(Program.Inspect != null || !Directory.Exists(RecoveryFolder)) return [];
        try
        {
            var running = new HashSet<int>();
            foreach(var process in Process.GetProcessesByName("BaiCut"))
                using(process) running.Add(process.Id);
            return new DirectoryInfo(RecoveryFolder).GetFiles("*.baicut.json")
                .Where(f => IsRecovery(f.FullName) && int.TryParse(f.Name.Split('-')[0],out var id) && !running.Contains(id) &&
                    !f.Attributes.HasFlag(FileAttributes.ReparsePoint) && f.Length is > 0 and <= MaxManifestBytes)
                .OrderByDescending(f=>f.LastWriteTimeUtc).Take(5).ToArray();
        }
        catch(IOException) { return []; }
        catch(UnauthorizedAccessException) { return []; }
    }

    private static void RemoveRecovery(string? path)
    {
        if(path == null) return;
        try { File.Delete(path); } catch(IOException) { } catch(UnauthorizedAccessException) { }
    }

    private void ClearRecovery()
    {
        ++_recoverySerial;
        _saveDelay?.Stop();
        _saveError=null;
        if(Program.Inspect != null) return;
        if(_pendingRecovery) RemoveRecovery(RecoveryPath);
        _pendingRecovery=false;
        RemoveRecovery(_restoreSource);
        _restoreSource=null;
    }

    private void QueueRecovery()
    {
#if BAICUT_DIAGNOSTICS
        if (Program.Inspect != null && !_exerciseAutoSave) return;
#else
        if (Program.Inspect != null) return;
#endif
        if(!Dirty) { if (_pendingRecovery || _restoreSource != null) ClearRecovery(); return; }
        _pendingRecovery=true;
        ++_recoverySerial;
        if(_saveDelay==null)
        {
            _saveDelay=DispatcherQueue.CreateTimer();
            _saveDelay.IsRepeating=false;
            _saveDelay.Interval=TimeSpan.FromMilliseconds(1800);
            _saveDelay.Tick+=async (_,_) =>
            {
                if(!Ready || !Dirty)return;
                if(_dialog || _writeGate.CurrentCount==0){_saveDelay.Start();return;}
                if(_autoSave && await AutoSaveNow())return;
                if(Program.Inspect == null && Ready && Dirty)await WriteRecovery(_recoverySerial);
            };
        }
        // Every burst gets a bounded deadline, including uninterrupted typing.
        if(!_saveDelay.IsRunning)_saveDelay.Start();
    }

    private async Task WriteRecovery(int serial)
    {
        if (_closed || !Ready || !Dirty || serial != _recoverySerial) return;
        string temp = RecoveryPath + "." + serial + ".tmp";
        try
        {
            var snapshot = DescribeProject(RecoveryFolder);
            await Task.Run(async () =>
            {
                Directory.CreateDirectory(RecoveryFolder);
                await File.WriteAllBytesAsync(temp,EncodeProject(snapshot));
            });
            if (_closed || !Ready || !Dirty || serial != _recoverySerial) return;
            File.Move(temp,RecoveryPath,true);
            if (_restoreSource != null) { RemoveRecovery(_restoreSource); _restoreSource = null; }
        }
        catch(Exception error) when (error is IOException or UnauthorizedAccessException or InvalidDataException or ArgumentException)
        {
            if (!_closed && serial == _recoverySerial) Notify(Ui("自动保存草稿失败，请手动另存工程。"));
        }
        finally { RemoveRecovery(temp); }
    }
}
