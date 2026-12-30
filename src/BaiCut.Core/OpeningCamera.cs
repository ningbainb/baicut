namespace BaiCut.Core;

// Main-screen choreography from DogSC FrameScene.openingSample/flight.
// Stored on the source clock so a trim never replays the entrance.
public enum OpeningCamera { Converge, SideSlide, Light3D, Rise, Orbit, Focus }

public sealed partial class EditSession
{
    public bool SetOpening(OpeningCamera? preset,long duration,ElementCurve curve=ElementCurve.Swift)
    {
        if(duration<=0 || duration>900000 || !Enum.IsDefined(curve))return false;
        duration=Math.Min(duration,Current.Duration);
        var clips=Current.Clips.ToArray();
        bool changed=false;
        for(int i=0;i<clips.Length;i++)
        {
            var part=clips[i];
            long at=Current.At(i);
            bool add=at<duration && preset.HasValue;
            if(!add && part.Spatial?.Any(s=>s.Opening!=null)!=true)continue;
            var list=part.Spatial?.Where(s=>s.Opening==null).ToList()??[];
            if(add)
            {
                long origin=part.Start-at;
                if(list.Any(s=>s.Start<origin+duration && s.End>origin))return false;
                var (pitch,yaw,scale,perspective)=preset switch
                {
                    OpeningCamera.Converge=>(0,0,72,0), OpeningCamera.SideSlide=>(0,0,94,0),
                    OpeningCamera.Light3D=>(9,-22,80,72), OpeningCamera.Rise=>(21,-6,81,76),
                    OpeningCamera.Orbit=>(-7,-29,81,76), _=>(-5,8,114,65)
                };
                list.Add(new SpatialShot(origin,origin+duration,pitch,yaw,0,scale,perspective,
                    EnterMs:0,ExitMs:(int)Math.Round(duration/90d),Shutter:55,
                    Softness:preset==OpeningCamera.Focus?100:0,Opening:preset,OpeningCurve:curve));
            }
            clips[i]=part with {Spatial=list.Count>0 ? list.OrderBy(s=>s.Start).ToArray():null};
            changed|=!part.SameSpatial(clips[i]);
        }
        return changed && Apply(clips,0);
    }
}
