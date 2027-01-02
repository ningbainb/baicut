using BaiCut.Core;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Vortice.MediaFoundation;
using Vortice.Direct3D11;
using static Vortice.MediaFoundation.MediaFactory;
using Keys = Vortice.MediaFoundation.MediaTypeAttributeKeys;

namespace BaiCut.Media.Windows;

// Optional fast path for exact seeks into long GOP AVC and HEVC. Simple local MP4s use
// validated sample tables. MF handles other layouts and ranges. The separate MOV
// writer only opens local capture outputs. No network or device protocols.
internal sealed class VideoSeekReader : IOriginalRangeReader
{
    private const string Library="BaiCut.Avc.dll";
    private const SourceReaderIndex Video=SourceReaderIndex.FirstVideoStream;
    private const DllImportSearchPath Search=DllImportSearchPath.AssemblyDirectory|DllImportSearchPath.System32;
    [DllImport(Library,ExactSpelling=true),DefaultDllImportSearchPaths(Search)]
    private static extern int bc_avc_abi();
    [DllImport(Library,ExactSpelling=true),DefaultDllImportSearchPaths(Search)]
    private static extern nint bc_gpu_open(nint device,int width,int height,int hevc);
    [DllImport(Library,ExactSpelling=true),DefaultDllImportSearchPaths(Search)]
    private static extern nint bc_gpu_surface(nint handle,long pts,out uint slice);
    [DllImport(Library,ExactSpelling=true),DefaultDllImportSearchPaths(Search)]
    private static extern nint bc_avc_open_codec(int width,int height,int threads,int hevc);
    [DllImport(Library,ExactSpelling=true),DefaultDllImportSearchPaths(Search)]
    private static extern int bc_avc_begin(nint handle);
    [DllImport(Library,ExactSpelling=true),DefaultDllImportSearchPaths(Search)]
    private static extern int bc_avc_prefix(nint handle,int frames);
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

    private sealed record Descriptor(long Bytes,long Modified,bool Hevc,bool Hd,bool FullRange,bool Exportable);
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
        bool exportable=(!native.GetUInt32(Keys.TransferFunction,out var transfer).Success || transfer<15) &&
            (!native.GetUInt64(Keys.PixelAspectRatio,out var aspect).Success || (uint)aspect==(uint)(aspect>>32));
        return new(file.Length,file.LastWriteTimeUtc.Ticks,hevc,hd,full,exportable);
    }
    private readonly int _width,_height;
    private readonly long _period;
    private readonly bool _plane, _exportable;
    private int _nextExport=-1;
    internal int Preroll {get;private set;}
    internal bool Hevc {get;}
    private nint _decoder;
    private bool _disposed,_checkedTable;
    private Mp4PacketSource? _packets;
    public bool DirectPackets {get;private set;}
    private long _progress;
    internal bool Advancing=>Environment.TickCount64-Interlocked.Read(ref _progress)<140;
    internal int ReferenceDepth {get;private set;}=-1;
    internal int PacketDepth {get;private set;}=-1;
    internal int RefreshDepth {get;private set;}=-1;
    private int _failedCandidate=-1,_unsuitable;
    private bool _prefixSupported;
    private byte[]? _restoreBuffer;
    public VideoAsset Source {get;}
    public bool Hd {get;}
    private DecodeBuffer? _pageBuffer;
    public bool FullRange {get;}
    public long Stamp {get;private set;}
    public long End {get;private set;}

    public static bool Available=>Environment.ProcessorCount>=8 &&
        File.Exists(Path.Combine(AppContext.BaseDirectory,Library));

    public VideoSeekReader(VideoAsset source,bool background=false,bool plane=false,bool compact=false,ID3D11Device? playback=null)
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
            _exportable=description.Exportable;
            // Each background 4K frame thread retains its own decoding
            // workspace. Reserve the wider worker pool for user seeks.
            int threads=plane||(background&&compact&&!Hevc)?1:compact?2:background?(Hevc && Environment.ProcessorCount>=12?4:3):
                Math.Clamp(Environment.ProcessorCount/2,4,6);
            if(playback!=null)
            {
                PrepareTable();
                if(!plane||!_exportable||_packets==null||!Hd||FullRange)throw new NotSupportedException("Use system colour management.");
                var table=_packets.Table;
                for(int start=0;start<table.SampleCount;)
                {
                    int end=table.GroupEnd(start);
                    if(end-start>Mp4SampleTable.MaxChain)throw new NotSupportedException("Unbounded preroll.");
                    start=end;
                }
                _decoder=bc_gpu_open(playback.NativePointer,_width,_height,Hevc?1:0);
            }
            else _decoder=bc_avc_open_codec(_width,_height,threads,Hevc?1:0);
            if(_decoder==0)throw new NotSupportedException("No native video decoder");
        }
        catch{Dispose();throw;}
    }

    internal bool Park()
    {
        Stamp=End=-1;
        _pageBuffer?.Dispose();_pageBuffer=null;_restoreBuffer=null;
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

    private bool Copy(long stamp,long end,Func<bool> cancelled,ref DecodeBuffer? unpacked,
        Action<nint,int,int,bool,bool> emit,long? decoderStamp=null)
    {
        int size=checked(_width*_height*3/2);
        nint pixels=DecodeBuffer.Require(ref unpacked,size).Address;
        if(bc_avc_copy(_decoder,pixels,size,decoderStamp??stamp)!=1 || cancelled())return false;
        Stamp=stamp;End=end;
        emit(pixels,_width,_height,Hd,FullRange);
        GC.KeepAlive(unpacked);
        return true;
    }

    // The native reference API uses the frame number relative to this IDR.
    // Translate back to the original sample's PTS before publishing a frame.
    private bool RestoreAndDecode(Mp4PacketSource source,int first,int reference,int last,
        Func<bool> cancelled,ref DecodeBuffer? unpacked,Action<nint,int,int,bool,bool> emit)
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
            if(abort())return false;
            int layout=table.PacketLayout(first);
            if(store.Finished(Source.Id,first) || store.ShareGroup(Source.Id,first,layout,input,abort))
            {
                // A missing filmstrip tile used to force a second complete
                // index of an otherwise byte-identical group. Decode only
                // the requested original sample using the verified entries.
                if(thumbnail!=null && wantsThumbnail!=null &&
                    wantsThumbnail(table.Frame(first).Stamp,table.Frame(until-1).End))
                {
                    for(int sample=first;sample<until;sample++)
                    {
                        var frame=table.Frame(sample);
                        if(!wantsThumbnail(frame.Stamp,frame.End))continue;
                        // At most five strip tiles. Do not retain a separate
                        // full-resolution NV12 frame for the rest of the scan.
                        DecodeBuffer? tile=null;
                        try
                        {
                            if(!FromTable(input,store,frame.Stamp,abort,ref tile,
                                (ptr,pitch,rows,_,_)=>thumbnail(new MappedSubresource(ptr,(uint)pitch,
                                    checked((uint)(pitch*rows*3/2))),frame.Stamp,frame.End)))
                                return abort()?false:null;
                        }
                        finally{tile?.Dispose();}
                    }
                }
                first=until;
                continue;
            }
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
                            using var page=new DecodeBuffer(size);
                            var data=page.Address;
                            if(bc_avc_copy(_decoder,data,size,n)!=1)return null;
                            thumbnail(new MappedSubresource(data,(uint)_width,(uint)size),at.Stamp,at.End);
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
        ref DecodeBuffer? unpacked,Action<nint,int,int,bool,bool> emit)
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
        if(!_plane && _unsuitable<2 && !cancelled())
        {
            int position=source.Table.PrefixCandidate(first,last);
            if(position>0 && first+position!=_failedCandidate && BeginPrefix(PacketDepth+1))
            {
                if(DecodePackets(source,first,last,true,cancelled,ref unpacked,emit))
                {
                    RefreshDepth=bc_avc_prefix(_decoder,0);
                    _prefixSupported=true;
                    _unsuitable=0;
                    return true;
                }
                if(cancelled())return false;
                // A different GOP may refresh later. A failed attempt
                // cannot turn off support already demonstrated by this file.
                _failedCandidate=first+position;
                if(!_prefixSupported)_unsuitable++;
                if(bc_avc_begin(_decoder)!=1)return false;
            }
        }
        return DecodePackets(source,first,last,false,cancelled,ref unpacked,emit);
    }

    private bool BeginPrefix(int frames)
    {
        // Older replaceable ABI 5 builds only support regular decoding.
        try { if(bc_avc_prefix(_decoder,frames)==1)return true; }
        catch(EntryPointNotFoundException) { }
        _unsuitable=2;
        return false;
    }

    private bool DecodePackets(Mp4PacketSource source,int first,int last,bool prefix,Func<bool> cancelled,
        ref DecodeBuffer? unpacked,Action<nint,int,int,bool,bool> emit)
    {
        for(int i=first;i<=last;i++)
        {
            Interlocked.Exchange(ref _progress,Environment.TickCount64);
            if(cancelled() || !source.Read(i,i==first,out var ptr,out int size,out long stamp,out long end))return false;
            long label=prefix?i-first:stamp;
            if(bc_avc_push(_decoder,ptr,size,label,(i==first?1:0)|(i==last?0:2),prefix?1:end-stamp)!=1)return false;
            if(i==last)return Copy(stamp,end,cancelled,ref unpacked,emit,label);
        }
        return false;
    }

    internal bool Read(long target,Func<bool> cancelled,ref DecodeBuffer? unpacked,
        Action<nint,int,int,bool,bool> emit,SeekReferences? store=null)
    {
        Interlocked.Exchange(ref _progress,Environment.TickCount64);
        DirectPackets=false;
        ReferenceDepth=PacketDepth=RefreshDepth=-1;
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
        long lead=Source.VideoLead;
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
            if(first&&stamp==0)lead=0;
            if(stamp<lead-2)return false;
            stamp=Math.Max(0,stamp-lead);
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

    internal long MovieEnd=>_packets?.Table.DurationTicks??0;

    // Only the immutable MP4 sample table is consulted here. No demux or
    // decoder call on the UI thread.
    internal bool NearKeyframe(long target)=>_packets is {} packets&&
        packets.Table.Locate(target,out int key,out int end)&&end-key<=8;

    internal long Align(long target)
    {
        if(_packets==null || !_packets.Table.Locate(target,out _,out int frame))
            throw new InvalidDataException("No matching movie sample.");
        return _packets.Table.Frame(frame).Stamp;
    }

    internal ID3D11Texture2D? ReadTexture(long tick,CancellationToken token,out uint slice,Func<bool>? stale)
    {
        slice=0;
        if(!ReadPacket(tick,token,stale) || Stamp!=tick)
        {
            if(stale?.Invoke()==true)return null;
            throw new InvalidDataException("GPU decoder did not return the requested PTS.");
        }
        nint ptr=bc_gpu_surface(_decoder,Stamp,out slice);
        if(ptr==0)throw new InvalidDataException("Invalid hardware surface.");
        return new ID3D11Texture2D(ptr);
    }

    internal bool ReadExport(long tick,CancellationToken token,LocalFrames.Receive upload)
    {
        if(!ReadPacket(tick,token))return false;
        int size=checked(_width*_height*3/2);
        var pixels=DecodeBuffer.Require(ref _pageBuffer,size);
        if(!CopyReady(pixels,Stamp)){_nextExport=-1;return false;}
        token.ThrowIfCancellationRequested();
        upload(pixels.Address,_width,_height);
        GC.KeepAlive(pixels);
        return true;
    }

    // Direct GPU preview and single-threaded export consume the same
    // validated, non-reordered MP4 access units. Discard preroll in place.
    private bool ReadPacket(long tick,CancellationToken token,Func<bool>? stale=null)
    {
        if(!_plane || !_exportable)return false;
        PrepareTable();
        if(_packets is not {} source || !source.Table.Locate(tick+50,out int key,out int last))return false;
        bool restart=_nextExport<=key || _nextExport>last;
        if(restart && bc_avc_begin(_decoder)!=1)return false;
        int first=restart?key:_nextExport;
        Preroll=last-first;
        _nextExport=-1;
        for(int i=first;i<=last;i++)
        {
            token.ThrowIfCancellationRequested();
            if(stale?.Invoke()==true)return false;
            if(!source.Read(i,i==key,out var p,out int count,out long at,out long end) ||
                bc_avc_push(_decoder,p,count,at,i==key?1:0,end-at)!=1 ||
                bc_avc_ready(_decoder,out long stamp,out _)!=1 || stamp!=at)return false;
            if(i!=last)continue;
            if(at>tick+50 || end<=tick+50)return false;
            Stamp=at;End=end;
            _nextExport=i+1;
            return true;
        }
        return false;
    }

    // Index in presentation order with the same decoder and bounded pool.
    // No second D3D device, GPU readback ring or full-size hardware pool.
    public bool Range(long start,long end,Action<MappedSubresource,int,long,long> save,Func<bool> abort)
    {
        int size=checked(_width*_height*3/2);
        var page=DecodeBuffer.Require(ref _pageBuffer,size);
        return PlayForward(start,end,(stamp,until)=>
        {
            if(!CopyReady(page,stamp))return false;
            save(new MappedSubresource(page.Address,(uint)_width,(uint)size),
                _height,stamp,until);
            GC.KeepAlive(page);
            return true;
        },abort);
    }

    // A producer hands us an exclusively owned slot. Writing NV12
    // into that slot avoids retaining and copying another full image per feed.
    internal bool CopyReady(DecodeBuffer slot,long stamp)
    {
        int result=bc_avc_copy(_decoder,slot.Address,slot.Length,stamp);
        GC.KeepAlive(slot);
        return result==1;
    }

    internal bool PlayForward(long start,long end,Func<long,long,bool> deliver,Func<bool> abort)
    {
        // Zero-reorder MP4s can feed the same frame ring directly from a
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
        long lead=Source.VideoLead;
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
                    if(first&&time==0)lead=0;
                    if(time<lead-2||!Push(sample,Math.Max(0,time-lead),length>0?length:_period,first,start))return false;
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
        _pageBuffer?.Dispose();
        if(_decoder!=0){bc_avc_close(_decoder);_decoder=0;}
        _packets?.Dispose();
        _demux?.Dispose();
        MFShutdown();
    }
}
