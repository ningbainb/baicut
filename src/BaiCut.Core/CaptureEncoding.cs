namespace BaiCut.Core;

public enum CaptureCodec { H264, Hevc, ProRes422 }

/// Windows uses a bitrate target for the two DogSC window quality settings.
/// The codec never changes the selected resolution, frame clock or crop.
public readonly record struct CaptureEncoding
{
    public CaptureCodec Codec {get;private init;}
    public bool Compact {get;private init;}
    public string Label=>Codec switch{CaptureCodec.Hevc=>"HEVC",CaptureCodec.ProRes422=>"ProRes 422",_=>"H.264"};
    public string Extension=>Codec==CaptureCodec.ProRes422?".mov":".mp4";
    public static CaptureEncoding Plan(CaptureCodec codec,bool display,bool compact)=>
        codec==CaptureCodec.ProRes422?new(){Codec=codec}:codec==CaptureCodec.Hevc?new(){Codec=codec,Compact=!display && compact}:default;

    public uint Bitrate(uint width,uint height,uint fps)
    {
        if(Codec==CaptureCodec.ProRes422)
            return (uint)Math.Clamp(147000000d*width*height*fps/(1920*1080*30),5000000d,2000000000d);
        double rate=Codec==CaptureCodec.H264?12_000_000:Compact?6_000_000:9_000_000;
        return (uint)Math.Clamp(rate*width*height*fps/(1920*1080*60),256_000,160_000_000);
    }
}
