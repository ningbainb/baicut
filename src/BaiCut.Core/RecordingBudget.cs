namespace BaiCut.Core;

/// Reserve a pending sample, the most recent update and four encoder inputs
/// outside the bounded writer queue. No waiting for disk space on the GPU path.
public readonly record struct RecordingBudget(int Initial,int Queue)
{
    public int CaptureFrames=>3;
    public int Maximum=>Queue+6;
    // Offline rendering has no live capture queue, pending or trailing frame.
    // Keep enough slack for the encoder and overlap, avoiding four UHD copies.
    public int ExportMaximum { get; private init; }=Queue+6;
    public int Backpressure=>Math.Max(2,Queue/2);
    public long EstimateBytes(int width,int height)=>((long)width*height)*(CaptureFrames*8+Maximum*3)/2;
    public static RecordingBudget For(int width,int height)=>((long)width*height) switch
    {
        >2560*1440=>new(3,5) { ExportMaximum=7 },
        >1920*1080=>new(4,7),
        _=>new(4,8)
    };
    // Five seconds between polls. Allow a second interval for VBR surges
    // and leave some space for MP4 finalization even at the maximum bitrate.
    public static int ReserveMiB(uint bitsPerSecond)=>Math.Max(96,32+(int)Math.Ceiling(bitsPerSecond*10d/8/1048576));
}
