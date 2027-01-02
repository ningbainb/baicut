using BaiCut.Core;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace BaiCut.Desktop;

internal sealed partial class EditorWindow
{
    private ClipLayout? _copiedLayout;
    private LayerClip? _copiedCamera;

    private void RotationPanel(StackPanel panel,LayerClip? inset=null)
    {
        var session=_session!;
        var primary=session.Selection;
        var value=(inset==null?primary.Rotation:inset.Rotation)??default;
        void Apply(ClipRotation next)
        {
            if(!Ready||_session!=session||_dialog)return;
            if(inset==null)
            {
                if(session.Selection.Id!=primary.Id||!CanWrite(true,false))return;
            }
            else if(!Edit.Layers.Contains(inset))return;
            if(session.SetRotation(inset?.Id,next))Changed(_position);
        }
        panel.Children.Add(Line());
        var header=Matrix([-1,58]);
        Put(header,Copy(Ui("旋转与调平"),13,Text,620));
        Put(header,Word(Ui("重置"),Ui("重置素材旋转"),()=>Apply(default),56,height:24,fill:Paper),1);
        panel.Children.Add(header);
        Pair(panel,Ui("↶  左转 90°"),Ui("↷  右转 90°"),
            ()=>Apply(new(value.Turns-1,value.Angle)),()=>Apply(new(value.Turns+1,value.Angle)));
        var row=Matrix([-1,54]);
        var slider=Put(row,new Slider{Minimum=-45,Maximum=45,StepFrequency=.1,Value=value.Angle,
            Height=28,MinHeight=0,IsThumbToolTipEnabled=false,Foreground=ColorOf(AccentBlue)});
        var reading=Put(row,Copy($"{value.Angle:F1}°",12,Text,550),1);
        reading.HorizontalAlignment=HorizontalAlignment.Right;
        var delay=slider.DispatcherQueue.CreateTimer();
        delay.Interval=TimeSpan.FromMilliseconds(145);delay.IsRepeating=false;
        delay.Tick+=(_,_)=>{if(slider.IsLoaded)Apply(new(value.Turns,slider.Value));};
        slider.ValueChanged+=(_,e)=>{reading.Text=$"{e.NewValue:F1}°";delay.Stop();delay.Start();};
        slider.DoubleTapped+=(_,_)=>{delay.Stop();Apply(new(value.Turns,0));};
        panel.Children.Add(row);
        if(inset==null&&primary.Layout!=null)
            panel.Children.Add(Word(Ui("恢复全片布局"),Ui("移除粘贴的片段构图"),()=>{
                if(CanWrite(true,false)&&session.ResetLayout())Changed(_position);
            },0,height:30,fill:Tint));
    }
}
