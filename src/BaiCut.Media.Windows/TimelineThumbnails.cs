using BaiCut.Core;
using System.Runtime.InteropServices;
using Vortice.MediaFoundation;
using Vortice.Direct3D11;
using Vortice.DXGI;
using static Vortice.MediaFoundation.MediaFactory;
using Keys = Vortice.MediaFoundation.MediaTypeAttributeKeys;

namespace BaiCut.Media.Windows;

// The asynchronous reader is owned by a single worker. One file, one video
// decoder, bounded forward decode. The caller consumes the final locked sample
// synchronously and must not retain any pointer to its NV12 planes.
internal sealed class LocalFrames : IDisposable
{
    internal delegate void Receive(nint data,int pitch,int rows);
    private readonly IMFSourceReader _reader;
    private readonly IMFDXGIDeviceManager? _manager;
    public bool Direct=>_manager!=null;
    private const SourceReaderIndex Video=SourceReaderIndex.FirstVideoStream;
    private readonly int _width,_height,_stride;
    private long _next=-1, _epoch;
    private readonly long _frame;
    private readonly VideoAsset _asset;
    private long _lead=-1;
    internal readonly bool Hd, FullRange;

    internal static bool IsHevc(Guid subtype)=>subtype==VideoFormatGuids.Hevc ||
        subtype==VideoFormatGuids.H265 || subtype==VideoFormatGuids.HevcEs;
    private static bool CompressedVideo(Guid subtype)=>subtype==VideoFormatGuids.H264 || IsHevc(subtype);

    internal static bool IsMovie(string path)=>Path.GetExtension(path).ToLowerInvariant() is ".mp4" or ".mov" or ".m4v";
    internal static bool CanRead(VideoAsset asset) =>
        IsMovie(asset.Path) &&
        asset.Width is >=32 and <=4096 && asset.Height is >=32 and <=4096 &&
        (asset.Width&1)==0 && (asset.Height&1)==0;

    // Detect short-GOP material from compressed clean points, before allocating
    // a decoder. A variable or unrecognised stream simply takes the normal path.
    internal static bool HasShortGop(VideoAsset asset)
    {
        MFStartup().CheckError();
        try
        {
            using var reader=MFCreateSourceReaderFromURL(asset.Path,null);
            using var native=reader.GetNativeMediaType(Video,0);
            if(!CompressedVideo(native.GetGUID(Keys.Subtype)))return false;
            reader.SetStreamSelection(SourceReaderIndex.AllStreams,false);
            reader.SetStreamSelection(Video,true);
            int last=-1,groups=0;
            for(int i=0;i<48;i++)
            {
                using var sample=reader.ReadSample(Video,SourceReaderControlFlag.None,out _,out var flags,out _);
                if(sample==null || (flags&SourceReaderFlag.Error)!=0 || i-last>9)break;
                if(sample.GetUInt32(SampleAttributeKeys.CleanPoint,out uint point).Success && point!=0)
                {
                    if(last>=0 && i-last>8)return false;
                    if(last>=0 && ++groups>=4)return true;
                    last=i;
                }
            }
            return false;
        }
        finally {MFShutdown();}
    }

    public LocalFrames(VideoAsset asset,ID3D11Device? gpu=null,bool export=false)
    {
        MFStartup().CheckError();
        try
        {
            _asset=asset;
            _width=asset.Width;
            _height=asset.Height;
            _frame=(long)Math.Round(TimeSpan.TicksPerSecond/Math.Clamp(asset.Fps,1,240));
            using var config=MFCreateAttributes(2);
            if(gpu!=null)
            {
                _manager=MFCreateDXGIDeviceManager();
                _manager.ResetDevice(gpu).CheckError();
                config.Set(SourceReaderAttributeKeys.D3DManager,_manager).CheckError();
            }
            else config.Set(SourceReaderAttributeKeys.DisableDxva,true).CheckError();
            // LowLatency can deliver B pictures out of presentation order.
            // Use normal reordering for a confirmed CTTS lead, retaining
            // the low-latency path for BaiCut's zero-reorder recordings.
            if(!export&&asset.VideoLead==0)config.Set(SinkWriterAttributeKeys.LowLatency,true).CheckError();
            _reader=MFCreateSourceReaderFromURL(asset.Path,config);
            using var native=_reader.GetNativeMediaType(Video,0);
            if (export && ((native.GetUInt32(Keys.TransferFunction, out var transfer).Success && transfer >= 15) ||
                (native.GetUInt64(Keys.PixelAspectRatio, out var aspect).Success && (uint)aspect != (uint)(aspect >> 32))))
                throw new NotSupportedException("Use the system path for HDR or anamorphic video.");
            if (!CompressedVideo(native.GetGUID(Keys.Subtype)) ||
                native.GetUInt32(Keys.VideoRotation,out var rotation).Success && rotation!=0)
                throw new NotSupportedException("Expected an unrotated H.264 or HEVC source.");
            _reader.SetStreamSelection(SourceReaderIndex.AllStreams,false);
            _reader.SetStreamSelection(Video,true);
            using var request=MFCreateMediaType();
            request.Set(Keys.MajorType,MediaTypeGuids.Video).CheckError();
            request.Set(Keys.Subtype,VideoFormatGuids.NV12).CheckError();
            _reader.SetCurrentMediaType(Video,request);
            using var format=_reader.GetCurrentMediaType(Video);
            MFGetAttributeSize(format,Keys.FrameSize,out uint w,out uint h).CheckError();
            if (w!=_width || h!=_height || format.GetGUID(Keys.Subtype)!=VideoFormatGuids.NV12)
                throw new NotSupportedException("Unsupported frame layout.");
            _stride=format.GetUInt32(Keys.DefaultStride,out uint stride).Success ? checked((int)stride) : _width;
            if(_stride<_width || _stride>8192 || (_stride&1)!=0) throw new NotSupportedException("Invalid pitch.");
            Hd=format.GetUInt32(Keys.YuvMatrix,out uint matrix).Success && matrix!=0 ?
                matrix==(uint)VideoTransferMatrix.Bt709 : h>=720;
            FullRange=format.GetUInt32(Keys.VideoNominalRange,out uint range).Success && range==1;
        }
        catch { Dispose(); throw; }
    }

    internal long Stamp {get; private set;}
    internal long End => _next;
    internal int Preroll { get; private set; }
    internal bool Reposition(long target)=>_next<0 || target+60<_next || target-_next>TimeSpan.TicksPerSecond/3;
    public bool Read(long target, Func<bool> cancelled, Receive emit,Action<ID3D11Texture2D,uint>? surface=null,bool sequential=false)
    {
        // SetCurrentPosition returns the preceding clean sample. Some H.264
        // MFTs reset timestamps after that sample in low-latency mode. Anchor
        // the new run to its end, and restore absolute PTS at the next key.
        Preroll=0;
        if (!sequential && Reposition(target))
        {
            _reader.SetCurrentPosition(target);
            _next=-1;
            _epoch=0;
        }
        for(int i=0;i<Mp4SampleTable.MaxChain;i++)
        {
            if (cancelled()) return false;
            using var sample=_reader.ReadSample(Video,SourceReaderControlFlag.None,out _,out var flags,out long raw);
            if ((flags&SourceReaderFlag.Error)!=0) throw new InvalidDataException("Video decoder returned an error.");
            if ((flags&(SourceReaderFlag.NativeMediaTypeChanged|SourceReaderFlag.CurrentMediaTypeChanged))!=0)
            {
                // The Windows video decoder publishes its final aperture on the first sample.
                // Permit that notification, never treat an actual format change as NV12.
                using var active = _reader.GetCurrentMediaType(Video);
                MFGetAttributeSize(active,Keys.FrameSize,out uint w,out uint h).CheckError();
                // 1080-line H.264 streams have 1088 coded lines. Only the
                // top 1080 are visible; UV starts after the last coded row.
                if (w!=_width || (h!=_height && h!=((_height+15)&~15)) ||
                    active.GetGUID(Keys.Subtype)!=VideoFormatGuids.NV12 ||
                    active.GetUInt32(Keys.DefaultStride,out var pitch).Success && pitch!=_stride)
                    throw new NotSupportedException($"Source type changed to {w}x{h}.");
            }
            if(sample==null)
            {
                if((flags&SourceReaderFlag.EndOfStream)!=0) break;
                continue;
            }
            long duration=sample.SampleDuration;
            if(duration<=0) duration=_frame;
            if(_lead<0)_lead=raw>0?_asset.VideoLead:0;
            if(_lead>0&&raw>=_lead-2)raw=Math.Max(0,raw-_lead);
            if (raw==0 && _next>0) _epoch=_next;
            else if (_epoch!=0 && Math.Abs(raw-_next)<=_frame/3) _epoch=0;
            long stamp=checked(raw+_epoch);
            if ((!sequential && stamp>target+_frame/2) || (_next>=0 && stamp<_next-_frame/2)) { _next=-1; return false; }
            Stamp=stamp;
            _next=checked(stamp+duration);
            if (!sequential && _next<=target+50) { ++Preroll; continue; }
            if(Direct && surface!=null)
            {
                using var plane=sample.GetBufferByIndex(0);
                using var dxgi=plane.QueryInterface<IMFDXGIBuffer>();
                using var texture=new ID3D11Texture2D(dxgi.GetResource(typeof(ID3D11Texture2D).GUID));
                var desc=texture.Description;
                if(desc.Format!=Format.NV12 || desc.Width<_width || desc.Height<_height ||
                   desc.Width>_width+63 || desc.Height>_height+63 || dxgi.SubresourceIndex>=desc.ArraySize)
                    throw new NotSupportedException("Unsupported DXVA surface");
                if(cancelled())return false;
                surface(texture,dxgi.SubresourceIndex);
                return true;
            }
            using var buffer=sample.ConvertToContiguousBuffer();
            buffer.Lock(out var ptr,out _,out int bytes);
            try
            {
                int rows=bytes*2/(3*_stride);
                if(ptr==0 || rows<_height || rows>(_height+63) || (rows&1)!=0 || bytes!=rows*_stride*3/2)
                    throw new NotSupportedException("Unknown NV12 alignment.");
                if (cancelled()) return false;
                emit(ptr,_stride,rows);
                return true;
            }
            finally { buffer.Unlock(); }
        }
        _next=-1;
        return false;
    }

    public void Dispose()
    {
        _reader?.Dispose();
        _manager?.Dispose();
        MFShutdown();
    }
}

public static class TimelineThumbnails
{
    public static Task<byte[][]?> LoadAsync(VideoAsset source,int width,int height,int count,CancellationToken token)
    {
        if (!LocalFrames.CanRead(source) || width is <1 or >320 || height is <1 or >400 || count is <1 or >32)
            return Task.FromResult<byte[][]?>(null);
        return Task.Run(()=>Read(source,width,height,count,token),token);
    }

    private static byte[][]? Read(VideoAsset source,int width,int height,int count,CancellationToken token)
    {
        try
        {
            using var reader=new LocalFrames(source);
            var frames=new byte[count][];
            for(int n=0;n<count;n++)
            {
                token.ThrowIfCancellationRequested();
                long time=EditSession.Time((long)(source.Duration*(n+.5)/count)).Ticks;
                if (!reader.Read(time,()=>token.IsCancellationRequested,(ptr,pitch,rows) =>
                    frames[n]=Downsample(ptr,source.Width,source.Height,pitch,rows,width,height,reader.Hd,reader.FullRange))) return null;
            }
            return frames;
        }
        catch (OperationCanceledException) { throw; }
        catch (Exception) { return null; }
    }

    internal static byte[] Downsample(nint ptr,int w,int h,int stride,int rows,int width,int height,bool hd,bool full)
    {
        var pixels=GC.AllocateUninitializedArray<byte>(width*height*4);
        static byte Channel(int v)=>(byte)Math.Clamp((v+128)>>8,0,255);
        int i=0;
        for(int y=0;y<height;y++)
        {
            int sy=(2*y+1)*h/(2*height);
            int yt=stride*sy, uv=stride*rows+stride*(sy/2);
            for(int x=0;x<width;x++)
            {
                int sx=(2*x+1)*w/(2*width);
                int ci=uv+(sx&~1);
                int value=Marshal.ReadByte(ptr,yt+sx);
                int luma=full ? 256*value : 298*(value-16);
                int u=Marshal.ReadByte(ptr,ci)-128, v=Marshal.ReadByte(ptr,ci+1)-128;
                if(full) {u=u*224/255; v=v*224/255;}
                pixels[i++]=Channel(luma+(hd ? 541 : 516)*u);
                pixels[i++]=Channel(luma-(hd ? 55 : 100)*u-(hd ? 136 : 208)*v);
                pixels[i++]=Channel(luma+(hd ? 459 : 409)*v);
                pixels[i++]=255;
            }
        }
        return pixels;
    }
}
