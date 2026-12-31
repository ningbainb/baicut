using BaiCut.Core;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Vortice.MediaFoundation;
using Vortice.Direct3D11;
using static Vortice.MediaFoundation.MediaFactory;
using Keys = Vortice.MediaFoundation.MediaTypeAttributeKeys;

namespace BaiCut.Media.Windows;

// Optional fast path for exact seeks into long GOP AVC and HEVC. Simple local MP4s use
// validated sample tables. MF handles other layouts and ranges. No FFmpeg file,
// URL, network or device entry point is linked into the companion library.
internal sealed class VideoSeekReader : IOriginalRangeReader
{
    private const string Library="BaiCut.Avc.dll";
    private const SourceReaderIndex Video=SourceReaderIndex.FirstVideoStream;
    private const DllImportSearchPath Search=DllImportSearchPath.AssemblyDirectory|DllImportSearchPath.System32;
    [DllImport(Library,ExactSpelling=true),DefaultDllImportSearchPaths(Search)]
    private static extern int bc_avc_abi();
    [DllImport(Library,ExactSpelling=true),DefaultDllImportSearchPaths(Search)]
    private static extern nint bc_avc_open_codec(int width,int height,int threads,int hevc);
    [DllImport(Library,ExactSpelling=true),DefaultDllImportSearchPaths(Search)]
    private static extern int bc_avc_begin(nint handle);
    [DllImport(Library,ExactSpelling=true),DefaultDllImportSearchPaths(Search)]
    private static extern int bc_avc_park(nint handle);
    [DllImport(Library,ExactSpelling=true),DefaultDllImportSearchPaths(Search)]
    private static extern nint bc_avc_anchor(nint handle,int step,long goal,int bytes);
    [DllImport(Library,ExactSpelling=true),DefaultDllImportSearchPaths(Search)]
    private static extern int bc_avc_saved(nint handle,long pts);
    [DllImport(Library,ExactSpelling=true),DefaultDllImportSearchPaths(Search)]
    private static extern void bc_avc_taken(nint handle);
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

    private sealed record Descriptor(long Bytes,long Modified,bool Hevc,bool Hd,bool FullRange);
    private static readonly ConditionalWeakTable<VideoAsset,Descriptor> Descriptors=new();
    private IMFSourceReader? _demux;
    private IMFSourceReader Demux
    {
        get
        {
            if(_demux!=null)return _demux;
            var reader=MFCreateSourceReaderFromURL(Source.Path,null);
            try
            {
                reader.SetStreamSelection(SourceReaderIndex.AllStreams,false);
                reader.SetStreamSelection(Video,true);
                return _demux=reader;
            }
            catch{reader.Dispose();throw;}
        }
    }

    private Descriptor Describe(VideoAsset asset)
    {
        var file=new FileInfo(asset.Path);
        using var native=Demux.GetNativeMediaType(Video,0);
        var subtype=native.GetGUID(Keys.Subtype);
        bool hevc=LocalFrames.IsHevc(subtype);
        if((subtype!=VideoFormatGuids.H264 && !hevc) ||
            native.GetUInt32(Keys.VideoRotation,out uint rotation).Success && rotation!=0)
            throw new NotSupportedException("Unsupported codec or rotation.");
        bool hd=native.GetUInt32(Keys.YuvMatrix,out uint matrix).Success && matrix!=0?
            matrix==(uint)VideoTransferMatrix.Bt709:_height>=720;
        bool full=native.GetUInt32(Keys.VideoNominalRange,out uint range).Success && range==1;
        return new(file.Length,file.LastWriteTimeUtc.Ticks,hevc,hd,full);
    }
    private readonly int _width,_height;
    private readonly long _period;
    private readonly bool _plane;
    internal bool Hevc {get;}
    private nint _decoder;
    private bool _disposed,_checkedTable;
    private Mp4PacketSource? _packets;
    public bool DirectPackets {get;private set;}
    private long _progress;
    internal bool Advancing=>Environment.TickCount64-Interlocked.Read(ref _progress)<140;
    internal int ReferenceDepth {get;private set;}=-1;
    internal int PacketDepth {get;private set;}=-1;
    private byte[]? _restoreBuffer;
    public VideoAsset Source {get;}
    public bool Hd {get;}
    private byte[]? _pageBuffer;
    public bool FullRange {get;}
    public long Stamp {get;private set;}
    public long End {get;private set;}

    public static bool Available=>Environment.ProcessorCount>=8 &&
        File.Exists(Path.Combine(AppContext.BaseDirectory,Library));

    public VideoSeekReader(VideoAsset source,bool background=false,bool plane=false,bool compact=false)
    {
        Source=source;_plane=plane;
        if(!(plane?LocalFrames.CanRead(source):OriginalFrames.Eligible(source)) || bc_avc_abi()!=5)throw new NotSupportedException("Video seek reader");
        MFStartup().CheckError();
        try
        {
            _width=source.Width;_height=source.Height;
            _period=(long)Math.Round(TimeSpan.TicksPerSecond/Math.Clamp(source.Fps,1,120));
            // One immutable description per open asset. The video, metadata
            // and reader retire independently. Never share a live demuxer.
            var description=Descriptors.GetValue(source,Describe);
            var file=new FileInfo(source.Path);
            if(file.Length!=description.Bytes || file.LastWriteTimeUtc.Ticks!=description.Modified)
                throw new IOException("The source changed while the editor was open.");
            Hevc=description.Hevc;Hd=description.Hd;FullRange=description.FullRange;
            // Each background 4K frame thread retains its own decoding
            // workspace. Reserve the wider worker pool for user seeks.
            int threads=plane?1:compact?2:background?(Hevc && Environment.ProcessorCount>=12?4:3):
                Math.Clamp(Environment.ProcessorCount/2,4,6);
            _decoder=bc_avc_open_codec(_width,_height,threads,Hevc?1:0);
            if(_decoder==0)throw new NotSupportedException("No native video decoder");
        }
        catch{Dispose();throw;}
    }

    internal bool Park()
    {
        Stamp=End=-1;
        _pageBuffer=_restoreBuffer=null;
        return bc_avc_park(_decoder)==1;
    }

    private bool Begin(long target)
    {
        Stamp=End=-1;
        Demux.SetCurrentPosition(target);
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
        _packets=Mp4PacketSource.Open(Source);
        if(_packets!=null && _packets.Table.Hevc!=Hevc){_packets.Dispose();_packets=null;}
        if(_packets!=null){_demux?.Dispose();_demux=null;}
    }

    private bool Copy(long stamp,long end,Func<bool> cancelled,ref byte[]? unpacked,
        Action<nint,int,int,bool,bool> emit,long? decoderStamp=null)
    {
        int size=checked(_width*_height*3/2);
        if(unpacked==null || unpacked.Length<size)unpacked=GC.AllocateUninitializedArray<byte>(size,pinned:true);
        nint pixels=Marshal.UnsafeAddrOfPinnedArrayElement(unpacked,0);
        if(bc_avc_copy(_decoder,pixels,size,decoderStamp??stamp)!=1 || cancelled())return false;
        Stamp=stamp;End=end;
        emit(pixels,_width,_height,Hd,FullRange);
        GC.KeepAlive(unpacked);
        return true;
    }

    // The native reference API uses the frame number relative to this IDR.
    // Translate back to the original sample's PTS before publishing a frame.
    private bool RestoreAndDecode(Mp4PacketSource source,int first,int reference,int last,
        Func<bool> cancelled,ref byte[]? unpacked,Action<nint,int,int,bool,bool> emit)
    {
        int depth=reference-first;
        bool Feed(int sample,int label,bool sync=false)
        {
            Interlocked.Exchange(ref _progress,Environment.TickCount64);
            if(cancelled() || !source.Read(sample,sync,out var data,out int bytes,out _,out _))return false;
            return bc_avc_push(_decoder,data,bytes,label,sync?1:0,1)==1;
        }
        if(Hevc)
        {
            // Recreate the two immediately preceding list entries with
            // header-only packets. The real anchor restores pixels and
            // temporal predictors. No synthetic predecessor can be output.
            if(!Feed(first,depth-2,true) || !Feed(first+1,depth-1) || !Feed(reference,depth))return false;
        }
        else if(!Feed(first,depth,true))return false;
        for(int i=reference+1;i<=last;i++)if(!Feed(i,i-first))return false;
        var frame=source.Table.Frame(last);
        if(!Copy(frame.Stamp,frame.End,cancelled,ref unpacked,emit,last-first))return false;
        ReferenceDepth=depth;
        return true;
    }

    // Null = unsupported; false = preempted. A completed group stores
    // reference states only. All requested output samples remain uncached.
    internal bool? BuildReferences(long start,long end,SeekReferences store,Func<bool> abort,
        Func<long> room,Action<MappedSubresource,long,long>? thumbnail,Func<long,long,bool>? wantsThumbnail)
    {
        if(((_width|_height)&15)!=0)return null;
        PrepareTable();
        var input=_packets;
        if(input==null || !input.Table.Locate(start+50,out int first,out _))return null;
        var table=input.Table;
        int stride=Mp4SampleTable.ReferenceStep(Hevc);
        var info=new FileInfo(Source.Path);
        while(first<table.SampleCount && table.Frame(first).Stamp+50<end)
        {
            int until=table.GroupEnd(first);
            int length=until-first;
            if(length<=(Hevc?24:72) || length>Mp4SampleTable.MaxChain)return null;
            if(store.Finished(Source.Id,first)){first=until;continue;}
            if(abort())return false;
            int layout=table.PacketLayout(first);
            // A thumbnail that has not been produced still needs a real decode.
            bool needsThumbnail=wantsThumbnail?.Invoke(table.Frame(first).Stamp,table.Frame(until-1).End)==true;
            if(!needsThumbnail && store.ShareGroup(Source.Id,first,layout,input,abort))
            {first=until;continue;}
            if(abort())return false;
            if(bc_avc_begin(_decoder)!=1)return null;
            try
            {
                var storage=bc_avc_anchor(_decoder,stride,-1,0);
                if(storage==0)return null;
                int decoded=0;
                for(int i=0;i<length+16 && decoded<length;i++)
                {
                    if((i&3)==0 && abort())return false;
                    if(i<length)
                    {
                        if(!input.Read(first+i,i==0,out var ptr,out int bytes,out _,out _) ||
                           bc_avc_push(_decoder,ptr,bytes,i,i==0?1:0,1)!=1)return null;
                    }
                    else if(bc_avc_drain(_decoder,i==length?1:0)<=0)return null;
                    int ready=bc_avc_ready(_decoder,out long n,out _);
                    if(ready<0)return null;
                    if(ready==0)continue;
                    if(n!=decoded++)return null;
                    int sample=first+(int)n;
                    if(n!=0 && n%stride==0)
                    {
                        int size=bc_avc_saved(_decoder,n);
                        if(size<=0)return null;
                        store.Save(Source,info,sample,storage,size,room());
                        bc_avc_taken(_decoder);
                    }
                    if(thumbnail!=null && wantsThumbnail!=null)
                    {
                        var at=table.Frame(sample);
                        if(wantsThumbnail(at.Stamp,at.End))
                        {
                            int size=checked(_width*_height*3/2);
                            var page=_pageBuffer??=GC.AllocateUninitializedArray<byte>(size,pinned:true);
                            var data=Marshal.UnsafeAddrOfPinnedArrayElement(page,0);
                            if(bc_avc_copy(_decoder,data,size,n)!=1)return null;
                            thumbnail(new MappedSubresource(data,(uint)_width,(uint)size),at.Stamp,at.End);
                            GC.KeepAlive(page);
                        }
                    }
                }
                if(decoded!=length)return null;
                store.Finish(Source.Id,first,layout);
            }
            finally{bc_avc_begin(_decoder);}
            first=until;
        }
        return true;
    }

    private bool FromTable(Mp4PacketSource source,SeekReferences? store,long target,Func<bool> cancelled,
        ref byte[]? unpacked,Action<nint,int,int,bool,bool> emit)
    {
        if(!source.Table.Locate(target+50,out int first,out int last) || bc_avc_begin(_decoder)!=1)return false;
        PacketDepth=last-first;
        int preferred=Mp4SampleTable.ReferenceBefore(first,last,Hevc);
        int step=Mp4SampleTable.ReferenceStep(Hevc);
        int reference=store?.Previous(Source.Id,first,preferred,step)??-1;
        int stored=reference;
        if(store!=null && preferred>=first && last-first>step*2 && (reference<0 || preferred-reference>step))
        {
            int prior=store.RepeatOrigin(Source.Id,first,source,cancelled);
            if(prior>=0)
            {
                int found=store.Previous(Source.Id,prior,prior+(preferred-first),step);
                if(found>=0 && (reference<0 || found-prior>reference-first))
                {stored=found;reference=first+found-prior;}
            }
        }
        if(store!=null && reference>=0)
        {
            bool armed=false;
            nint Allocate(int bytes)
            {
                var ptr=bc_avc_anchor(_decoder,0,reference-first,bytes);
                armed=ptr!=0;
                return ptr;
            }
            if(store.Restore(Source,stored,Allocate,ref _restoreBuffer,cancelled) &&
               RestoreAndDecode(source,first,reference,last,cancelled,ref unpacked,emit))return true;
            if(cancelled() || armed && bc_avc_begin(_decoder)!=1)return false;
        }
        for(int i=first;i<=last;i++)
        {
            Interlocked.Exchange(ref _progress,Environment.TickCount64);
            if(cancelled() || !source.Read(i,i==first,out var ptr,out int size,out long stamp,out long end))return false;
            if(bc_avc_push(_decoder,ptr,size,stamp,(i==first?1:0)|(i==last?0:2),end-stamp)!=1)return false;
            if(i==last)return Copy(stamp,end,cancelled,ref unpacked,emit);
        }
        return false;
    }

    internal bool Read(long target,Func<bool> cancelled,ref byte[]? unpacked,
        Action<nint,int,int,bool,bool> emit,SeekReferences? store=null)
    {
        Interlocked.Exchange(ref _progress,Environment.TickCount64);
        DirectPackets=false;
        ReferenceDepth=PacketDepth=-1;
        if(cancelled())return false;
        PrepareTable();
        if(_packets!=null)
        {
            try
            {
                if(FromTable(_packets,store,target,cancelled,ref unpacked,emit))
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
        for(int i=0;i<Mp4SampleTable.MaxChain && !cancelled();i++)
        {
            Interlocked.Exchange(ref _progress,Environment.TickCount64);
            using var sample=Demux.ReadSample(Video,SourceReaderControlFlag.None,out _,out var flags,out long stamp);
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
        if(_packets is { } input && bc_avc_begin(_decoder)==1)
        {
            int limit=Math.Min(input.Table.GroupEnd(0),10);
            for(int n=0;n<limit && !cancelled();n++)
            {
                if(!input.Read(n,n==0,out var data,out int count,out var stamp,out var end) ||
                    bc_avc_push(_decoder,data,count,stamp,n==0?1:0,end-stamp)!=1)break;
            }
            bc_avc_begin(_decoder);
            return;
        }
        if(cancelled() || !Begin(0))return;
        for(int n=0;n<10 && !cancelled();++n)
        {
            using var sample=Demux.ReadSample(Video,SourceReaderControlFlag.None,out _,out var flags,out long stamp);
            if((flags&Invalid)!=0 || sample==null || !Push(sample,stamp,_period,n==0,0))break;
        }
        bc_avc_begin(_decoder); // flush pictures, retaining only the reusable pool
    }

    // Index in presentation order with the same decoder and bounded pool.
    // No second D3D device, GPU readback ring or full-size hardware pool.
    public bool Range(long start,long end,Action<MappedSubresource,int,long,long> save,Func<bool> abort)
    {
        int size=checked(_width*_height*3/2);
        var page=_pageBuffer??=GC.AllocateUninitializedArray<byte>(size,pinned:true);
        return PlayForward(start,end,(stamp,until)=>
        {
            if(!CopyReady(page,stamp))return false;
            save(new MappedSubresource(Marshal.UnsafeAddrOfPinnedArrayElement(page,0),(uint)_width,(uint)size),
                _height,stamp,until);
            GC.KeepAlive(page);
            return true;
        },abort);
    }

    // A producer hands us an exclusively owned, pinned slot. Writing NV12
    // into that slot avoids retaining and copying another full image per feed.
    internal bool CopyReady(byte[] pinned,long stamp)
    {
        int result=bc_avc_copy(_decoder,Marshal.UnsafeAddrOfPinnedArrayElement(pinned,0),pinned.Length,stamp);
        GC.KeepAlive(pinned);
        return result==1;
    }

    internal bool PlayForward(long start,long end,Func<long,long,bool> deliver,Func<bool> abort)
    {
        // Zero-reorder MP4s can feed the same pinned ring directly from a
        // sequential file. On any layout change restart MF at the first
        // undelivered timestamp, never republish earlier frames.
        if(_plane)
        {
            PrepareTable();
            if(_packets is { } stream && stream.Table.Locate(start+50,out int key,out _) && bc_avc_begin(_decoder)==1)
            {
                int nextKey=key;
                for(int n=key;n<stream.Table.SampleCount;n++)
                {
                    if(abort())return false;
                    bool clean=n==nextKey;
                    if(clean)nextKey=stream.Table.GroupEnd(n);
                    if(!stream.Read(n,clean,out var bytes,out int count,out var at,out var stop) ||
                        bc_avc_push(_decoder,bytes,count,at,clean?1:0,stop-at)!=1 ||
                        bc_avc_ready(_decoder,out var actual,out _)!=1 || actual!=at)break;
                    if(stop<=start+50)continue;
                    if(at+50>=end || !deliver(at,stop))return false;
                    if(stop+50>=end)return true;
                    start=stop;
                }
                _packets.Dispose();_packets=null;
            }
        }
        if(!Begin(start))return false;
        bool first=true,draining=false;
        for(long i=0;_plane || i<Mp4SampleTable.MaxChain+512;i++)
        {
            if((_plane || (i&3)==0) && abort())return false;
            if(!draining)
            {
                using var sample=Demux.ReadSample(Video,SourceReaderControlFlag.None,out _,out var flags,out long time);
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
            // HEVC may release multiple delayed pictures at an IDR. Pull
            // every available output before submitting the next access unit.
            while(true)
            {
                int ready=bc_avc_ready(_decoder,out long stamp,out long duration);
                if(ready<0)return false;
                if(ready==0)break;
                long until=checked(stamp+duration);
                if(until>start+50)
                {
                    if(stamp+50>=end || !deliver(stamp,until))return false;
                    if(until+50>=end)return true;
                }
                if(draining)break;
                int more=bc_avc_drain(_decoder,0);
                if(more<0)return false;
                if(more==0)break;
                if(abort())return false;
            }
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
