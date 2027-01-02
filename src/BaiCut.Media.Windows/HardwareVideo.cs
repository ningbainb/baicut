using BaiCut.Core;
using Vortice.Direct3D11;
using Vortice.MediaFoundation;
using static Vortice.MediaFoundation.MediaFactory;
using Keys = Vortice.MediaFoundation.MediaTypeAttributeKeys;
using SinkKeys = Vortice.MediaFoundation.SinkWriterAttributeKeys;

namespace BaiCut.Media.Windows;

/// <summary>Own the Media Foundation session. The benchmark explicitly requires device-matched hardware.</summary>
internal static class HardwareVideo
{
    // MF_READWRITE_USE_ONLY_HARDWARE_TRANSFORMS, mfreadwrite.h (not projected by Vortice 3.9).
    private static readonly Guid HardwareOnly = new("f9074427-bf8b-4f69-bbaf-524969056fb6");

    internal static CaptureReport Record(ID3D11Device device, uint width, uint height, uint fps, string destination,
        CaptureEncoding encoding, Func<IMFVideoSampleAllocatorEx, Action<IMFSample>, CaptureReport> pump)
    {
        if (!OperatingSystem.IsWindowsVersionAtLeast(10, 0, 26200))
            throw new PlatformNotSupportedException("The hardware-only probe requires Windows 11 25H2 or later.");
        return Write(device, width, height, fps, destination, false, true, encoding, (pool, video, _) => pump(pool, video));
    }

    internal static T Write<T>(ID3D11Device device, uint width, uint height, uint fps, string destination,
        bool audio, bool strict, CaptureEncoding encoding, Func<IMFVideoSampleAllocatorEx, Action<IMFSample>, Action<IMFSample>?, T> pump, bool export = false, Action<string>? describeEncoder = null)
    {
        MFStartup().CheckError();
        try
        {
            if(encoding.Codec==CaptureCodec.ProRes422)
                return ProductionCapture.Write(device,width,height,fps,destination,audio,pump);
            return RecordCore(device,width,height,fps,destination,audio,strict,encoding,pump,export,describeEncoder);
        }
        finally { MFShutdown().CheckError(); }
    }

    private static T RecordCore<T>(ID3D11Device device, uint width, uint height, uint fps, string destination,
        bool audio, bool strict, CaptureEncoding encoding, Func<IMFVideoSampleAllocatorEx, Action<IMFSample>, Action<IMFSample>?, T> pump, bool export, Action<string>? describeEncoder)
    {
        using var manager = MFCreateDXGIDeviceManager();
        manager.ResetDevice(device).CheckError();
        using var settings = MFCreateAttributes(4);
        settings.Set(SinkKeys.D3DManager, manager).CheckError();
        settings.Set(SinkKeys.ReadwriteEnableHardwareTransforms, true).CheckError();
        if (strict) settings.Set(HardwareOnly, true).CheckError();
        if (!export) settings.Set(SinkKeys.LowLatency, true).CheckError();

        using var output = MFCreateMediaType();
        bool hevc=encoding.Codec==CaptureCodec.Hevc;
        SetVideoType(output,hevc?VideoFormatGuids.Hevc:VideoFormatGuids.H264,width,height,fps);
        // eAVEncH265VProfile_Main_420_8 / eAVEncH264VProfile_High
        output.Set(Keys.Mpeg2Profile,hevc?1u:100u).CheckError();
        uint bitrate = export ? RenderSlice.Bitrate(width,height,fps)
            : encoding.Bitrate(width,height,fps);
        output.Set(Keys.AvgBitrate,bitrate).CheckError();
        using var input = MFCreateMediaType();
        SetVideoType(input, VideoFormatGuids.NV12, width, height, fps);
        input.Set(Keys.AllSamplesIndependent, true).CheckError();

        using var memory = MFCreateAttributes(1);
        memory.Set(TransformAttributeKeys.D3D11Bindflags, (uint)BindFlags.RenderTarget).CheckError();
        using var allocator = new IMFVideoSampleAllocatorEx(
            MFCreateVideoSampleAllocatorEx(typeof(IMFVideoSampleAllocatorEx).GUID));
        allocator.SetDirectXManager(manager);
        var budget=RecordingBudget.For((int)width,(int)height);
        allocator.InitializeSampleAllocatorEx(export ? 2 : budget.Initial,export ? budget.ExportMaximum : budget.Maximum,memory,input);

        using var file = MFCreateFile(FileAccessMode.MfAccessModeReadwrite, FileOpenMode.MfOpenModeFailIfExist,
            FileFlags.None, destination);
        using var writer = MFCreateSinkWriterFromURL(destination, file, settings);
        int stream;
        try
        {
            stream = writer.AddStream(output);
            if (!export && (long)width*height>2560*1440)
            {
                // CODECAPI_AVEncMPVGOPSize. Bound the dependency chain for new UHD
                // recordings on encoders that accept the hint. Never require it.
                using var codec=MFCreateAttributes(1);
                codec.Set(new Guid("95f31b26-95a4-41aa-9303-246a7fc6eef1"),8u).CheckError();
                try {writer.SetInputMediaType(stream,input,codec);}
                catch(SharpGen.Runtime.SharpGenException){writer.SetInputMediaType(stream,input,null);}
            }
            else writer.SetInputMediaType(stream, input, null);
        }
        catch(SharpGen.Runtime.SharpGenException error) when(hevc)
        {
            throw new NotSupportedException("无法为当前画面创建 HEVC 编码器。请在「文件与画质」改用 H.264，或降低分辨率。",error);
        }
        int audioStream = audio ? SessionAudio.AddStream(writer,export) : -1;
        writer.BeginWriting();
        if (describeEncoder != null) describeEncoder(EncoderName(writer, stream));
        bool accepted=false;
        T report;
        try
        {
            report=pump(allocator,sample=>{writer.WriteSample(stream,sample);accepted=true;},
                audio?sample=>writer.WriteSample(audioStream,sample):null);
        }
        catch
        {
            // Try to write the MP4 sample tables after a source, disk or GPU failure.
            // Keep the original error and the partial file for explicit recovery.
            if(accepted)try {writer.Finalize();} catch(Exception) { }
            throw;
        }
        writer.Finalize();
        return report;
    }

    private static string EncoderName(IMFSinkWriter writer, int stream)
    {
        // Query the actual transform chosen by the sink. A fast DXGI device by
        // itself only proves where we rendered the canvas, not where we encoded.
        try
        {
            using var chain = writer.QueryInterface<IMFSinkWriterEx>();
            for (int i=0; i<8; i++)
            {
                chain.GetTransformForStream(stream,i,out var category,out var transform);
                using (transform)
                {
                    if (category!=TransformCategoryGuids.VideoEncoder) continue;
                    using var attributes=transform.Attributes;
                    if (attributes==null) break;
                    string Read(Guid key)
                    {
                        try { return attributes.GetString(key)?.Trim()??""; }
                        catch (Exception) { return ""; }
                    }
                    string name=Read(TransformAttributeKeys.MftFriendlyNameAttribute);
                    bool hardware=Read(TransformAttributeKeys.MftEnumHardwareUrlAttribute).Length!=0;
                    if (name.Length is >0 and <=96 && !name.Any(char.IsControl) && name.IndexOfAny(['\\','/'])<0)
                        return name;
                    if (hardware) return "硬件编码";
                }
            }
        }
        catch (Exception) { /* Some drivers do not expose transform metadata. */ }
        return "Windows 编码";
    }

    internal static void SetVideoType(IMFMediaType type, Guid subtype, uint width, uint height, uint fps)
    {
        type.Set(Keys.MajorType, MediaTypeGuids.Video).CheckError();
        type.Set(Keys.Subtype, subtype).CheckError();
        type.Set(Keys.InterlaceMode, (uint)VideoInterlaceMode.Progressive).CheckError();
        type.Set(Keys.VideoPrimaries, (uint)VideoPrimaries.Bt709).CheckError();
        type.Set(Keys.TransferFunction, (uint)VideoTransferFunction.Func709).CheckError();
        type.Set(Keys.YuvMatrix, (uint)VideoTransferMatrix.Bt709).CheckError();
        MFSetAttributeSize(type, Keys.FrameSize, width, height).CheckError();
        MFSetAttributeRatio(type, Keys.FrameRate, fps, 1).CheckError();
        MFSetAttributeRatio(type, Keys.PixelAspectRatio, 1, 1).CheckError();
    }
}
