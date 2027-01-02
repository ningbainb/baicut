using System.Runtime.InteropServices;
using BaiCut.Core;
using BaiCut.Media.Windows;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Windows.Media.Core;
using Windows.Media.Playback;
using Windows.Storage;

namespace BaiCut.Desktop;

internal sealed partial class EditorWindow
{
    private bool _prepareIdle=true,_useSegments=true;
    private int _limitGiB=8;
    private CancellationTokenSource? _prepareStop;
    private EditSnapshot? _renderRevision;
    private readonly HashSet<string> _readySlices=[];
    private RenderSlice[] _plan=[];
    private readonly Microsoft.UI.Xaml.Shapes.Path _preparedLine=new(){Fill=ColorOf(0x0AA885),IsHitTestVisible=false};
    private readonly MediaPlayerElement _replayView=new(){Stretch=Stretch.Uniform,IsHitTestVisible=false,Visibility=Visibility.Collapsed};
    private MediaPlayer? _reviewPlayer;
    private MediaSource? _reviewSource;
    private TimeSpan90 _preparedSpan;
    private string? _reviewFile;
    private bool _reviewing;
    private string? _renderNote;
    private string? _renderProject;
    private bool _automaticPreparation;
    private long _idleAfter;
    private RenderOptions CacheSettings
    {
        get
        {
            // DogSC's screen ID is shared across different imported projects.
            // A cache purge in one edit must not evict all of the others.
            if(_project==null)return new(_assets.Keys.FirstOrDefault(),_limitGiB);
            var key=System.Text.Encoding.UTF8.GetBytes(Path.GetFullPath(_project).ToUpperInvariant());
            var digest=System.Security.Cryptography.SHA256.HashData(key);
            return new(new Guid(digest.AsSpan(0,16)),_limitGiB);
        }
    }
    private int RenderRate=>OutputRate;
    private int RenderHeight=>720+(_exportSize switch{1=>360,2=>720,3=>1440,_=>0});
    private ExportCodec RenderCodec=>_exportKind==1?ExportCodec.Hevc:ExportCodec.H264;

    [DllImport("kernel32.dll",ExactSpelling=true)]
    private static extern bool GetSystemPowerStatus(out PowerStatus status);
    [StructLayout(LayoutKind.Sequential)]
    private struct PowerStatus {public byte AC,Flags,Level,Economy;public uint Seconds,Full;}

    private void DrawPrepared()
    {
        _preparedLine.Data=null;
        if(!Ready||_trackWidth<=0||_plan.Length==0||_renderRevision!=Edit)return;
        double x1=Math.Max(0,_scroll.HorizontalOffset-300),x2=x1+Math.Max(200,_scroll.ActualWidth)+600;
        var geometry=new GeometryGroup();
        int i=(int)(T(x1)/RenderSlice.Span);
        while(i<_plan.Length&&X(_plan[i].Start)<=x2)
        {
            if(!_readySlices.Contains(_plan[i].Key)){i++;continue;}
            double x=Math.Max(x1,X(_plan[i].Start));
            do{i++;}while(i<_plan.Length&&X(_plan[i].Start)<x2&&_readySlices.Contains(_plan[i].Key));
            double right=Math.Min(x2,X(_plan[i-1].End));
            geometry.Children.Add(new RectangleGeometry{Rect=new(x,0,Math.Max(1,right-x),3)});
        }
        _preparedLine.Data=geometry;
    }

    private void StopRender()
    {
        _prepareStop?.Cancel();_prepareStop=null;_renderNote=null;_automaticPreparation=false;
    }

    private void YieldBackgroundRender()
    {
        _idleAfter=Environment.TickCount64+2100;
        if(!_automaticPreparation||_renderNote==null)return;
        // Drop only the unfinished block. A single delayed pass waits out
        // a burst of scrubbing without keeping a decoder or a GPU queue.
        StopRender();
        if(_prepareIdle&&_useSegments&&Ready&&_exportCancel==null&&!_closed)
            _=PrepareRender(new(0,Edit.Duration),true);
    }

    private void QueuePreparation(bool force=false)
    {
        if(Program.EditorCheck!=null || _closed || !Ready || _renderRevision==Edit&&_renderProject==_project&&!force)return;
        StopRender();ForgetReview();_plan=[];_readySlices.Clear();_renderRevision=Edit;_renderProject=_project;
        if(_useSegments)_=PrepareRender(new(0,Edit.Duration),true);
    }

    private bool CanPrepare()
    {
        if(Environment.TickCount64<_idleAfter||_closed||_opening||_dialog||_clock.IsRunning||_loading||_take!=null||_exportCancel!=null||
            EditorMedia.RecordingActive||_scrubPointer!=null||_edge!=0||_catalogWindow!=null)return false;
        if(!GetSystemPowerStatus(out var power)||power.AC!=1||power.Economy==1)return false;
        var memory=GC.GetGCMemoryInfo();
        return memory.HighMemoryLoadThresholdBytes<=0||memory.MemoryLoadBytes<memory.HighMemoryLoadThresholdBytes*.87;
    }

    private async Task PrepareRender(TimeSpan90 range,bool idle,bool review=false,bool clear=false)
    {
        if(!Ready||_exportCancel!=null)return;
        StopRender();
        using var stop=_prepareStop=new();
        _automaticPreparation=idle;
        var token=stop.Token;
        var edit=_renderRevision=Edit;
        var assets=new Dictionary<Guid,VideoAsset>(_assets);
        var tracks=new Dictionary<Guid,StudioTrack>(_tracks);
        var options=CacheSettings;
        var height=RenderHeight;var fps=RenderRate;var codec=RenderCodec;
        try
        {
            if(idle)await Task.Delay(1350,token);
            var plan=await Task.Run(()=>EditorMedia.PlanRender(edit,assets,tracks,height,fps,codec,token),token);
            var ready=await Task.Run(()=>plan.Where(p=>EditorMedia.RenderReady(options,p)).Select(p=>p.Key).ToArray(),token);
            token.ThrowIfCancellationRequested();
            _plan=plan;_readySlices.Clear();_readySlices.UnionWith(ready);
            DrawPrepared();
            var parts=plan.Where(s=>s.Overlaps(range.Start,range.End)).ToArray();
            if(parts.Length==0)return;
            if(clear)
            {
                ForgetReview();
                await EditorMedia.ClearRenderCache(options,false,parts);
                token.ThrowIfCancellationRequested();
                foreach(var part in parts)_readySlices.Remove(part.Key);
                DrawPrepared();Notify(Ui("已清除范围内的预渲染，原片和剪辑保留。"));return;
            }
            if(idle)
            {
                if(!_prepareIdle||edit.Duration<900000||ready.Length==plan.Length||
                    ExportPlan.Clean(edit)||_exportKind==2||
                    !RenderSlice.WithinQuota(EditorMedia.Size(edit,assets,height),fps,edit.Duration,_limitGiB))return;
                while(!CanPrepare())await Task.Delay(2400,token);
            }
            bool complete=parts.All(p=>_readySlices.Contains(p.Key));
            if(!review&&!complete)
            {
                _renderNote=Ui("正在预渲染");
                if(!idle)Notify(Ui("正在准备画面，时间尺下方的绿线表示已就绪。"));
                var progress=new Progress<RenderStatus>(s=>
                {
                    if(token.IsCancellationRequested||_closed||_renderRevision!=edit)return;
                    _readySlices.Add(plan[(int)(s.Span.Start/RenderSlice.Span)].Key);
                    _renderNote=UiF($"已准备 {s.Ready}/{s.Total} 段");
                    DrawPrepared();
                });
                await EditorMedia.PreRender(edit,assets,tracks,height,fps,codec,options,range,progress,token,idle,
                    idle?CanPrepare:null);
                token.ThrowIfCancellationRequested();
                foreach(var p in parts)if(EditorMedia.RenderReady(options,p))_readySlices.Add(p.Key);
                DrawPrepared();
                if(!idle)Notify(Ui("画面已准备好，右键时间线可播放或清除预渲染。"));
            }
            if(!review)return;
            // A contiguous ready prefix can be watched while the rest is pending.
            parts=parts.TakeWhile(p=>_readySlices.Contains(p.Key)).ToArray();
            if(parts.Length==0){Notify(Ui("请先预渲染此处的画面。"));return;}
            PausePlayback();ForgetReview();
            _renderNote=Ui("正在对齐声音");
            string path=await EditorMedia.ReviewRender(edit,assets,tracks,height,fps,codec,options,parts,token);
            try
            {
                var file=await StorageFile.GetFileFromPathAsync(path);
                token.ThrowIfCancellationRequested();
                if(_closed||edit!=_session?.Current)return;
                _reviewFile=path;
                _preparedSpan=new(parts[0].Start,Math.Min(range.End,parts[^1].End));
                var player=_reviewPlayer=new MediaPlayer{AutoPlay=false,IsMuted=true};
                player.CommandManager.IsEnabled=false;
                player.MediaOpened+=(_,_)=>DispatcherQueue.TryEnqueue(()=>
                {
                    if(_reviewPlayer!=player||_closed||_renderRevision!=edit)return;
                    _position=range.Start;PositionUI();StartReview();
                });
                player.MediaFailed+=(_,_)=>DispatcherQueue.TryEnqueue(()=>
                {
                    if(_reviewPlayer!=player)return;
                    StopReview();ForgetReview();Notify(Ui("预渲染播放失败，已恢复常规预览。"));
                });
                player.MediaEnded+=(_,_)=>DispatcherQueue.TryEnqueue(()=>{if(_reviewPlayer==player)StopReview();});
                _replayView.SetMediaPlayer(player);
                player.Source=_reviewSource=MediaSource.CreateFromStorageFile(file);
            }
            finally{if(path!=_reviewFile)RemoveReviewFile(path);}
        }
        catch(OperationCanceledException)when(token.IsCancellationRequested){}
        catch(Exception ex)
        {
            if(!idle&&!_closed&&!token.IsCancellationRequested)Notify(Ui("预渲染未完成。")+ex.Message);
            Program.Trace("Render "+ex.GetType().Name+" "+ex.Message);
        }
        finally{if(_prepareStop==stop){_prepareStop=null;_renderNote=null;_automaticPreparation=false;}}
    }

    private void RenderItems(Action<string,Action,bool> add,TimeSpan90 span)
    {
        add(Ui("预渲染所选范围"),()=>_=PrepareRender(span,false),true);
        if(_renderNote!=null)add(_renderNote+Ui(" · 停止"),StopRender,true);
        if(_plan.Any(p=>p.Overlaps(span.Start,span.End)&&_readySlices.Contains(p.Key)))
        {
            add(Ui("播放预渲染范围"),()=>_=PrepareRender(span,false,review:true),true);
            add(Ui("清除此处预渲染"),()=>_=PrepareRender(span,false,clear:true),true);
        }
    }

    private void StartReview()
    {
        if(_reviewPlayer is not {} media||_player==null)return;
        _player.Pause();_angles?.Sync(_position,false,_speed);
        _reviewing=true;_keyHintView.Visibility=Visibility.Collapsed;
        media.IsMuted=_mute||Program.EditorCheck!=null;media.Volume=_master;
        media.PlaybackSession.PlaybackRate=_speed;
        media.PlaybackSession.Position=EditSession.Time(Math.Max(0,_position-_preparedSpan.Start));
        _replayView.Visibility=Visibility.Visible;
        media.Play();PlayFace(true);_clock.Start();
    }

    private void ReviewTick()
    {
        if(_reviewPlayer==null||_session==null)return;
        var tick=_preparedSpan.Start+EditSession.Ticks(_reviewPlayer.PlaybackSession.Position);
        if(tick>=_preparedSpan.End){_position=_preparedSpan.End;StopReview();return;}
        _position=tick;PositionUI();FollowCursor();
    }

    private void StopReview()
    {
        if(!_reviewing)return;
        _reviewing=false;_reviewPlayer?.Pause();_replayView.Visibility=Visibility.Collapsed;
        _clock.Stop();PlayFace(false);
        if(!_closed&&Ready){PositionUI();SendSeek();}
    }

    private static async void RemoveReviewFile(string path)
    {
        for(int i=0;i<4;i++)
        {
            try{File.Delete(path);return;}catch(IOException){}catch(UnauthorizedAccessException){return;}
            await Task.Delay(500);
        }
    }

    private void ForgetReview()
    {
        if(_reviewPlayer==null)return;
        if(_reviewing){_clock.Stop();PlayFace(false);}
        _reviewing=false;_replayView.Visibility=Visibility.Collapsed;
        var player=_reviewPlayer;_reviewPlayer=null;
        _replayView.SetMediaPlayer(null);player.Source=null;player.Dispose();
        _reviewSource?.Dispose();_reviewSource=null;
        if(_reviewFile is { } path)RemoveReviewFile(path);
        _reviewFile=null;
    }
}
