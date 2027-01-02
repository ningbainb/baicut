using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using BaiCut.Core;

namespace BaiCut.Media.Windows;

// Draw each untransformed vector tile only when the design changes. GDI+ is a
// Windows component. It writes directly to a pinned, premultiplied BGRA buffer.
public static partial class TitlePixels
{
    private const string Dll="gdiplus.dll";
    private const int Parbg=0x000E200B;
    [StructLayout(LayoutKind.Sequential)]private struct StartOptions{public uint Version;public nint Callback;public int Quiet,External;}
    [StructLayout(LayoutKind.Sequential)]private readonly record struct Pt(float X,float Y);
    [StructLayout(LayoutKind.Sequential)]private readonly record struct Area(float X,float Y,float W,float H);
    [DllImport(Dll)]private static extern int GdiplusStartup(out nuint token,ref StartOptions input,nint output);
    [DllImport(Dll)]private static extern int GdipCreateBitmapFromScan0(int w,int h,int stride,int format,nint ptr,out nint bit);
    [DllImport(Dll)]private static extern int GdipGetImageGraphicsContext(nint image,out nint ctx);
    [DllImport(Dll)]private static extern int GdipSetSmoothingMode(nint ctx,int mode);
    [DllImport(Dll)]private static extern int GdipSetInterpolationMode(nint ctx,int mode);
    [DllImport(Dll)]private static extern int GdipSetTextRenderingHint(nint ctx,int mode);
    [DllImport(Dll)]private static extern int GdipCreateSolidFill(uint color,out nint brush);
    [DllImport(Dll)]private static extern int GdipFillEllipse(nint ctx,nint brush,float x,float y,float w,float h);
    [DllImport(Dll)]private static extern int GdipFillPolygon(nint ctx,nint brush,Pt[] points,int count,int mode);
    [DllImport(Dll)]private static extern int GdipDrawEllipse(nint ctx,nint pen,float x,float y,float w,float h);
    [DllImport(Dll)]private static extern int GdipDrawLines(nint ctx,nint pen,Pt[] points,int count);
    [DllImport(Dll)]private static extern int GdipCreatePen1(uint color,float width,int unit,out nint pen);
    [DllImport(Dll)]private static extern int GdipSetPenLineCap197819(nint pen,int start,int end,int dashCap);
    [DllImport(Dll)]private static extern int GdipSetPenLineJoin(nint pen,int join);
    [DllImport(Dll)]private static extern int GdipSetPenDashStyle(nint pen,int dash);
    [DllImport(Dll)]private static extern int GdipDeletePen(nint pen);
    [DllImport(Dll)]private static extern int GdipDeleteBrush(nint brush);
    [DllImport(Dll)]private static extern int GdipDeleteGraphics(nint ctx);
    [DllImport(Dll)]private static extern int GdipDisposeImage(nint image);
    [DllImport(Dll,CharSet=CharSet.Unicode,ExactSpelling=true)]private static extern int GdipCreateFontFamilyFromName(string name,nint collection,out nint family);
    [DllImport(Dll)]private static extern int GdipGetGenericFontFamilySansSerif(out nint family);
    [DllImport(Dll)]private static extern int GdipCreateFont(nint family,float em,int style,int unit,out nint font);
    [DllImport(Dll)]private static extern int GdipCreateStringFormat(int flags,int language,out nint format);
    [DllImport(Dll)]private static extern int GdipSetStringFormatAlign(nint format,int alignment);
    [DllImport(Dll)]private static extern int GdipSetStringFormatLineAlign(nint format,int alignment);
    [DllImport(Dll,CharSet=CharSet.Unicode,ExactSpelling=true)]private static extern int GdipDrawString(nint ctx,string s,int length,nint font,in Area rect,nint format,nint brush);
    [DllImport(Dll,CharSet=CharSet.Unicode,ExactSpelling=true)]private static extern int GdipMeasureString(nint ctx,string s,int length,nint font,in Area rect,nint format,out Area bounds,out int fitted,out int lines);
    [DllImport(Dll)]private static extern int GdipDeleteStringFormat(nint format);
    [DllImport(Dll)]private static extern int GdipDeleteFont(nint font);
    [DllImport(Dll)]private static extern int GdipDeleteFontFamily(nint family);
    [DllImport("shlwapi.dll",ExactSpelling=true)]private static extern nint SHCreateMemStream(byte[] buffer,uint size);
    [DllImport(Dll)]private static extern int GdipCreateBitmapFromStream(nint stream,out nint bmp);
    [DllImport(Dll)]private static extern int GdipDrawImageRectI(nint ctx,nint image,int x,int y,int w,int h);

    private static readonly Lazy<nuint> Runtime=new(()=>
    {
        var o=new StartOptions{Version=1,External=1};Check(GdiplusStartup(out var token,ref o,0));return token;
    });
    private static void Check(int status){if(status!=0)throw new InvalidDataException($"绘制标题图层失败 ({status})。");}

    public static CaptureSize TileSize(TitleNode node,int width,int height)
    {
        if(node.Kind==TitleShape.Box&&node.Radius==0)return new(2,2);
        double w=node.Width*width,h=node.Height*height;
        var scale=Math.Min(2,Math.Min(2560/Math.Max(1,w),Math.Min(1440/Math.Max(1,h),
            Math.Sqrt(1152000/Math.Max(1,w*h)))));
        if(scale>1)scale=Math.Clamp(520/Math.Max(w,h),1,Math.Min(scale,2));
        return new(Math.Max(4,(int)Math.Round(w*scale/2)*2),Math.Max(4,(int)Math.Round(h*scale/2)*2));
    }

    public static unsafe CaptionFrame Render(TitleNode node,int width,int height)
    {
        node.Validate();
        var size=TileSize(node,width,height);
        int w=size.Width,h=size.Height;
        byte[] pixels=new byte[checked(w*h*4)];
        if(node.Kind==TitleShape.Box&&node.Radius==0)
        {
            MemoryMarshal.Cast<byte,uint>(pixels.AsSpan()).Fill(node.Color|0xff000000);
            return new(new(0,0,w,h),pixels);
        }
        _=Runtime.Value;
        fixed(byte* ptr=pixels)
        {
            Check(GdipCreateBitmapFromScan0(w,h,w*4,Parbg,(nint)ptr,out var bmp));
            nint g=0;
            try
            {
                Check(GdipGetImageGraphicsContext(bmp,out g));
                GdipSetSmoothingMode(g,4);GdipSetTextRenderingHint(g,4);GdipSetInterpolationMode(g,7);
                new Painter(g,w,h,node).Draw();
            }
            finally{if(g!=0)GdipDeleteGraphics(g);GdipDisposeImage(bmp);}
        }
        if(node.Pen!=InkStyle.Minimal)FinishPen(pixels,w,h,node.Pen);
        return new(new(0,0,w,h),pixels);
    }

    private static void FinishPen(byte[] pixels,int w,int h,InkStyle look)
    {
        // A single, deterministic relief/grain pass at tile creation time.
        int reach=Math.Max(1,Math.Min(w,h)/65);
        uint seed=31551;
        for(int y=0;y<h;y++)for(int x=0;x<w;x++)
        {
            int i=(y*w+x)*4,a=pixels[i+3];if(a==0)continue;
            if(look==InkStyle.Sketch)
            {
                seed=unchecked(seed*1664525+1013904223);
                double f=(seed>>24)<18?.44:.89+.11*(seed&255)/255;
                for(int c=0;c<=3;c++)pixels[i+c]=(byte)(pixels[i+c]*f);
                continue;
            }
            int top=y>=reach?pixels[i-w*4*reach+3]:0,bottom=y<h-reach?pixels[i+w*4*reach+3]:0;
            double light=(bottom-top)/460d+.24*Math.Pow(1-y/(double)h,3)-.13*y/h;
            for(int c=0;c<3;c++)
            {
                int b=pixels[i+c];
                pixels[i+c]=(byte)Math.Clamp((int)Math.Round(b+light*(light>0?a-b:b)),0,a);
            }
        }
    }

    private sealed partial class Painter(nint g,int w,int h,TitleNode node)
    {
        private float Min=>Math.Min(w,h);
        private uint Ink=>node.Color;
        private Pt At(double x,double y)=>new((float)(x*w),(float)(y*h));

        private void Picture()
        {
            var data=Convert.FromBase64String(node.Png!);
            nint stream=SHCreateMemStream(data,(uint)data.Length);
            if(stream==0)throw new InvalidDataException("无法读取模板图片。");
            try
            {
                Check(GdipCreateBitmapFromStream(stream,out var bmp));
                try
                {
                    int sw=System.Buffers.Binary.BinaryPrimitives.ReadInt32BigEndian(data.AsSpan(16));
                    int sh=System.Buffers.Binary.BinaryPrimitives.ReadInt32BigEndian(data.AsSpan(20));
                    double scale=Math.Min((double)w/sw,(double)h/sh);
                    int tw=Math.Max(1,(int)Math.Round(scale*sw)),th=Math.Max(1,(int)Math.Round(scale*sh));
                    Check(GdipDrawImageRectI(g,bmp,(w-tw)/2,(h-th)/2,tw,th));
                }
                finally{GdipDisposeImage(bmp);}
            }
            finally{Marshal.Release(stream);}
        }

        private void Words(string words,uint color,string? name=null,double fraction=1)
        {
            if(string.IsNullOrWhiteSpace(words))return;
            if(GdipCreateFontFamilyFromName(name??node.Font,0,out var family)!=0)
                Check(GdipGetGenericFontFamilySansSerif(out family));
            nint brush=0,font=0,format=0;
            try
            {
                Check(GdipCreateSolidFill(color|0xff000000,out brush));
                Check(GdipCreateStringFormat(0x1000|0x4000,0,out format));
                GdipSetStringFormatAlign(format,1);GdipSetStringFormatLineAlign(format,1);
                var full=new Area(0,0,w,h);var any=new Area(0,0,32767,32767);
                float size=(float)(h*fraction);
                for(int pass=0;pass<2;pass++)
                {
                    if(GdipCreateFont(family,Math.Max(1,size),node.Weight>=600?1:0,2,out font)!=0)
                        Check(GdipCreateFont(family,Math.Max(1,size),0,2,out font));
                    if(pass==1)break;
                    Check(GdipMeasureString(g,words,words.Length,font,in any,format,out var box,out _,out _));
                    double ratio=Math.Min(w*fraction/Math.Max(1,box.W),h*fraction/Math.Max(1,box.H));
                    if(ratio>=.996)break;
                    size*=(float)(ratio*.985);GdipDeleteFont(font);font=0;
                }
                Check(GdipDrawString(g,words,words.Length,font,in full,format,brush));
            }
            finally
            {
                if(font!=0)GdipDeleteFont(font);
                if(format!=0)GdipDeleteStringFormat(format);
                if(brush!=0)GdipDeleteBrush(brush);
                GdipDeleteFontFamily(family);
            }
        }
        private void Paint(uint color,Action<nint> paint)
        {
            Check(GdipCreateSolidFill(color|0xff000000,out var b));
            try{paint(b);}finally{GdipDeleteBrush(b);}
        }
        private void Stroke(uint color,double width,bool dashed,Action<nint> draw)
        {
            Check(GdipCreatePen1(color|0xff000000,(float)Math.Max(1,width*Min),2,out var p));
            try
            {
                GdipSetPenLineCap197819(p,2,2,2);GdipSetPenLineJoin(p,2);
                if(dashed)GdipSetPenDashStyle(p,1);draw(p);
            }
            finally{GdipDeletePen(p);}
        }
        private void Poly(uint color,params Pt[] pts)=>Paint(color,b=>GdipFillPolygon(g,b,pts,pts.Length,1));
        private void Line(uint color,double size,bool dashed,params Pt[] pts)
        {
            if(node.Pen==InkStyle.Sketch&&pts.Length>=2)
            {
                float s=Min*.012f;
                var trace=pts.Select((p,i)=>new Pt(p.X+s*(float)Math.Cos(4.2*i),p.Y+s*(float)Math.Sin(2.1*i)-s*1.4f)).ToArray();
                Stroke(color,size*.7,dashed,p=>GdipDrawLines(g,p,trace,trace.Length));
            }
            Stroke(color,size,dashed,p=>GdipDrawLines(g,p,pts,pts.Length));
        }
        private void Oval(uint color,double x,double y,double rw,double rh,double stroke=0,bool dash=false)
        {
            var p=At(x-rw/2,y-rh/2);var extent=At(rw,rh);
            if(stroke>0)Stroke(color,stroke,dash,b=>GdipDrawEllipse(g,b,p.X,p.Y,extent.X,extent.Y));
            else Paint(color,b=>GdipFillEllipse(g,b,p.X,p.Y,extent.X,extent.Y));
        }
        private void Round(uint color,double x,double y,double rw,double rh,double r,double pen=0,bool dash=false)
        {
            var a=At(x,y);var size=At(rw,rh);
            double radius=Math.Min(size.X,size.Y)*r;
            var pts=new List<Pt>(77);
            for(int k=0;k<4;k++)
            {
                double cx=a.X+(k is 0 or 3?size.X-radius:radius),cy=a.Y+(k<2?size.Y-radius:radius);
                for(int i=0;i<=18;i++)
                {
                    double u=Math.PI*(k+i/18d)/2;
                    pts.Add(new((float)(cx+radius*Math.Cos(u)),(float)(cy+radius*Math.Sin(u))));
                }
            }
            pts.Add(pts[0]);
            if(pen>0)Line(color,pen,dash,pts.ToArray());else Poly(color,pts.ToArray());
        }

        private void Star()
        {
            var pts=new Pt[10];
            for(int k=0;k<10;k++)
            {
                double t=Math.PI*k*.2,r=k%2==0?.493:.224;
                pts[k]=At(.5+r*Math.Sin(t),.537-r*Math.Cos(t));
            }
            Poly(Ink,pts);
        }
        private void Heart()
        {
            var pts=new Pt[90];
            for(int k=0;k<90;k++)
            {
                double t=Math.PI*k/45;
                pts[k]=At(.5+.029*16*Math.Pow(Math.Sin(t),3),
                    .419-.031*(13*Math.Cos(t)-5*Math.Cos(2*t)-2*Math.Cos(3*t)-Math.Cos(4*t)));
            }
            Poly(Ink,pts);
        }
        private void Arrow()
        {
            var a=At(node.StartX,node.StartY);var b=At(node.EndX,node.EndY);
            string symbol=node.Symbol;
            double thickness=node.Stroke;
            var points=new List<Pt>(65);
            double dx=b.X-a.X,dy=b.Y-a.Y,span=Math.Max(1,Math.Sqrt(dx*dx+dy*dy));
            var bend=node.Bend*Min;
            for(int k=0;k<=64;k++)
            {
                double t=k/64d,v=2*t*(1-t)*bend;
                if(symbol=="arrowWave")v+=Math.Sin(4*Math.PI*t)*Min*.144;
                if(symbol is "arrowLoop" or "arrowReturn")
                {
                    v-=(1-Math.Cos(t*2*Math.PI))*Min*.12;
                    t+=Math.Sin(t*2*Math.PI)*.271;
                }
                points.Add(new((float)(a.X+dx*t-v*dy/span),(float)(a.Y+dy*t+v*dx/span)));
            }
            if(symbol is "arrowElbow" or "arrowTurn" or "arrowRoute" or "arrowTrend")
            {
                var mid=new Pt((a.X+b.X)/2,a.Y);
                points=symbol switch{
                    "arrowTrend"=>[a,At(.39,.36),At(.578,.62),b],
                    "arrowTurn"=>[a,new Pt(b.X,a.Y),b],
                    "arrowRoute"=>[a,mid,new Pt(mid.X,b.Y),b],
                    _=>[a,new Pt(a.X,b.Y),b]};
            }
            void Head(Pt p,Pt q,uint color,double width)
            {
                var theta=Math.Atan2(p.Y-q.Y,p.X-q.X);
                var r=Math.Clamp(width*3.4,.074,.285)*Min;
                Pt Tail(double d)=>new((float)(p.X-r*Math.Cos(theta+d)),(float)(p.Y-r*Math.Sin(theta+d)));
                Line(color,width,false,Tail(-.66),p,Tail(.66));
            }
            void DrawPath(uint color,double width)
            {
                Line(color,width,symbol is "arrowDashed" or "arrowRoute",points.ToArray());
                Head(points[^1],points[^2],color,width);
                if(symbol=="arrowBoth")Head(points[0],points[1],color,width);
                if(symbol=="arrowFork")
                {
                    var f=At(node.EndX,1-node.EndY);var from=points[points.Count/2];
                    Line(color,width,false,from,f);Head(f,from,color,width);
                }
                if(symbol=="arrowFast")
                {
                    Line(color,width*.59,false,At(.08,.38),At(.32,.38));
                    Line(color,width*.59,false,At(.15,.62),At(.4,.62));
                }
            }
            if(symbol=="arrowOutline")DrawPath(0xffffff,thickness*2.35);
            DrawPath(Ink,thickness);
        }
        private void Icon()
        {
            string id=node.Symbol;
            double pen=node.Stroke;
            const uint white=0xffffff,black=0x1a1b1e;
            uint contrast=((Ink>>16)*299+((Ink>>8)&255)*587+(Ink&255)*114)>178000?black:white;
            switch(id)
            {
                case "steps":for(int k=0;k<3;k++)Oval(Ink,.167+.333*k,.5,.238,.896);break;
                case "star":Star();break;
                case "heart":Heart();break;
                case "pointer":case "pointerBlue":case "pointerOutline":case "click":case "pointAt":
                    Pt[] p=[At(.18,.056),At(.203,.838),At(.402,.647),At(.562,.953),At(.733,.867),At(.572,.559),At(.859,.519),At(.18,.056)];
                    Poly(id=="pointerOutline"?white:Ink,p);Line(id=="pointerOutline"?Ink:white,.036,false,p);
                    if(id is "click" or "pointAt")Oval(Ink,.18,.134,.225,.225,.04);break;
                case "textCursor":
                    Line(Ink,pen,false,At(.5,.085),At(.5,.915));
                    for(int k=0;k<2;k++)Line(Ink,pen,false,At(.335,.085+.83*k),At(.665,.085+.83*k));break;
                case "crosshair":case "target":case "locate":case "move":
                    if(id!="move")Oval(Ink,.5,.5,.656,.656,pen);
                    for(int k=0;k<4;k++)
                    {
                        double x=Math.Cos(Math.PI*k/2),y=Math.Sin(Math.PI*k/2);
                        Line(Ink,pen,false,At(.5+x*.463,.5+y*.463),At(.5+x*(id=="move"?0:.187),.5+y*(id=="move"?0:.187)));
                        if(id=="move")Line(Ink,pen,false,At(.5+x*.37+y*.09,.5+y*.37+x*.09),
                            At(.5+x*.463,.5+y*.463),At(.5+x*.37-y*.09,.5+y*.37-x*.09));
                    }
                    if(id=="target")Oval(Ink,.5,.5,.335,.335,pen);
                    if(id=="locate")Oval(Ink,.5,.5,.167,.167);break;
                case "hand":case "tap":case "point":case "grab":case "handRight":
                    if(id=="handRight"){Words("☞",Ink,"Segoe UI Symbol");break;}
                    Round(Ink,.264,.416,.527,.514,.33);
                    Line(Ink,.139,false,At(.338,.758),At(.142,.514));
                    for(int k=0;k<4;k++)
                        Line(Ink,.104,false,At(.316+.139*k,.558),At(.316+.139*k,k==0||id is "hand" or "grab"?.126+.03*k:.301+.034*k));
                    if(id=="tap")Oval(Ink,.316,.147,.277,.277,pen*.68);break;
                case "box":case "dashedBox":case "square":case "handles":case "dottedFrame":case "screen":case "grid":
                    Round(Ink,.068,.068,.864,.864,id is "square" or "handles"?0:node.Radius*.63,pen,id is "dashedBox" or "dottedFrame");
                    if(id=="handles")for(int k=0;k<4;k++)Round(Ink,k%2*.864,k/2*.864,.136,.136,.1);
                    if(id=="screen")Line(Ink,pen,false,At(.09,.247),At(.91,.247));
                    if(id=="grid")for(int k=1;k<3;k++)
                    {Line(Ink,pen*.6,false,At(k/3d,.07),At(k/3d,.93));Line(Ink,pen*.6,false,At(.07,k/3d),At(.93,k/3d));}
                    break;
                case "corners":
                    for(int k=0;k<4;k++)
                    {
                        double x=.068+k%2*.864,y=.068+k/2*.864;
                        Line(Ink,pen,false,At(x,y+(.5-y)*.55),At(x,y),At(x+(.5-x)*.55,y));
                    }
                    break;
                case "circle":case "ring":case "dashedCircle":case "loop":
                    Oval(Ink,.5,.5,.896,.896,pen,id=="dashedCircle");
                    if(id=="loop")Oval(Ink,.535,.469,.905,.826,pen*.47);
                    break;
                case "dots":case "dotted":
                    int count=id=="dots"?3:10;
                    for(int k=0;k<count;k++)Oval(Ink,(k+.5)/count,.5,.64/count,.64*w/h/count);break;
                case "underline":case "dashes":case "marker":case "doubleLine":case "pencil":case "pen":case "swipe":
                    double lw=id switch{"marker"=>.557,"pencil"=>.052,"swipe"=>.257,"pen"=>.119,_=>pen*2};
                    Line(Ink,lw,id=="dashes",At(.071,.56),At(.943,.42));
                    if(id=="doubleLine")Line(Ink,lw*.8,false,At(.105,.813),At(.856,.644));break;
                case "scribble":case "wave":case "zigzag":
                    var curve=new Pt[65];
                    for(int k=0;k<65;k++)
                    {
                        double t=k/64d;
                        curve[k]=At(.042+.906*t,.5+.31*(id=="wave"?Math.Sin(t*9*Math.PI):
                            id=="zigzag"?2/Math.PI*Math.Asin(Math.Sin(t*12*Math.PI)):Math.Cos(t*39)*Math.Cos(t*6)));
                    }
                    Line(Ink,pen*2,false,curve);break;
                case "speech":case "message":case "speechOutline":case "conversation":case "quote":case "note":case "tip":
                    Round(Ink,.055,.128,.887,.635,id=="note"?.034:.251,id=="speechOutline"?pen:0);
                    if(id is not ("note" or "speechOutline"))Poly(Ink,At(.234,.68),At(.232,.908),At(.437,.694));
                    if(id=="quote")Words("“",contrast,"Georgia",.63);
                    else if(id=="tip")Words("TIP",contrast,"Arial",.662);
                    else if(id=="message")for(int k=0;k<3;k++)Oval(contrast,.305+.195*k,.45,.094,.094);
                    else if(id=="conversation")Round(contrast,.384,.439,.526,.261,.41);
                    else if(id=="note")for(int k=0;k<3;k++)Line(contrast,.034,false,At(.221,.294+.14*k),At(.785,.294+.14*k));
                    break;
                case "magnifier":case "inspect":case "screenSearch":
                    Oval(Ink,.405,.399,.659,.659,pen*1.48);Line(Ink,pen*2,false,At(.656,.643),At(.923,.91));
                    if(id=="inspect"){Line(Ink,pen,false,At(.23,.4),At(.58,.4));Line(Ink,pen,false,At(.405,.239),At(.405,.56));}
                    if(id=="screenSearch")Round(Ink,.218,.27,.365,.26,.06,pen);break;
                case "question":case "check":case "coin":
                    Oval(Ink,.5,.5,.921,.921);Words(id=="coin"?"B":id=="check"?"✓":"?",contrast,"Segoe UI Symbol",.76);
                    if(id=="coin")Oval(contrast,.5,.5,.818,.818,.022);break;
                case "pin":
                    Poly(Ink,At(.196,.53),At(.5,.96),At(.804,.53));Oval(Ink,.5,.392,.679,.679);Oval(contrast,.5,.39,.273,.273);break;
                case "like":
                    Poly(Ink,At(.286,.438),At(.485,.237),At(.526,.071),At(.634,.071),At(.689,.172),At(.604,.407),
                        At(.891,.407),At(.93,.495),At(.809,.847),At(.684,.885),At(.286,.864));
                    Round(Ink,.072,.445,.16,.422,.176);break;
                case "light":case "idea":
                    Oval(Ink,.5,.448,.47,.47,id=="idea"?pen:0);
                    for(int k=0;k<8;k++)
                    {
                        double a=k*Math.PI*.25;if(k==2&&id=="idea")continue;
                        Pt P(double r)=>At(.5+Math.Cos(a)*r,.448+Math.Sin(a)*r);Line(Ink,pen,false,P(.336),P(.413));
                    }
                    if(id=="idea")Round(Ink,.398,.737,.204,.1,.4);break;
                case "contrast":case "highlight":case "soften":
                    Oval(Ink,.5,.5,.87,.87,pen);
                    if(id=="contrast")Poly(Ink,Enumerable.Range(0,51).Select(k=>At(.5+.422*Math.Sin(k*Math.PI/50),.5+.422*Math.Cos(k*Math.PI/50))).ToArray());
                    if(id=="highlight")Oval(Ink,.5,.5,.532,.532);
                    if(id=="soften")for(int k=0;k<4;k++)Oval(Ink,.5,.5,.166*k,.166*k,pen*.4,true);break;
                case "shield":
                    Poly(Ink,At(.5,.034),At(.886,.183),At(.863,.542),At(.74,.759),At(.5,.956),At(.264,.758),At(.13,.536),At(.106,.183));
                    Line(contrast,.068,false,At(.338,.474),At(.467,.603),At(.676,.321));break;
                case "bird":
                    Oval(Ink,.45,.54,.659,.39);Oval(Ink,.69,.376,.35,.35);
                    Poly(Ink,At(.837,.341),At(.993,.46),At(.789,.461));Oval(white,.726,.361,.06,.06);
                    Poly(Ink,At(.341,.442),At(.02,.185),At(.177,.613));break;
                default:
                    if(id.Length>1&&char.IsAsciiDigit(id[^1]))
                    {
                        if(id.StartsWith("tile",StringComparison.Ordinal))Round(Ink,.06,.06,.88,.88,node.Radius);
                        else Oval(Ink,.5,.5,.928,.928,id.StartsWith("ring",StringComparison.Ordinal)?pen:0);
                        Words((id.StartsWith("index",StringComparison.Ordinal)?"0":"")+id[^1],
                            id.StartsWith("ring",StringComparison.Ordinal)?Ink:contrast,"Arial",.78);
                    }
                    else Star();
                    break;
            }
        }
        public void Draw()
        {
            switch(node.Kind)
            {
                case TitleShape.Text:Words(node.Text,Ink);break;
                case TitleShape.Box:Round(Ink,0,0,1,1,node.Radius);break;
                case TitleShape.Line:Round(Ink,0,0,1,1,.5);break;
                case TitleShape.Ellipse:Oval(Ink,.5,.5,1,1);break;
                case TitleShape.Image:Picture();break;
                case TitleShape.Star:Star();break;
                case TitleShape.Heart:Heart();break;
                case TitleShape.Arrow:Arrow();break;
                case TitleShape.Icon:Icon();break;
            }
        }
    }
}
