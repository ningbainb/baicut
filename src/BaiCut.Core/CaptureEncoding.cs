namespace BaiCut.Core;

public enum CaptureCodec { H264, Hevc }

/// Windows uses a bitrate target for the two DogSC window quality settings.
/// The codec never changes the selected resolution, frame clock or crop.
public readonly record struct CaptureEncoding
{
    public CaptureCodec Codec {get;private init;}
    public bool Compact {get;private init;}
    public string Label=>Codec==CaptureCodec.Hevc?"HEVC":"H.264";
    public static CaptureEncoding Plan(CaptureCodec codec,bool display,bool compact)=>
        codec==CaptureCodec.Hevc?new(){Codec=codec,Compact=!display && compact}:default;

    public uint Bitrate(uint width,uint height,uint fps)
    {
        double rate=Codec==CaptureCodec.H264?12_000_000:Compact?6_000_000:9_000_000;
        return (uint)Math.Clamp(rate*width*height*fps/(1920*1080*60),256_000,160_000_000);
    }
}
