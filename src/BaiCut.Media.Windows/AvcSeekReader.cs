using System.Runtime.InteropServices;
using Vortice.MediaFoundation;
using Vortice.Direct3D11;
using static Vortice.MediaFoundation.MediaFactory;
using Keys = Vortice.MediaFoundation.MediaTypeAttributeKeys;

namespace BaiCut.Media.Windows;

// Optional fast path for exact seeks into long GOP AVC. Simple local MP4s use
// validated sample tables. MF handles other layouts and ranges. No FFmpeg file,
// URL, network or device entry point is linked into the companion library.
internal sealed class AvcSeekReader : IOriginalRangeReader
{
    private const string Library="BaiCut.Avc.dll";
    private const SourceReaderIndex Video=SourceReaderIndex.FirstVideoStream;
    private const DllImportSearchPath Search=DllImportSearchPath.AssemblyDirectory|DllImportSearchPath.System32;
    [DllImport(Library,ExactSpelling=true),DefaultDllImportSearchPaths(Search)]
    private static extern int bc_avc_abi();
    [DllImport(Library,ExactSpelling=true),DefaultDllImportSearchPaths(Search)]
    private static extern nint bc_avc_open(int width,int height,int threads);
    [DllImport(Library,ExactSpelling=true),DefaultDllImportSearchPaths(Search)]
    private static extern int bc_avc_begin(nint handle);
    [DllImport(Library,ExactSpelling=true),DefaultDllImportSearchPaths(Search)]
    private static extern int bc_avc_park(nint handle);
    [DllImport(Library,ExactSpelling=true),DefaultDllImportSearchPaths(Search)]
    private static extern int bc_avc_push(nint handle,nint src,int size,long pts,int flags,long duration);
    [DllImport(Library,ExactSpelling=true),DefaultDllImportSearchPaths(Search)]
    private static extern int bc_avc_ready(nint handle,out long stamp,out long duration);
    [DllImport(Library,ExactSpelling=true),DefaultDllImportSearchPaths(Search)]
    private static extern int bc_avc_drain(nint handle,int begin);
    [DllImport(Library,ExactSpelling=true),DefaultDllImportSearchPaths(Search)]
    private static extern int bc_avc_copy(nint handle,nint dst,int bytes,long pts);
    [DllImport(Library,ExactSpelling=true),DefaultDllImportSearchPaths(Search)]
    private static extern void bc_avc_close(nint handle);

    private readonly IMFSourceReader _demux;
    private readonly int _width,_height;
    private readonly long _period;
    private readonly bool _plane;
    private nint _decoder;
    private bool _disposed,_checkedTable;
    private AvcPacketSource? _packets;
    public bool DirectPackets {get;private set;}
    public VideoAsset Source {get;}
    public bool Hd {get;}
    private byte[]? _pageBuffer;
    public bool FullRange {get;}
    public long Stamp {get;private set;}
    public long End {get;private set;}

    public static bool Available=>Environment.ProcessorCount>=8 &&
        File.Exists(Path.Combine(AppContext.BaseDirectory,Library));

    public AvcSeekReader(VideoAsset source,bool background=false,bool plane=false)
    {
        Source=source;_plane=plane;
        if(!(plane?LocalFrames.CanRead(source):OriginalFrames.Eligible(source)) || bc_avc_abi()!=4)throw new NotSupportedException("AVC reader");
        MFStartup().CheckError();
        try
        {
            _width=source.Width;_height=source.Height;
            _period=(long)Math.Round(TimeSpan.TicksPerSecond/Math.Clamp(source.Fps,1,120));
            _demux=MFCreateSourceReaderFromURL(source.Path,null);
            using var native=_demux.GetNativeMediaType(Video,0);
            if(native.GetGUID(Keys.Subtype)!=VideoFormatGuids.H264 ||
               native.GetUInt32(Keys.VideoRotation,out uint rotation).Success && rotation!=0)
                throw new NotSupportedException("Only unrotated local AVC supported.");
            _demux.SetStreamSelection(SourceReaderIndex.AllStreams,false);
            _demux.SetStreamSelection(Video,true);
            Hd=native.GetUInt32(Keys.YuvMatrix,out uint matrix).Success && matrix!=0 ?
                matrix==(uint)VideoTransferMatrix.Bt709 : _height>=720;
            FullRange=native.GetUInt32(Keys.VideoNominalRange,out uint range).Success && range==1;
            int threads=plane?1:background?3:Math.Clamp(Environment.ProcessorCount/2,4,6);
            _decoder=bc_avc_open(_width,_height,threads);
            if(_decoder==0)throw new NotSupportedException("No AVC decoder");
        }
        catch{Dispose();throw;}
    }

    internal bool Park()
    {
        Stamp=End=-1;
        _pageBuffer=null;
        return bc_avc_park(_decoder)==1;
    }

    private bool Begin(long target)
    {
        Stamp=End=-1;
        _demux.SetCurrentPosition(target);
        return bc_avc_begin(_decoder)==1;
    }

    // Read and submit one complete MF access unit. FFmpeg retains only
    // its own compressed packet, never the locked Media Foundation buffer.
    private bool Push(IMFSample sample,long stamp,long duration,bool first,long target,bool dependency=false)
    {
        if(stamp<0)return false;
        bool clean=first && sample.GetUInt32(SampleAttributeKeys.CleanPoint,out uint key).Success && key!=0;
        if(first && (!clean || stamp>target+50))return false;
        using var data=sample.ConvertToContiguousBuffer();
        data.Lock(out var ptr,out _,out var length);
        try {return bc_avc_push(_decoder,ptr,length,stamp,(clean?1:0)|(dependency?2:0),duration)==1;}
        finally {data.Unlock();}
    }

    private const SourceReaderFlag Invalid=SourceReaderFlag.Error|SourceReaderFlag.CurrentMediaTypeChanged|
        SourceReaderFlag.NativeMediaTypeChanged;

    private void PrepareTable()
    {
        if(_checkedTable)return;
        _checkedTable=true;
        _packets=AvcPacketSource.Open(Source);
    }

    private bool Copy(long stamp,long end,Func<bool> cancelled,ref byte[]? unpacked,
        Action<nint,int,int,bool,bool> emit)
    {
        int size=checked(_width*_height*3/2);
        if(unpacked==null || unpacked.Length<size)unpacked=GC.AllocateUninitializedArray<byte>(size,pinned:true);
        nint pixels=Marshal.UnsafeAddrOfPinnedArrayElement(unpacked,0);
        if(bc_avc_copy(_decoder,pixels,size,stamp)!=1 || cancelled())return false;
        Stamp=stamp;End=end;
        emit(pixels,_width,_height,Hd,FullRange);
        GC.KeepAlive(unpacked);
        return true;
    }

    private bool FromTable(AvcPacketSource source,long target,Func<bool> cancelled,
        ref byte[]? unpacked,Action<nint,int,int,bool,bool> emit)
    {
        if(!source.Table.Locate(target+50,out int first,out int last) || bc_avc_begin(_decoder)!=1)return false;
        for(int i=first;i<=last;i++)
        {
            if(cancelled() || !source.Read(i,i==first,out var ptr,out int size,out long stamp,out long end))return false;
            if(bc_avc_push(_decoder,ptr,size,stamp,(i==first?1:0)|(i==last?0:2),end-stamp)!=1)return false;
            if(i==last)return Copy(stamp,end,cancelled,ref unpacked,emit);
        }
        return false;
    }

    internal bool Read(long target,Func<bool> cancelled,ref byte[]? unpacked,
        Action<nint,int,int,bool,bool> emit)
    {
        DirectPackets=false;
        if(cancelled())return false;
        PrepareTable();
        if(_packets!=null)
        {
            try
            {
                if(FromTable(_packets,target,cancelled,ref unpacked,emit))
                {
                    DirectPackets=true;
                    return true;
                }
            }
            catch(IOException){ /* retry via the system reader below */ }
            if(cancelled())return false;
            _packets.Dispose();_packets=null;
        }
        if(cancelled() || !Begin(target))return false;
        bool first=true;
        for(int i=0;i<240 && !cancelled();i++)
        {
            using var sample=_demux.ReadSample(Video,SourceReaderControlFlag.None,out _,out var flags,out long stamp);
            if((flags&Invalid)!=0)return false;
            if(sample==null)
            {
                if((flags&SourceReaderFlag.EndOfStream)!=0)return false;
                continue;
            }
            long duration=sample.SampleDuration;
            if(duration<=0)duration=_period;
            long end=checked(stamp+duration);
            bool dependency=stamp>target+50 || end<=target+50;
            if(!Push(sample,stamp,duration,first,target,dependency))return false;
            first=false;
            if(dependency)continue;
            return Copy(stamp,end,cancelled,ref unpacked,emit);
        }
        return false;
    }

    // An indexed pause needs no decoding at all. On a partially indexed
    // source, prepare its worker tables on a small prefix, after showing
    // the pause and without guessing or caching any future seek target.
    internal void Prime(Func<bool> cancelled)
    {
        if(cancelled())return;
        PrepareTable();
        if(cancelled() || !Begin(0))return;
        for(int n=0;n<10 && !cancelled();++n)
        {
            using var sample=_demux.ReadSample(Video,SourceReaderControlFlag.None,out _,out var flags,out long stamp);
            if((flags&Invalid)!=0 || sample==null || !Push(sample,stamp,_period,n==0,0))break;
        }
        bc_avc_begin(_decoder); // flush pictures, retaining only the reusable pool
    }

    // Index in presentation order with the same decoder and bounded pool.
    // No second D3D device, GPU readback ring or full-size hardware pool.
    public bool Range(long start,long end,Action<MappedSubresource,int,long,long> save,Func<bool> abort)
    {
        if(!Begin(start))return false;
        int size=checked(_width*_height*3/2);
        var page=_pageBuffer??=GC.AllocateUninitializedArray<byte>(size,pinned:true);
        nint data=Marshal.UnsafeAddrOfPinnedArrayElement(page,0);
        bool first=true,draining=false;
        for(long i=0;_plane || i<512;i++)
        {
            if((_plane || (i&3)==0) && abort())return false;
            if(!draining)
            {
                using var sample=_demux.ReadSample(Video,SourceReaderControlFlag.None,out _,out var flags,out long time);
                if((flags&Invalid)!=0)return false;
                if(sample!=null)
                {
                    long length=sample.SampleDuration;
                    if(!Push(sample,time,length>0?length:_period,first,start))return false;
                    first=false;
                }
                else if((flags&SourceReaderFlag.EndOfStream)==0)continue;
                else
                {
                    draining=true;
                    if(bc_avc_drain(_decoder,1)<=0)break;
                }
            }
            else if(bc_avc_drain(_decoder,0)<=0)break;
            int ready=bc_avc_ready(_decoder,out long stamp,out long duration);
            if(ready<0)return false;
            if(ready==0)continue;
            long until=checked(stamp+duration);
            if(until<=start+50)continue;
            if(stamp+50>=end || bc_avc_copy(_decoder,data,size,stamp)!=1)return false;
            save(new MappedSubresource(data,(uint)_width,(uint)size),_height,stamp,until);
            if(until+50>=end)return true;
        }
        return false;
    }

    public void Dispose()
    {
        if(_disposed)return;
        _disposed=true;
        if(_decoder!=0){bc_avc_close(_decoder);_decoder=0;}
        _packets?.Dispose();
        _demux?.Dispose();
        MFShutdown();
    }
}
