using BaiCut.Core;
using Microsoft.UI.Xaml.Controls;

namespace BaiCut.Desktop;

internal sealed partial class EditorWindow
{
    private static string[] AnimationNames => UiOptions<string[]>(static () => [Ui("无"),Ui("淡化"),Ui("弹出"),Ui("左侧"),Ui("右侧"),Ui("上方"),Ui("下方"),Ui("左上"),Ui("右上"),Ui("左下"),Ui("右下")]);
    private static readonly (string Arrow,StickerMotion Motion)[] Directions=[
        ("↖",StickerMotion.SlideTopLeft),("↑",StickerMotion.SlideUp),("↗",StickerMotion.SlideTopRight),
        ("←",StickerMotion.SlideLeft),("●",StickerMotion.Pop),("→",StickerMotion.SlideRight),
        ("↙",StickerMotion.SlideBottomLeft),("↓",StickerMotion.SlideDown),("↘",StickerMotion.SlideBottomRight)];

    private void LayerAnimationControls(StackPanel panel,LayerClip item,Action<LayerClip> commit)
    {
        void Set(LayerMotion? motion)
        {
            if(Ready && Edit.Layers.Contains(item))commit(item with {Animation=motion});
        }
        if(item.Animation is not { } current)
        {
            panel.Children.Add(Word(Ui("添加进出动效"),Ui("从八个方向进入和退出"),()=>Set(new(StickerMotion.SlideLeft)),0,"\uE945",fill:Tint));
            return;
        }
        panel.Children.Add(Line());
        panel.Children.Add(Copy(Ui("入场方向"),12,Text,600));
        var grid=Matrix([-1,5,-1,5,-1],[30,5,30,5,30]);
        for(int i=0;i<Directions.Length;i++)
        {
            var (icon,mode)=Directions[i];
            Put(grid,Word(icon,AnimationNames[(int)mode],()=>Set(current with {Entry=mode}),0,
                height:30,fill:current.Entry==mode?Tint:Paper),i%3*2,i/3*2);
        }
        panel.Children.Add(grid);
        void Choice(string label,string[] names,int selected,Action<int> apply)
        {
            var field=SelectBox(label,names,selected);
            field.SelectionChanged+=(_,_)=>{if(field.SelectedIndex>=0 && field.SelectedIndex!=selected)apply(field.SelectedIndex);};
            panel.Children.Add(field);
        }
        Choice(Ui("入场效果"),AnimationNames,(int)current.Entry,n=>Set(current with {Entry=(StickerMotion)n}));
        Choice(Ui("退场效果"),[Ui("自动 · ")+AnimationNames[(int)current.Departure()],..AnimationNames],
            current.Exit.HasValue?(int)current.Exit.Value+1:0,n=>Set(current with {Exit=n==0?null:(StickerMotion)(n-1)}));
        Choice(Ui("节奏"),[Ui("平滑"),Ui("轻快"),Ui("柔和")],(int)current.Curve,n=>Set(current with {Curve=(ElementCurve)n}));
        panel.Children.Add(Copy(Ui("入场 / 退场时长"),12,Sub,550));
        Adjust(panel,0,5000,current.EnterMs,"ms",n=>Set(current with {EnterMs=n}));
        Adjust(panel,0,5000,current.ExitMs,"ms",n=>Set(current with {ExitMs=n}));
        Pair(panel,Ui("预览动效"),Ui("移除动效"),()=>{PausePlayback();Seek(item.Start);Play();},()=>Set(null));
    }
}
