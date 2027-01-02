using BaiCut.Core;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Windows.Foundation;

namespace BaiCut.Desktop;

internal sealed partial class EditorWindow
{
    private static string[] OpeningNames => UiOptions<string[]>(static () => [Ui("聚拢"),Ui("侧滑"),Ui("轻 3D"),Ui("升起"),Ui("侧旋"),Ui("入焦")]);
    private static readonly SpatialShot[] OpeningSamples=Enum.GetValues<OpeningCamera>().Select(preset=>
    {
        var model=new EditSession(Guid.NewGuid(),90000);
        model.SetOpening(preset,90000,ElementCurve.Swift);
        return model.Selection.Spatial![0];
    }).ToArray();

    private void OpeningGallery(StackPanel column)
    {
        var current=Edit.Clips[0].Spatial?.FirstOrDefault(s=>s.Opening!=null);
        int duration=current==null ? 1200:(int)Math.Clamp((current.End-current.Start)/90,200,5000);
        var rhythm=current?.OpeningCurve??ElementCurve.Swift;
        var selected=current?.Opening;
        column.Children.Add(SectionLabel(Ui("主画面入场")));
        var gallery=Matrix([-1,5,-1,5,-1],[68,5,68]);
        void Apply(OpeningCamera? next)
        {
            if(!Ready || _opening || _dialog)return;
            if(_clipLocked){Notify(Ui("请先解锁画面轨。"));return;}
            PausePlayback();
            if(!_session!.SetOpening(next,duration*90L,rhythm))
            {
                if(next!=selected || current?.End-current?.Start!=duration*90L)
                    Notify(Ui("未修改开场。请检查是否与已有 3D 镜头重叠。"));
                return;
            }
            Changed(next==null ? 0:Math.Min(Edit.Duration-1,duration*30L));
        }
        foreach(var preset in Enum.GetValues<OpeningCamera>())
        {
            int i=(int)preset;
            var face=Rail(3,true);
            face.HorizontalAlignment=HorizontalAlignment.Center;
            var icon=new Canvas{Width=52,Height=32,IsHitTestVisible=false};
            // Ghost and foreground planes use the actual projected trajectory.
            var shot=OpeningSamples[i];
            foreach(int t in new[]{14000,44000})
            {
                var plane=shot.At(t,1.6f,new(.5f));
                var points=new PointCollection();
                foreach(var uv in new System.Numerics.Vector2[]{new(0,0),new(1,0),new(1,1),new(0,1)})
                {
                    var pos=plane.Project(uv);
                    points.Add(new Point(15+pos.X*32,7+pos.Y*20));
                }
                icon.Children.Add(new Microsoft.UI.Xaml.Shapes.Polygon{Points=points,Stroke=ColorOf(Blue),
                    Fill=ColorOf(t<20000?Tint:Blue),StrokeThickness=1,Opacity=t<20000?.41:.88});
            }
            face.Children.Add(icon);
            var label=Copy(OpeningNames[i],11.5,preset==selected?Blue:Text,580);
            label.HorizontalAlignment=HorizontalAlignment.Center;
            face.Children.Add(label);
            Put(gallery,ActionKey(face,Ui("应用")+OpeningNames[i]+Ui("开场"),()=>Apply(preset),0,68,
                preset==selected?Tint:Well,10),i%3*2,i/3*2);
        }
        column.Children.Add(gallery);
        var curves=SelectBox(Ui("开场节奏"),[Ui("平滑"),Ui("轻快"),Ui("柔和")],(int)rhythm);
        curves.SelectionChanged+=(_,_)=>{if(curves.SelectedIndex>=0){rhythm=(ElementCurve)curves.SelectedIndex;if(selected!=null)Apply(selected);}};
        column.Children.Add(curves);
        column.Children.Add(Copy(Ui("镜头时长"),12,Sub,550));
        Adjust(column,200,5000,duration,"ms",n=>{duration=n;if(selected!=null)Apply(selected);});
        if(selected!=null)Pair(column,Ui("播放开场"),Ui("移除运镜"),()=>{PausePlayback();Seek(0);Play();},()=>Apply(null));
        column.Children.Add(Line());
    }
}
