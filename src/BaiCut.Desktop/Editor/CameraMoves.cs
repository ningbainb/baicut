using BaiCut.Core;
using Microsoft.UI.Xaml.Controls;

namespace BaiCut.Desktop;

internal sealed partial class EditorWindow
{
    private void CameraMoves(StackPanel panel,LayerClip item)
    {
        var style=item.Portrait!;
        long lo=Math.Max(item.Start,WorkRange?.Start??_position);
        long hi=Math.Min(item.Start+item.Length,WorkRange?.End??lo+225000);
        long source=lo-item.Start+item.Offset,end=hi-item.Start+item.Offset;
        var steps=style.Moves??[];
        long tick=_position-item.Start+item.Offset;
        var selected=steps.FirstOrDefault(x=>x.Start<=tick&&x.End>tick);
        void Update(IEnumerable<CameraStep> moves,long at)
        {
            if(!Ready||!Edit.Layers.Contains(item))return;
            var list=moves.OrderBy(s=>s.Start).ToArray();
            try
            {
                if(_session!.SetLayer(item with{Portrait=style with{Moves=list.Length>0?list:null}}))
                    Changed(Math.Clamp(at,0,Edit.Duration-1));
            }
            catch(InvalidDataException ex){Notify(ex.Message);}
        }
        void Place(int x,int y,bool full)
        {
            if(hi-lo<3000){Notify(Ui("请将播放头或入出点移到人像片段内。"));return;}
            int ms=(int)Math.Min(480,(hi-lo)/270);
            var next=new CameraStep(source,end,x,y,item.Scale,style.Roundness,100,style.Shape,full,ms,ms);
            Update(steps.Where(m=>m.End<=source||m.Start>=end).Append(next),lo+(hi-lo)/2);
        }
        var line=Matrix([-1,79]);
        Put(line,Copy(Ui("人像运镜")+(steps.Length>0?"  ·  "+steps.Length:""),12,Text,610));
        Button add=null!;
        add=Put(line,Word(Ui("添加  ⌄"),Ui("按入出点放置，未设置时从播放头起 2.5 秒"),()=>Menu(add,
        [
            (Ui("推到全屏"),()=>Place(50,50,true)),(Ui("移到左上"),()=>Place(0,0,false)),
            (Ui("移到右上"),()=>Place(100,0,false)),(Ui("移到左下"),()=>Place(0,100,false)),
            (Ui("移到右下"),()=>Place(100,100,false)),(Ui("居中讲解"),()=>Place(50,50,false))
        ]),0,height:25,fill:Tint),1);
        panel.Children.Add(line);
        if(steps.Length==0)return;
        var options=steps.Where(m=>m.Start<item.Offset+item.Length&&m.End>item.Offset).ToArray();
        var choose=SelectBox("",options.Select(m=>Stamp(Math.Max(item.Start,item.Start+m.Start-item.Offset),true)+
            (m.Full?Ui("   全屏"):Ui("   人像框"))).ToArray(),Array.IndexOf(options,selected));
        choose.Header=null;
        choose.SelectionChanged+=(_,_)=>
        {
            if(choose.SelectedIndex<0||!choose.IsLoaded)return;
            var m=options[choose.SelectedIndex];
            Seek(item.Start-item.Offset+(Math.Max(item.Offset,m.Start)+Math.Min(item.Offset+item.Length,m.End))/2);
            DrawInspector();
        };
        panel.Children.Add(choose);
        if(selected==null)return;
        void ChangeStep(CameraStep move)=>Update(steps.Select(m=>m==selected?move:m),_position);
        if(!selected.Full)
        {
            ArtLevel(panel,Ui("大小"),5,100,selected.Size,v=>ChangeStep(selected with{Size=v}));
            ArtLevel(panel,Ui("位置 X"),0,100,selected.Left,v=>ChangeStep(selected with{Left=v}));
            ArtLevel(panel,Ui("位置 Y"),0,100,selected.Top,v=>ChangeStep(selected with{Top=v}));
        }
        ArtLevel(panel,Ui("不透明度"),0,100,selected.Opacity,v=>ChangeStep(selected with{Opacity=v}));
        ArtLevel(panel,Ui("进入"),0,2000,selected.EnterMs,v=>ChangeStep(selected with{EnterMs=v}),"ms");
        ArtLevel(panel,Ui("回落"),0,2000,selected.ReturnMs,v=>ChangeStep(selected with{ReturnMs=v}),"ms");
        Pair(panel,selected.Full?Ui("改为框内"):Ui("推到全屏"),Ui("移除此段"),()=>ChangeStep(selected with{Full=!selected.Full}),
            ()=>Update(steps.Where(m=>m!=selected),_position));
    }
}
