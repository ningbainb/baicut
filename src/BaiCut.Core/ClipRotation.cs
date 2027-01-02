using System.Numerics;
using System.Text.Json.Serialization;

namespace BaiCut.Core;

// DogSC MediaRotation (MIT). Apply quarter turns first. A fine correction
// covers the turned rectangle without changing its aspect ratio.
public readonly record struct ClipRotation
{
    public int Turns {get;}
    public double Angle {get;}
    [JsonIgnore] public bool SwapsAxes=>(Turns&1)!=0;
    [JsonIgnore] public double Degrees=>Turns*90+Angle;
    [JsonConstructor]
    public ClipRotation(int turns,double angle)
    {
        Turns=((turns%4)+4)%4;
        Angle=double.IsFinite(angle)?Math.Round(Math.Clamp(angle,-45,45),1):0;
    }

    public Matrix3x2 Transform(float width,float height)
    {
        if(!(width>0&&height>0))throw new ArgumentOutOfRangeException(nameof(width));
        if(this==default)return Matrix3x2.Identity;
        float w=SwapsAxes?height:width,h=SwapsAxes?width:height;
        float a=(float)(Angle*Math.PI/180);
        float z=MathF.Abs(MathF.Cos(a))+MathF.Abs(MathF.Sin(a))*MathF.Max(w/h,h/w);
        return Matrix3x2.CreateTranslation(-.5f,-.5f)*Matrix3x2.CreateScale(width,height)*
            Matrix3x2.CreateRotation((float)(Degrees*Math.PI/180))*Matrix3x2.CreateScale(z/w,z/h)*
            Matrix3x2.CreateTranslation(.5f,.5f);
    }

    public Vector4 SampleMatrix(float width,float height)
    {
        if(!Matrix3x2.Invert(Transform(width,height),out var value))return default;
        return new(value.M11,value.M21,value.M12,value.M22);
    }

    public Vector2 Forward(Vector2 point,float width,float height)=>Vector2.Transform(point,Transform(width,height));
    public Vector2 Inverse(Vector2 point,float width,float height)=>
        Matrix3x2.Invert(Transform(width,height),out var map)?Vector2.Transform(point,map):point;
}

public sealed partial class EditSession
{
    public bool SetRotation(Guid? layer,ClipRotation rotation)
    {
        ClipRotation? value=rotation==default?null:rotation;
        if(layer==null)return Selection.Rotation!=value&&Replace(Selection with{Rotation=value});
        var item=Current.Layers.FirstOrDefault(l=>l.Id==layer&&l.Kind==LayerType.Video);
        return item!=null&&SetLayer(item with{Rotation=value});
    }
}
