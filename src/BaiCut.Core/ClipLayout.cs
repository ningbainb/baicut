namespace BaiCut.Core;

// Keep framing separate from crop, media time, grading and aspect ratio.
public sealed record ClipLayout(int Background,int Padding,int Radius,int Shadow,bool Chrome,int FrameKind,string? FrameText)
{
    public static ClipLayout From(CanvasLook value)=>new(value.Background,value.Padding,value.Radius,
        value.Shadow,value.Chrome,value.FrameKind,value.FrameText);

    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public FrameCrop? Crop {get;init;}

    internal void Validate()
    {
        Crop?.Validate();
        if(Background is <0 or >7 || Padding is <0 or >30 || Radius is <0 or >12 || Shadow is <0 or >100 ||
            FrameKind is <0 or >6 || FrameText is {Length:>120} || FrameText?.Contains('\0')==true)
            throw new InvalidDataException("片段布局数据无效。");
    }

    public CanvasLook Apply(CanvasLook target)
    {
        var look=target with{Background=Background,Padding=Padding,Radius=Radius,Shadow=Shadow,Chrome=Chrome,FrameKind=FrameKind,FrameText=FrameText};
        return Crop is {} crop?look with{CropLeft=crop.Left,CropTop=crop.Top,CropRight=crop.Right,CropBottom=crop.Bottom}:look;
    }
}

public sealed record FrameCrop(double Left,double Top,double Right,double Bottom)
{
    internal void Validate()
    {
        if(Left is not (>=0 and <=.85)||Top is not (>=0 and <=.85)||Right is not (>=0 and <=.85)||Bottom is not (>=0 and <=.85)||
           Left+Right>.90||Top+Bottom>.90)throw new InvalidDataException("裁切范围无效。");
    }
}
