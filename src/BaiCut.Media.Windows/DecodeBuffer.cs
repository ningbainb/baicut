using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace BaiCut.Media.Windows;

// A 4K NV12 picture is ~12 MiB. MP4 tables can also need large scratch
// buffers. Give each one a single owner and release when idle. Never
// lend the pointer to a consumer beyond the synchronous read or copy.
internal sealed class DecodeBuffer : SafeHandleZeroOrMinusOneIsInvalid
{
    public int Length { get; }
    public nint Address=>IsClosed?throw new ObjectDisposedException(nameof(DecodeBuffer)):handle;
    public unsafe Span<byte> Bytes=>new((void*)Address,Length);

    internal DecodeBuffer(int bytes):base(true)
    {
        if(bytes is <=0 or > 128*1024*1024)throw new InvalidDataException("无效的解码缓冲区长度。");
        SetHandle(Marshal.AllocHGlobal(bytes));
        Length=bytes;
    }

    public static DecodeBuffer Require(ref DecodeBuffer? buffer,int size)
    {
        if(buffer is {IsClosed:false} && buffer.Length>=size)return buffer;
        var replacement=new DecodeBuffer(size);
        buffer?.Dispose();
        return buffer=replacement;
    }

    public unsafe void CopyFrom(nint address,int bytes)
    {
        if(address==0||bytes<=0||bytes>Length)throw new InvalidDataException("无效的解码画面。");
        new ReadOnlySpan<byte>((void*)address,bytes).CopyTo(Bytes);
        GC.KeepAlive(this);
    }

    protected override bool ReleaseHandle()
    {
        Marshal.FreeHGlobal(handle);
        return true;
    }
}
