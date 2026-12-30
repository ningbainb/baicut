using BaiCut.Core;
using Microsoft.UI.Xaml.Controls;

namespace BaiCut.Desktop;

internal sealed partial class EditorWindow
{
    private static readonly string[] AnimationNames=["无","淡化","弹出","左侧","右侧","上方","下方","左上","右上","左下","右下"];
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
            panel.Children.Add(Word("添加进出动效","从八个方向进入和退出",()=>Set(new(StickerMotion.SlideLeft)),0,"\uE945",fill:Tint));
            return;
        }
        panel.Children.Add(Line());
        panel.Children.Add(Copy("入场方向",12,Text,600));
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
        Choice("入场效果",AnimationNames,(int)current.Entry,n=>Set(current with {Entry=(StickerMotion)n}));
        Choice("退场效果",["自动 · "+AnimationNames[(int)current.Departure()],..AnimationNames],
            current.Exit.HasValue?(int)current.Exit.Value+1:0,n=>Set(current with {Exit=n==0?null:(StickerMotion)(n-1)}));
        Choice("节奏",["平滑","轻快","柔和"],(int)current.Curve,n=>Set(current with {Curve=(ElementCurve)n}));
        panel.Children.Add(Copy("入场 / 退场时长",12,Sub,550));
        Adjust(panel,0,5000,current.EnterMs,"ms",n=>Set(current with {EnterMs=n}));
        Adjust(panel,0,5000,current.ExitMs,"ms",n=>Set(current with {ExitMs=n}));
        Pair(panel,"预览动效","移除动效",()=>{PausePlayback();Seek(item.Start);Play();},()=>Set(null));
    }
}
