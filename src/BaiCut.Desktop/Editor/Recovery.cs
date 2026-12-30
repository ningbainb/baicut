using System.Diagnostics;

namespace BaiCut.Desktop;

internal sealed partial class EditorWindow
{
    // One small, atomically replaced manifest per live editor, never a copy of the recording.
    private readonly string _recoveryId = $"{Environment.ProcessId}-{Guid.NewGuid():N}.baicut.json";
    private string? _restoreSource;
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
                    !f.Attributes.HasFlag(FileAttributes.ReparsePoint) && f.Length is > 0 and <= 8*1024*1024)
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
        if(Program.Inspect != null) return;
        if(_pendingRecovery) RemoveRecovery(RecoveryPath);
        _pendingRecovery=false;
        RemoveRecovery(_restoreSource);
        _restoreSource=null;
    }

    private void QueueRecovery()
    {
        if(Program.Inspect != null) return;
        if(!Dirty) { if (_pendingRecovery || _restoreSource != null) ClearRecovery(); return; }
        _pendingRecovery = true;
        _ = WriteRecovery(++_recoverySerial);
    }

    private async Task WriteRecovery(int serial)
    {
        await Task.Delay(1800);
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
            if (!_closed && serial == _recoverySerial) Notify("自动保存草稿失败，请手动另存工程。");
        }
        finally { RemoveRecovery(temp); }
    }
}
