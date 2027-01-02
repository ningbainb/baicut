namespace BaiCut.Intelligence;

public sealed record AgentExportStatus(string ExportId,string State,int Progress,string? FileName=null,string? Error=null);

// An editor owns one encoder lease. Polling or losing a tool connection
// cannot start a second export, cancel the user's export or access its path.
public sealed class AgentExportJobs : IDisposable
{
    private readonly Lock _gate=new();
    private readonly Dictionary<string,Job> _recent=[];
    private bool _disposed;
    private Job? _running;
    private sealed class Job : IProgress<double>
    {
        internal readonly string Id=Guid.NewGuid().ToString("N");
        internal readonly CancellationTokenSource Source=new();
        internal readonly TaskCompletionSource Done=new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal volatile int Progress;
        internal string State="running";
        internal string? Name,Error;
        public void Report(double value){if(double.IsFinite(value))Progress=Math.Clamp((int)Math.Round(value),0,99);}
        internal AgentExportStatus Snapshot()=>new(Id,State,Progress,Name,Error);
    }
    public AgentExportStatus Start(Func<IProgress<double>,CancellationToken,Task<string>> export)
    {
        var job=new Job();
        lock(_gate)
        {
            ObjectDisposedException.ThrowIf(_disposed,this);
            if(_running!=null)throw new InvalidOperationException("上一次导出尚未结束。");
            if(_recent.Count>=16)_recent.Remove(_recent.Keys.First());
            _running=job;_recent.Add(job.Id,job);
        }
        _=Run(job,export);
        return Status(job.Id);
    }
    private async Task Run(Job job,Func<IProgress<double>,CancellationToken,Task<string>> export)
    {
        try
        {
            var path=await export(job,job.Source.Token).ConfigureAwait(false);
            lock(_gate){job.State="completed";job.Progress=100;job.Name=Path.GetFileName(path);}
        }
        catch(OperationCanceledException)
        {lock(_gate)job.State="canceled";}
        catch(Exception ex)
        {lock(_gate){job.State="failed";job.Error=StudioTools.Issue(ex);}}
        finally
        {
            lock(_gate){if(_running==job)_running=null;job.Source.Dispose();}
            job.Done.TrySetResult();
        }
    }
    private Job Resolve(string id)=>_recent.TryGetValue(id,out var job)?job:throw new InvalidDataException("没有此会话的导出任务。");
    public AgentExportStatus Status(string id){lock(_gate)return Resolve(id).Snapshot();}
    public AgentExportStatus Cancel(string id)
    {
        lock(_gate)
        {
            var job=Resolve(id);
            if(job==_running&&job.State=="running")
            {
                job.State="canceling";var value=job.Snapshot();job.Source.Cancel();return value;
            }
            return job.Snapshot();
        }
    }
    public async Task<AgentExportStatus> Wait(string id,TimeSpan timeout,CancellationToken token)
    {
        Task done;
        lock(_gate)done=Resolve(id).Done.Task;
        if(timeout>TimeSpan.Zero)try{await done.WaitAsync(timeout,token).ConfigureAwait(false);}catch(TimeoutException){ }
        return Status(id);
    }
    public void Dispose()
    {
        lock(_gate){_disposed=true;_running?.Source.Cancel();}
    }
}
