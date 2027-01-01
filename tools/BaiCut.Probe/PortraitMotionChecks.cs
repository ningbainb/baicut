using System.Diagnostics;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Text.Json;
using BaiCut.Core;
using BaiCut.Media.Windows;

namespace BaiCut.Probe;

// Local VideoMatte-style com/pha pairs. Measure the shipped WinML model,
// edge cleanup, premultiplied cutout and defocus. Never emit source images.
internal static class PortraitMotionChecks
{
    internal static int Run(string directory)
    {
        using var model=new PortraitProcessor();
        var files=Directory.GetFiles(Path.Combine(directory,"com"),"*.png").Order().Take(300).ToArray();
        if(files.Length<3)throw new InvalidDataException("Expected a moving subject.");
        using var sample=new Bitmap(files[0]);
        int w=sample.Width,h=sample.Height,n=checked(w*h);
        if(w<16||h<16||n>4096*2160)throw new InvalidDataException("Invalid sequence dimensions.");
        byte[] before=new byte[4*n],reference=new byte[4*n],cut=new byte[4*n],blur=new byte[4*n];
        short[] previous=new short[n];
        void Read(string path,byte[] data)
        {
            using var image=new Bitmap(path);
            if(image.Width!=w||image.Height!=h)throw new InvalidDataException("Sequence changed resolution.");
            var region=image.LockBits(new Rectangle(0,0,w,h),ImageLockMode.ReadOnly,PixelFormat.Format32bppArgb);
            try
            {
                for(int y=0;y<h;y++)Marshal.Copy(region.Scan0+y*region.Stride,data,y*w*4,w*4);
            }
            finally{image.UnlockBits(region);}
        }
        long shared=0,union=0,edge=0,seam=0,temporal=0,fg=0,bg=0,fgBlur=0,bgBlur=0;
        long positive=0,detected=0,thin=0,thinLost=0,soft=0,softError=0;
        var scores=new List<double>();var timings=new List<double>();
        foreach(var path in files)
        {
            Read(path,before);
            Read(Path.Combine(directory,"pha",Path.GetFileName(path)),reference);
            long s=Stopwatch.GetTimestamp();
            model.Process(before,w,h,cut,PortraitBackground.Cutout,55);
            long b=Stopwatch.GetTimestamp();
            model.Process(before,w,h,blur,PortraitBackground.Blur,55);
            if(scores.Count>0)
            {
                timings.Add(Stopwatch.GetElapsedTime(s,b).TotalMilliseconds);
                timings.Add(Stopwatch.GetElapsedTime(b).TotalMilliseconds);
            }
            long hit=0,any=0;
            for(int i=0;i<n;i++)
            {
                int p=i*4,a=cut[p+3],truth=reference[p];
                if(blur[p+3]!=255||cut[p]>a||cut[p+1]>a||cut[p+2]>a)
                    throw new InvalidDataException("Unexpected alpha format.");
                if(a>=128&&truth>=128)hit++;
                if(a>=128||truth>=128)any++;
                if(a>=128)detected++;
                if(truth>=128)positive++;
                int error=a-truth;
                // Reference-only definition. Opposite background samples up
                // to four pixels apart from a foreground point mark a narrow
                // structure. This is not an anatomical finger detector.
                if(truth>=128 && i>=4*w && i<n-4*w && i%w>=4 && i%w<w-4 &&
                    ((reference[p-16]<128&&reference[p+16]<128)||
                     (reference[p-w*16]<128&&reference[p+w*16]<128)))
                {thin++;if(a<128)thinLost++;}
                if(truth is >=16 and <=239){soft++;softError+=Math.Abs(error);}
                if(scores.Count>0)temporal+=Math.Abs(error-previous[i]);
                previous[i]=(short)error;
                if(i<2*w||i>=n-2*w||i%w<2||i%w>=w-2)continue;
                int l=reference[p-8],r=reference[p+8],t=reference[p-w*8],d=reference[p+w*8];
                int lo=Math.Min(truth,Math.Min(Math.Min(l,r),Math.Min(t,d)));
                int hi=Math.Max(truth,Math.Max(Math.Max(l,r),Math.Max(t,d)));
                if(lo<128&&hi>=128){edge++;seam+=Math.Abs(error);}
                if(lo<250&&hi>5)continue;
                // Horizontal gradient of red/green/blue, both endpoints on
                // the same side of the true boundary. Decouple global colour.
                if(Math.Abs(reference[p-4]-truth)>5)continue;
                for(int k=p;k<p+3;k++)
                {
                    int original=Math.Abs(before[k]-before[k-4]),after=Math.Abs(blur[k]-blur[k-4]);
                    if(lo>=250){fg+=original;fgBlur+=after;}
                    if(hi<=5){bg+=original;bgBlur+=after;}
                }
            }
            shared+=hit;union+=any;
            scores.Add(any==0?1:(double)hit/any);
        }
        if(edge==0||fg==0||bg==0||union==0)throw new InvalidDataException("No evaluable boundary.");
        double P(double x)=>Math.Round(x*100,2);
        var result=new{frames=files.Length,iou=P((double)shared/union),worst=P(scores.Min()),
            recall=P((double)shared/Math.Max(1,positive)),precision=P((double)shared/Math.Max(1,detected)),
            thinPixels=thin,thinMiss=thin==0?(double?)null:P((double)thinLost/thin),
            softPixels=soft,softMae=soft==0?(double?)null:P(softError/(255d*soft)),
            edgeError=P(seam/(255d*edge)),temporalError=P(temporal/(255d*n*(files.Length-1))),
            foregroundDetail=P((double)fgBlur/fg),backgroundDetail=P((double)bgBlur/bg),
            p95Ms=Math.Round(timings.Order().ElementAt((int)(timings.Count*.95)),2)};
        Console.WriteLine(JsonSerializer.Serialize(result));
        return result.iou<60||result.backgroundDetail>=result.foregroundDetail?1:0;
    }
}
