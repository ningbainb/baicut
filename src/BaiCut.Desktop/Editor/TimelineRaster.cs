using System.Runtime.InteropServices;
using System.Runtime.InteropServices.WindowsRuntime;
using Microsoft.UI.Xaml.Media.Imaging;

namespace BaiCut.Desktop;

// A single viewport-sized BGRA surface. No allocation proportional to project
// duration or zoom. WinRT normally exposes a seekable native pixel stream.
internal sealed class TimelineRaster : IDisposable
{
    private Stream? _stream;
    private uint[]? _fallback;
    internal WriteableBitmap Bitmap { get; private set; }=null!;
    internal int Width { get; private set; }
    internal int Height { get; private set; }

    internal void Begin(int width,int height)
    {
        if(width<1 || height<1 || (long)width*height>16_777_216)throw new ArgumentOutOfRangeException(nameof(width));
        if(Width!=width || Height!=height)
        {
            Dispose();
            Width=width;Height=height;
            Bitmap=new WriteableBitmap(width,height);
            _stream=Bitmap.PixelBuffer.AsStream();
            if(_stream is not UnmanagedMemoryStream)_fallback=new uint[checked(width*height)];
        }
        Pixels.Clear();
    }

    private unsafe Span<uint> Pixels
    {
        get
        {
            if(_fallback!=null)return _fallback;
            // The owner retains both the bitmap and the stream for the entire
            // draw. The span is synchronous and never retained across frames.
            int count=checked(Width*Height);
            var stream=(UnmanagedMemoryStream)_stream!;
            if(!stream.CanWrite || stream.Length<4L*count)throw new InvalidDataException("Short timeline surface");
            stream.Position=0;
            return new Span<uint>(stream.PositionPointer,count);
        }
    }

    internal void Fill(int x,int stop,int y,int rows,uint color)
    {
        x=Math.Max(0,x);stop=Math.Min(Width,stop);
        int last=Math.Min(y+rows,Height);
        if(stop<=x || last<=0 || y>=last)return;
        var pixels=Pixels;
        int length=stop-x;
        for(int row=Math.Max(0,y);row<last;row++)
            pixels.Slice(row*Width+x,length).Fill(color);
    }

    internal void Commit()
    {
        if(_fallback!=null)
        {
            _stream!.Position=0;
            _stream.Write(MemoryMarshal.AsBytes(_fallback.AsSpan()));
        }
        Bitmap.Invalidate();
    }

    public void Dispose()
    {
        _stream?.Dispose();
        _stream=null;
        _fallback=null;
        Bitmap=null!;
        Width=Height=0;
    }
}
