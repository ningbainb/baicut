using System.Runtime.CompilerServices;
using BaiCut.Core;

[assembly: InternalsVisibleTo("BaiCut.Probe")]

namespace BaiCut.Media.Windows;

public sealed record RecordingOptions(string Directory, int Fps = 60, int Resolution = 1080,
    bool Cursor = true, bool SystemAudio = false, bool Microphone = false)
{
    public CaptureCodec Codec {get;init;}
    public bool UseSystemGpu {get;init;}
    public bool CompactWindow {get;init;}
    public FrameRect? Crop { get; init; }
    public bool KeepStems { get; init; }
    public string Title {get;init;}="";
    public DesktopParts Hidden {get;init;}
    public bool SelectedApplicationOnly {get;init;}
    public string? MicrophoneId {get;init;}
    internal int GapHistory { get; init; } = 12;
    internal long GapThreshold { get; init; } = TimeSpan.TicksPerSecond/20;
    internal IDesktopSurfaces? SyntheticDesktop {get;init;}
    internal Action<long, short[]>? TestSystem { get; init; }
    internal Action<long, short[]>? TestSignal { get; init; }
}

public sealed record RecordedClip(string Path, TimeSpan Duration, CaptureSize Size, bool Audio,
    long Received, long Submitted, long Skipped, long Dropped, int Resizes, string? Warning, string Adapter)
{
    public long PoolDrops {get;init;}
    public long QueueDrops {get;init;}
    public long MaskDrops {get;init;}
    public int MaxBuffered {get;init;}
    public CaptureEncoding Encoding {get;init;}
    public TakeEnd EndAction {get;init;}
    public double MaxArrivalGapMs { get; init; }
    public double MaxConvertMs { get; init; }
    public double MaxWriteMs { get; init; }
    public double MaxSourceGapMs { get; init; }
    public int SourceGaps { get; init; }
    public FrameGap? LongInterval { get; init; }
    public int ArrivalGaps { get; init; }
    public int SlowConversions { get; init; }
    public int SlowWrites { get; init; }
    public int RecoveredUpdates { get; init; }
}
