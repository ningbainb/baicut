namespace BaiCut.Core;

public readonly record struct CameraBubble(int Width,int Height,int Radius)
{
    // DogSC CameraPreviewWindow: this aperture does not include the native shadow.
    public static CameraBubble Measure(int shape,int width,int height)
    {
        if(shape!=2)return new(240,240,shape==1?42:120);
        double aspect=width<=0 || height<=0?16d/9:Math.Clamp((double)width/height,.125,8);
        int w=aspect>=1?288:(int)Math.Round(288*aspect);
        int h=aspect>=1?(int)Math.Round(288/aspect):288;
        return new(w,h,(int)Math.Round(Math.Min(28,Math.Min(w,h)*.16)));
    }
}
