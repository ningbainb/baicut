using System.Collections.Concurrent;
using System.Diagnostics;
using BaiCut.Core;
using Vortice.Direct3D;
using Vortice.Direct3D11;
using Vortice.DXGI;
using Vortice.MediaFoundation;
using Windows.Graphics.Capture;
using Windows.Graphics.DirectX;
using SizeInt32 = Windows.Graphics.SizeInt32;

namespace BaiCut.Media.Windows;

/// <summary>One explicit target, one lifetime. Only the writer thread performs disk IO and finalization.</summary>
public sealed class RecordingSession(RecordingTarget target, RecordingOptions options)
{
    private readonly CaptureClock _clock = new();
    private readonly Lock _gate = new();
    private int _started, _stop;
    private volatile bool _live;
    public void SetMuted(bool muted) => _clock.SetMuted(muted, Now);
    private volatile string? _warning;
    private long _dropped,_written,_poolDrops,_queueDrops,_maskDrops;
    private int _maxBuffered;
    private void Drop(ref long reason)
    {
        Interlocked.Increment(ref reason);
        Interlocked.Increment(ref _dropped);
    }
    private DesktopMask? _mask;
    public void HideDesktop(DesktopParts flags)=>Volatile.Read(ref _mask)?.Change(flags);
    private SessionAudio? _audio;
    public string? GraphicsAdapter {get;private set;}
    private readonly bool _pro=options.Codec==CaptureCodec.ProRes422;
    private readonly bool _hevc=options.Codec==CaptureCodec.Hevc;
    internal int EarlyMisses, Polls, PolledFrames, LatePolls;
    internal FrameGapLog Gaps { get; }=new(options.GapHistory,options.GapThreshold);
    public double LongestSourceGapMs=>Gaps.Longest/(double)TimeSpan.TicksPerMillisecond;
    public long Written=>Interlocked.Read(ref _written);
    public float MicrophoneLevel=>Volatile.Read(ref _audio)?.Peak??0;

    internal static long Now => Stopwatch.GetElapsedTime(0, Stopwatch.GetTimestamp()).Ticks;
    public bool IsLive => _live;
    public bool Stopping => Volatile.Read(ref _stop) != 0;
    public long Dropped => Interlocked.Read(ref _dropped);
    public string? Warning => _warning;
    public TimeSpan Elapsed => TimeSpan.FromTicks(_clock.Elapsed(Now));
    public long? PointerTime() => IsLive && !Stopping && _clock.Map(Now, out long time)
        ? EditSession.Ticks(TimeSpan.FromTicks(time)) : null;
    public Task FollowPrompt(bool chinese,Func<int> epoch,Action<string> heard,CancellationToken token)
    {
        var audio=Volatile.Read(ref _audio);
        if(!_live || Stopping || audio==null || !options.Microphone)
            throw new InvalidOperationException("录音未开启。");
        return Task.Run(()=>audio.Follow(chinese,epoch,heard,token),token);
    }

    public bool Pause() => _clock.Pause(Now);
    public bool Resume() => _clock.Resume(Now);

    public void Stop()=>TryFinish(TakeEnd.Save);

    public bool TryFinish(TakeEnd action)
    {
        if(action!=TakeEnd.Save && (!_live || action is not (TakeEnd.Discard or TakeEnd.Restart)))return false;
        if(Interlocked.CompareExchange(ref _stop,1+(int)action,0)!=0)return false;
        _clock.Stop(Now);
        return true;
    }

    public Task<RecordedClip> RunAsync()
    {
        if (Interlocked.Exchange(ref _started, 1) != 0)
            throw new InvalidOperationException("录制已经开始。");
        return Task.Factory.StartNew(Run, CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);
    }

    private void Warn(string message) => _warning = message;
    private void Closed(GraphicsCaptureItem item, object args)
    {
        Warn("录制目标已关闭，已保存之前的画面。");
        Stop();
    }

    private RecordedClip Run()
    {
        if (!GraphicsCaptureSession.IsSupported()) throw new NotSupportedException("当前系统不支持屏幕录制。");
        var initial = target.Item.Size;
        if (options.Crop is { } crop && !CaptureRegion.Contains(initial.Width, initial.Height, crop))
            throw new InvalidOperationException("显示器尺寸已改变，请重新框选。");
        var size = CaptureSize.FromSource(options.Crop?.Width ?? initial.Width, options.Crop?.Height ?? initial.Height, options.Resolution);
        if (size.Width < 64 || size.Height < 64) throw new InvalidOperationException("窗口过小，请放大后重新选择。");
        if (options.Fps is not (30 or 60)) throw new ArgumentOutOfRangeException(nameof(options.Fps));
        string directory = Path.GetFullPath(options.Directory);
        Directory.CreateDirectory(directory);
        string name = $"BaiCut {DateTime.Now:yyyy-MM-dd HH-mm-ss}";
        var encoding=CaptureEncoding.Plan(options.Codec,target.IsDisplay,options.CompactWindow);
        string partial=Path.Combine(directory,$".{name}-{Guid.NewGuid():N}.partial"+encoding.Extension);
        if (Stopping) throw new OperationCanceledException();
        int reserve=RecordingBudget.ReserveMiB(encoding.Bitrate((uint)size.Width,(uint)size.Height,(uint)options.Fps));
        CheckSpace(directory,reserve+4);
        var previousPriority = Thread.CurrentThread.Priority;
        try { Thread.CurrentThread.Priority = ThreadPriority.AboveNormal; } catch { }
        target.Item.Closed += Closed;
        try
        {
            using var activity = new CaptureActivity();
            using var device=GraphicsDevices.Open(options.Codec,options.UseSystemGpu);
            using var context = device.ImmediateContext;
            using var guard = context.QueryInterface<ID3D11Multithread>();
            guard.SetMultithreadProtected(true);
            using var dxgi = device.QueryInterface<IDXGIDevice>();
            // Device-local scheduling only. A driver can decline this hint.
            _ = dxgi.SetGPUThreadPriority(2);
            using var adapter = dxgi.GetAdapter();
            GraphicsAdapter=adapter.Description.Description;
            using var captureDevice = CaptureInterop.AsDevice(dxgi);
            using var audio = new SessionAudio(_clock, options, Warn, target.ProcessId);
            Volatile.Write(ref _audio,audio);
            var surface=options.SyntheticDesktop ?? (target.IsDisplay?new DesktopSurfaces(target.Monitor):null);
            using var mask=surface==null?null:new DesktopMask(surface,new(initial.Width,initial.Height),size,options.Crop,device,context,Warn,Stop,_pro);
            mask?.Prepare(options.Hidden);
            Volatile.Write(ref _mask,mask);
            using var frames = Direct3D11CaptureFramePool.CreateFreeThreaded(
                captureDevice, DirectXPixelFormat.B8G8R8A8UIntNormalized,SourceCadence.SurfaceCount(initial.Width,initial.Height,options.Fps,_hevc),initial);
            using var session = frames.CreateCaptureSession(target.Item);
            session.IsCursorCaptureEnabled = options.Cursor;
            if (OperatingSystem.IsWindowsVersionAtLeast(10, 0, 26100))
                session.MinUpdateInterval = TimeSpan.Zero;
            var mux = HardwareVideo.Write(device, (uint)size.Width, (uint)size.Height, (uint)options.Fps,
                partial, audio.Enabled, false, encoding, (allocator, send, sendAudio) =>
                {
                    using var converter = new VideoBridge(this, device, context, allocator, size, initial, options.Fps, options.Crop,mask);
                    using var stems = audio.OpenStems(partial);
                    var report = Pump(converter, frames, session, audio, send, sendAudio, directory,reserve,activity);
                    stems?.Finish();
                    return report;
                });

            if (new FileInfo(partial).Length < 128) throw new InvalidDataException("录制文件没有有效内容。");
            var action=Volatile.Read(ref _stop) switch {2=>TakeEnd.Restart,3=>TakeEnd.Discard,_=>TakeEnd.Save};
            string output=directory;
            if(action!=TakeEnd.Save)
            {
                try {output=TakeArchive.Reserve(directory);}
                catch(Exception error) when(error is IOException or UnauthorizedAccessException or NotSupportedException)
                {
                    action=TakeEnd.Save;
                    Warn("回收目录不可用，已按正常录制保存，未自动重录。");
                }
            }
            string title=TakeTitle.Clean(options.Title);
            if(title.Length>0)name=title;
            for (int index = 0; ; index++)
            {
                string filename = index == 0 ? name : $"{name} ({index})";
                string path = Path.Combine(output, filename + encoding.Extension);
                if(index>9999)throw new IOException("同名录制太多，请修改文件名。");
                try
                {
                    if(TakeArchive.Occupied(path))continue;
                    File.Move(partial, path, false);
                    audio.CommitStems(path);
                    return new RecordedClip(path, mux.Duration, size, audio.Enabled, mux.Received, mux.Submitted,
                        mux.Skipped, Dropped, mux.Resizes, Warning, adapter.Description.Description)
                    {
                        PoolDrops=_poolDrops,QueueDrops=_queueDrops,MaskDrops=_maskDrops,MaxBuffered=_maxBuffered,
                        Encoding=encoding,EndAction=action,
                        MaxArrivalGapMs = Math.Round(mux.MaxArrivalGapMs, 2),
                        MaxConvertMs = Math.Round(mux.MaxConvertMs, 2),
                        MaxWriteMs = Math.Round(mux.MaxWriteMs, 2),
                        MaxSourceGapMs = Math.Round(mux.MaxSourceGapMs,2),
                        SourceGaps = mux.SourceGaps, ArrivalGaps = mux.ArrivalGaps,
                        LongInterval = Gaps.Count==0 || Gaps.Longest<=TimeSpan.TicksPerSecond/20 ? null : Gaps.Snapshot()[0],
                        SlowConversions = mux.SlowConversions, SlowWrites = mux.SlowWrites,
                        RecoveredUpdates = mux.RecoveredUpdates
                    };
                }
                catch (IOException) when (File.Exists(path) && index < 999) { }
            }
        }
        catch (OperationCanceledException) when (!_live)
        {
            // No accepted frame: only the container header may exist, never user footage.
            if (File.Exists(partial)) File.Delete(partial);
            throw;
        }
        finally
        {
            Stop();
            Volatile.Write(ref _mask,null);
            Volatile.Write(ref _audio,null);
            target.Item.Closed -= Closed;
            try { Thread.CurrentThread.Priority = previousPriority; } catch { }
            if (File.Exists(partial) && new FileInfo(partial).Length == 0) File.Delete(partial);
        }
    }

    internal static void CheckSpace(string directory, int megabytes)
    {
        string? root = Path.GetPathRoot(directory);
        if (root is null || root.StartsWith(@"\\", StringComparison.Ordinal)) return;
        if (new DriveInfo(root).AvailableFreeSpace < (long)megabytes * 1024 * 1024)
            throw new IOException("保存位置可用空间不足，请选择其他文件夹。");
    }

    private readonly record struct Statistics(TimeSpan Duration, long Received, long Submitted, long Skipped, int Resizes,
        double MaxArrivalGapMs, double MaxConvertMs, double MaxWriteMs, double MaxSourceGapMs,
        int SourceGaps, int ArrivalGaps, int SlowConversions, int SlowWrites, int RecoveredUpdates);

    private Statistics Pump(VideoBridge bridge, Direct3D11CaptureFramePool pool, GraphicsCaptureSession session,
        SessionAudio audio, Action<IMFSample> videoWriter, Action<IMFSample>? audioWriter, string folder,int reserve,CaptureActivity activity)
    {
        IMFSample? pending = null;
        long submitted = 0;
        long maxWriteTicks = 0;
        int slowWrites = 0;
        var startup = Stopwatch.StartNew();
        long nextDiskCheck = 5000;
        int diskCheckRunning = 0;
        void Submit(IMFSample sample, long until)
        {
            using (sample)
            {
                sample.SampleDuration = Math.Max(1, until - sample.SampleTime);
                long t0 = Stopwatch.GetTimestamp();
                videoWriter(sample);
                long dt = Stopwatch.GetTimestamp() - t0;
                if (dt > maxWriteTicks) maxWriteTicks = dt;
                if (dt > Stopwatch.Frequency / options.Fps) slowWrites++;
                submitted++;
                Volatile.Write(ref _written,submitted);
            }
        }

        using var deadline=bridge.Wake is {} wake ? new PresentationTimer(wake) : null;
        pool.FrameArrived += bridge.Arrive;
        try
        {
            if (Stopping) throw new OperationCanceledException();
            session.StartCapture();
            while (true)
            {
                if (Stopping) bridge.Finish();
                if (bridge.Take(deadline,out var next))
                {
                    var previous = pending;
                    pending = next;
                    if (previous is not null) Submit(previous, next.SampleTime);
                }
                else if (bridge.Ready.IsCompleted) break;
                else if (_hevc && bridge.RecoverDelayedNotification(pool)) continue;
                else if (bridge.FlushQuietUpdate()) continue;
                else if (pending is null && startup.ElapsedMilliseconds > 8000)
                    throw new TimeoutException("没有收到画面，请还原窗口并确认允许录屏。");
                else if (pending is not null && _clock.Map(Now, out long now) &&
                    now - pending.SampleTime >= TimeSpan.TicksPerSecond / 2)
                {
                    // Sparse WGC sources may go quiet for minutes. Supply a low-rate hold frame,
                    // keeping the audio writer and single-frame videos playable without a busy poll.
                    lock (_gate)
                    {
                        if (bridge.Ready.Count == 0 && !Stopping)
                        {
                            var duplicate = bridge.Hold(pending, now);
                            if (duplicate != null)
                            {
                                var previous = pending;
                                pending = duplicate;
                                bridge.LastPts = now;
                                next = previous;
                            }
                        }
                    }
                    if (next is not null) Submit(next, now);
                }

                // Signal outside both the WGC callback and the GPU lock.
                activity.Observe(Dropped + slowWrites + Volatile.Read(ref bridge.ArrivalGaps) +
                    Volatile.Read(ref bridge.SlowConversions) + Volatile.Read(ref bridge.SourceGaps),
                    bridge.Ready.Count,bridge.Cadence.Warnings);
                if (pending is not null) audio.WriteThrough(Elapsed.Ticks, false, audioWriter);
                if (startup.ElapsedMilliseconds >= nextDiskCheck)
                {
                    nextDiskCheck = startup.ElapsedMilliseconds + 5000;
                    if (Interlocked.CompareExchange(ref diskCheckRunning, 1, 0) == 0)
                    {
                        _ = Task.Run(() =>
                        {
                            try { CheckSpace(folder,reserve); }
                            catch (IOException) { Warn("磁盘空间不足，已提前停止录制。"); Stop(); }
                            finally { Volatile.Write(ref diskCheckRunning, 0); }
                        });
                    }
                }
            }
            if (pending is null)
            {
                if (bridge.Failure is not null) throw new InvalidOperationException("无法读取所选画面。", bridge.Failure);
                if (Stopping) throw new OperationCanceledException();
                throw new InvalidOperationException("未收到可用的画面。");
            }
            if (bridge.Failure is not null) Warn("画面采集中断，已保留可用部分。");
            long end = Math.Max(Elapsed.Ticks, pending.SampleTime + 10_000);
            var last = pending;
            pending = null;
            Submit(last, end);
            audio.WriteThrough(end, true, audioWriter);
            static double ToMs(long swTicks) => swTicks * 1000d / Stopwatch.Frequency;
            EarlyMisses=bridge.Cadence.Misses;
            LatePolls=bridge.LateProbes;
            return new(TimeSpan.FromTicks(end), bridge.Received, submitted, bridge.Skipped, bridge.Resizes,
                ToMs(Volatile.Read(ref bridge.MaxArrivalGapTicks)),
                ToMs(Volatile.Read(ref bridge.MaxConvertTicks)),
                ToMs(maxWriteTicks), TimeSpan.FromTicks(bridge.MaxSourceGap).TotalMilliseconds,
                bridge.SourceGaps,bridge.ArrivalGaps,bridge.SlowConversions,slowWrites,bridge.RecoveredUpdates);
        }
        finally
        {
            bridge.Finish();
            pool.FrameArrived -= bridge.Arrive;
            pending?.Dispose();
        }
    }

    private sealed class VideoBridge(RecordingSession owner, ID3D11Device device, ID3D11DeviceContext context,
        IMFVideoSampleAllocatorEx allocator, CaptureSize canvas, SizeInt32 initial, int fps, FrameRect? crop,DesktopMask? mask) : IDisposable
    {
        private SizeInt32 _size = initial;
        public readonly SourceCadence Cadence=new(fps);
        private int _surfaces=SourceCadence.SurfaceCount(initial.Width,initial.Height,fps,owner._hevc);

        // Only HEVC60 arms an extra deadline. The queue remains authoritative:
        // an already coalesced event can never cause a sample to be dropped.
        internal readonly AutoResetEvent? Wake=owner._hevc && fps==60 ? new(false) : null;
        private int _emptyProbes;
        private long _lastEmpty;
        public int LateProbes { get; private set; }

        public bool Take(PresentationTimer? deadline,[System.Diagnostics.CodeAnalysis.NotNullWhen(true)] out IMFSample? frame)
        {
            if(deadline==null) return Ready.TryTake(out frame,32);
            if(Ready.TryTake(out frame) || Ready.IsCompleted) return frame!=null;
            var last=Volatile.Read(ref _lastArrivalSw);
            int wait=Cadence.WaitMilliseconds(last==0 ? -1 : Stopwatch.GetElapsedTime(last).Ticks);
            deadline.Signaled(wait);
            return Ready.TryTake(out frame);
        }

        // An already available frame may outlive a delayed FrameArrived
        // notification. Check only during a brief missed motion deadline.
        // Serialize TryGetNextFrame with resize/stop without waiting on them.
        public bool RecoverDelayedNotification(Direct3D11CaptureFramePool pool)
        {
            if (!owner._gate.TryEnter()) return false;
            try
            {
                if (_finished || owner.Stopping || _lastArrivalSw==0 ||
                    !Cadence.Poll(Stopwatch.GetElapsedTime(_lastArrivalSw).Ticks)) return false;
                ++owner.Polls;
                long before=Received;
                Arrive(pool,EventArgs.Empty);
                owner.PolledFrames+=(int)(Received-before);
                if (before==Received && !_finished && Ready.Count==0)
                {
                    // Distinguish a delayed callback from an empty WGC pool.
                    ++_emptyProbes;
                    var silence=Stopwatch.GetElapsedTime(_lastArrivalSw).Ticks;
                    long warning=TimeSpan.TicksPerSecond*7/(4*fps);
                    if (_lastEmpty<warning && silence>=warning)
                    {
                        ++LateProbes;
                        Cadence.LateProbe();
                    }
                    _lastEmpty=silence;
                }
                return Ready.Count>0;
            }
            finally { owner._gate.Exit(); }
        }
        private readonly FramePacer _pacer = new(fps);
        private Nv12Converter? _converter;
        private bool _finished;
        private readonly RecordingBudget _budget=RecordingBudget.For(canvas.Width,canvas.Height);
        public readonly BlockingCollection<IMFSample> Ready = new(owner._pro?3:RecordingBudget.For(canvas.Width,canvas.Height).Queue);
        private bool Offer(IMFSample frame)
        {
            if(!Ready.TryAdd(frame))return false;
            Wake?.Set();
            owner._maxBuffered=Math.Max(owner._maxBuffered,Ready.Count);
            return true;
        }
        public long Received, Skipped, LastPts = -1;
        public long MaxArrivalGapTicks, MaxConvertTicks;
        private long _lastArrivalSw, _lastSource=-1;
        private IMFSample? _trailing;
        public long MaxSourceGap;
        public int SourceGaps,ArrivalGaps,SlowConversions,RecoveredUpdates;
        public int Resizes;
        public Exception? Failure { get; private set; }

        public void Arrive(Direct3D11CaptureFramePool pool, object args)
        {
            long entry=Stopwatch.GetTimestamp();
            lock (owner._gate)
            {
                if (_finished || owner.Stopping) return;
                long lockTicks=Stopwatch.GetElapsedTime(entry).Ticks;
                try
                {
                    SizeInt32 resized=default;
                    // A callback can arrive late after the scheduler was busy.
                    // Drain at most one pool, and return every surface immediately.
                    for (int n=0; n<_surfaces; ++n)
                    using (var frame = pool.TryGetNextFrame())
                    {
                        if (frame is null) return;
                        resized = frame.ContentSize;
                        if (resized.Width < 2 || resized.Height < 2) return;
                        if (resized.Width == _size.Width && resized.Height == _size.Height)
                        {
                            Enqueue(frame,lockTicks);
                            if (owner.Stopping || n+1==_surfaces) return;
                            continue;
                        }
                        break;
                    }
                    if (crop != null || mask!=null)
                    {
                        owner.Warn("屏幕尺寸已改变，已停止录制。");
                        owner.Stop();
                        Finish();
                        return;
                    }
                    _converter?.Dispose();
                    _converter = null;
                    using var dxgi = device.QueryInterface<IDXGIDevice>();
                    using var captureDevice = CaptureInterop.AsDevice(dxgi);
                    _surfaces=SourceCadence.SurfaceCount(resized.Width,resized.Height,fps,owner._hevc);
                    pool.Recreate(captureDevice, DirectXPixelFormat.B8G8R8A8UIntNormalized,_surfaces,resized);
                    _size = resized;
                    Resizes++;
                }
                catch (Exception error)
                {
                    Failure = error;
                    owner.Stop();
                    Finish();
                }
            }
        }

        private IMFSample? Allocate()
        {
            try { return allocator.AllocateSample(); }
            catch (SharpGen.Runtime.SharpGenException e) when (e.ResultCode == Vortice.MediaFoundation.ResultCode.SampleallocatorEmpty)
            {
                owner.Drop(ref owner._poolDrops);
                return null;
            }
        }

        private void Enqueue(Direct3D11CaptureFrame frame, long lockTicks)
        {
            long arrivalSw = Stopwatch.GetTimestamp();
            if (_lastArrivalSw != 0)
            {
                long gap = arrivalSw - _lastArrivalSw;
                if (gap > MaxArrivalGapTicks) MaxArrivalGapTicks = gap;
                if (gap > Stopwatch.Frequency/20) ArrivalGaps++;
            }
            Volatile.Write(ref _lastArrivalSw,arrivalSw);
            long time = frame.SystemRelativeTime.Ticks;
            if (!owner._live) owner._clock.Start(time);
            if (!owner._clock.Map(time, out var pts)) return;
            Received++;
            DesktopMask.Plan? plan=null;
            if(mask!=null && !mask.TryRead(out plan))
            {
                // Suppress newly unmasked frames during a live setting change.
                owner.Drop(ref owner._maskDrops);
                return;
            }
            if (pts <= LastPts || pts <= _lastSource) { Skipped++; return; }
            owner.Gaps.Add(pts,time,Stopwatch.GetElapsedTime(0,arrivalSw).Ticks,lockTicks,Ready.Count,_emptyProbes,_lastEmpty);
            _emptyProbes=0;
            _lastEmpty=0;
            if (_lastSource>=0)
            {
                long gap=pts-_lastSource;
                Cadence.Sample(gap);
                if (gap>MaxSourceGap) MaxSourceGap=gap;
                if (gap>TimeSpan.TicksPerSecond/20) SourceGaps++;
                if (gap>2*TimeSpan.TicksPerSecond/fps) PublishTrailing();
            }
            _lastSource=pts;
            // A burst on a 120/144 Hz display can finish between two 60 Hz slots.
            // Retain just its last independent NV12 sample until a newer frame
            // supersedes it. Never retain a WGC texture or wait on the writer.
            bool accepted=_pacer.Accept(pts);
            if (_trailing!=null) Skipped++;
            var sample=_trailing;
            _trailing=null;
            if(!accepted && Ready.Count>=_budget.Backpressure)
            {
                sample?.Dispose();
                Skipped++;
                return;
            }
            sample??=Allocate();
            if (sample is null) return;
            try
            {
                using var texture = CaptureInterop.GetTexture(frame.Surface);
                _converter ??= new Nv12Converter(device, context, (uint)_size.Width, (uint)_size.Height, (uint)fps, canvas, crop,owner._pro?ColorSpaceType.RgbFullG22NoneP709:null);
                long c0 = Stopwatch.GetTimestamp();
                _converter.Convert(texture,sample,plan,owner._pro&&crop==null);
                long cdt = Stopwatch.GetTimestamp() - c0;
                if (cdt > MaxConvertTicks) MaxConvertTicks = cdt;
                if(cdt>Stopwatch.Frequency/fps) SlowConversions++;
                sample.SampleTime = pts;
                if(!accepted)
                {
                    _trailing=sample;
                    sample=null;
                }
                else if (Offer(sample))
                {
                    sample = null;
                    LastPts = pts;
                    owner._live = true;
                }
                else owner.Drop(ref owner._queueDrops);
            }
            finally { sample?.Dispose(); }
        }

        // All calls hold the same gate as FrameArrived. Preserve the actual
        // source timestamp even when the quiet period is detected later.
        private bool PublishTrailing()
        {
            if(_trailing is not { } sample)return false;
            var pts=sample.SampleTime;
            _trailing=null;
            if(pts<=LastPts){Skipped++;sample.Dispose();return false;}
            if(!Offer(sample))
            {
                sample.Dispose();
                owner.Drop(ref owner._queueDrops);
                return false;
            }
            LastPts=pts;
            RecoveredUpdates++;
            return true;
        }

        public bool FlushQuietUpdate()
        {
            lock(owner._gate)
            {
                return !_finished && _trailing!=null &&
                    Stopwatch.GetTimestamp()-_lastArrivalSw>=Stopwatch.Frequency*3/(2*fps) && PublishTrailing();
            }
        }

        public IMFSample? Hold(IMFSample original, long pts)
        {
            var copy = Allocate();
            if (copy is null) return null;
            try
            {
                using var srcBuffer = original.GetBufferByIndex(0);
                using var dstBuffer = copy.GetBufferByIndex(0);
                using var src = srcBuffer.QueryInterface<IMFDXGIBuffer>();
                using var dst = dstBuffer.QueryInterface<IMFDXGIBuffer>();
                var iid = typeof(ID3D11Texture2D).GUID;
                using var from = new ID3D11Texture2D(src.GetResource(iid));
                using var to = new ID3D11Texture2D(dst.GetResource(iid));
                context.CopySubresourceRegion(to, dst.SubresourceIndex, 0, 0, 0, from, src.SubresourceIndex);
                dstBuffer.CurrentLength = srcBuffer.CurrentLength;
                copy.SampleTime = pts;
                return copy;
            }
            catch { copy.Dispose(); throw; }
        }

        public void Finish()
        {
            lock (owner._gate)
            {
                if (_finished) return;
                _finished = true;
                PublishTrailing();
                Ready.CompleteAdding();
                Wake?.Set();
            }
        }

        public void Dispose()
        {
            Finish();
            while (Ready.TryTake(out var item)) item.Dispose();
            Ready.Dispose();
            Wake?.Dispose();
            _converter?.Dispose();
        }
    }
}
