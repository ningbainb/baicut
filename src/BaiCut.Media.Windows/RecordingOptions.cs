using System.Runtime.CompilerServices;
using BaiCut.Core;

[assembly: InternalsVisibleTo("BaiCut.Probe")]

namespace BaiCut.Media.Windows;

public sealed record RecordingOptions(string Directory, int Fps = 60, int Resolution = 1080,
    bool Cursor = true, bool SystemAudio = false, bool Microphone = false)
{
    internal Action<long, short[]>? TestSignal { get; init; }
}

public sealed record RecordedClip(string Path, TimeSpan Duration, CaptureSize Size, bool Audio,
    long Received, long Submitted, long Skipped, long Dropped, int Resizes, string? Warning, string Adapter);
