using BaiCut.Core;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace BaiCut.Desktop;

internal sealed partial class EditorWindow
{
    private readonly Dictionary<(Guid Id,long Tick),Border> _spatialBars=[];
    private (EditClip Clip, SpatialShot Shot, SpatialShot Updated, long At)? _movingSpatial;

    private bool StartSpatialDrag(double x,long tick)
    {
        int i=Edit.Find(tick);
        var clip=Edit.Clips[i];
        long baseline=Edit.At(i)-clip.Start;
        var shot=SpatialShot.Active(clip.Spatial,tick-baseline);
        if (shot==null) return false;
        _session!.Select(i); _rangeAnchor=null;
        _tab=Inspector.Effects; _editSpatial=true;
        _movingSpatial=(clip,shot,shot,baseline);
        _dragAnchor=tick;
        double a=X(Math.Max(shot.Start,clip.Start)+baseline), b=X(Math.Min(shot.End,clip.Start+clip.Length)+baseline);
        _dragPart=b-a<20 ? 0 : x-a<7 ? -1 : b-x<7 ? 1 : 0;
        _edge=7;
        Seek(tick);DrawInspector();HighlightSelection();
        if(_spatialBars.TryGetValue((clip.Id,shot.Start),out var face)) face.Background=ColorOf(Tint);
        return true;
    }
    private void DragSpatial(long tick)
    {
        if(_movingSpatial is not { } drag || _session!.Selection!=drag.Clip)return;
        var (clip,s,_,offset)=drag;
        var shots=clip.Spatial!;
        long left=Math.Max(clip.Start,shots.LastOrDefault(x=>x.End<=s.Start)?.End ?? 0);
        long right=Math.Min(clip.Start+clip.Length,shots.FirstOrDefault(x=>x.Start>=s.End)?.Start ?? long.MaxValue);
        long a=Math.Max(left,s.Start), b=Math.Min(right,s.End), min=Math.Min(3000,b-a);
        if(min<1)return;
        SpatialShot next;
        if(_dragPart<0) next=s with {Start=Snap(tick,a+offset,0,left+offset,b-min+offset)-offset};
        else if(_dragPart>0) next=s with {End=Snap(tick,b+offset,0,a+min+offset,right+offset)-offset};
        else
        {
            long shift=Snap(a+offset+tick-_dragAnchor,a+offset,b-a,left+offset,right-b+a+offset)-a-offset;
            next=s with {Start=s.Start+shift,End=s.End+shift};
        }
        _movingSpatial=(clip,s,next,offset);
        if(_spatialBars.TryGetValue((clip.Id,s.Start),out var face))
        {
            BoundDragFace(face,Math.Max(left,next.Start)+offset,Math.Min(right,next.End)+offset);
            long point=(_dragPart>0?next.End:next.Start)+offset;
            DragReadout(point,130,Stamp(point,true));
        }
    }
    private void FinishSpatialDrag()
    {
        var drag=_movingSpatial;
        _movingSpatial=null;
        if(drag is not { } d || !Ready || d.Clip!=_session!.Selection || d.Shot==d.Updated) { DrawTimeline();return; }
        if (_session.SetSpatial(d.Clip.Spatial!.Select(s=>s==d.Shot ? d.Updated : s).ToArray()))
        {
            long a=Math.Max(d.Clip.Start,d.Updated.Start),b=Math.Min(d.Clip.Start+d.Clip.Length,d.Updated.End);
            Changed(d.At+(a+b)/2);
        }
    }

    private bool _editSpatial;
    private int _spatialPage;

    private bool SpatialControls(StackPanel panel, EditClip clip)
    {
        long at = Edit.At(_session!.Selected);
        long tick = clip.Start + Math.Clamp(_position-at,0,clip.Length-1);
        var shots = clip.Spatial ?? [];
        var shot = SpatialShot.Active(shots,tick);
        var header = Matrix([-1,0]);
        Put(header,Word(Ui("屏幕 3D"), Ui("展开或收起 3D 参数"), () =>
        {
            _editSpatial = !_editSpatial; DrawInspector();
        },0,"\uE809",fill:_editSpatial ? Tint:Paper));
        Put(header,Word(shot==null ? Ui("+ 添加") : Ui("移除"),shot==null ? Ui("从播放头添加 3D 运镜") : Ui("移除当前 3D 运镜"),() =>
        {
            if (!Ready || _session!.Selection != clip) return;
            if (shot != null)
            {
                var rest = shots.Where(s=>s!=shot).ToArray();
                if (_session.SetSpatial(rest.Length==0 ? null : rest)) Changed(_position);
                return;
            }
            long end = Math.Min(clip.Start+clip.Length,tick+270000);
            foreach (var other in shots) if (other.Start>tick) end=Math.Min(end,other.Start);
            if (end-tick < 3000) { Notify(Ui("请把播放头移到至少剩余一帧的空白处。")); return; }
            _editSpatial=true;
            var add = new SpatialShot(tick,end);
            if (_session.SetSpatial(shots.Append(add).OrderBy(s=>s.Start).ToArray()))
                Changed(at+tick-clip.Start+Math.Min(62000,(end-tick)/2));
        },68,fill:Paper),1);
        panel.Children.Add(header);
        if (!_editSpatial) return false;
        _aim.Visibility=Visibility.Collapsed;
        if (shot==null)
        {
            panel.Children.Add(Tip(Ui("把播放头移到空白处，点「添加」创建镜头。点时间线上的 3D 条可继续编辑。")));
            foreach (var item in shots.Where(s=>s.End>clip.Start && s.Start<clip.Start+clip.Length).Take(40))
            {
                long start=Math.Max(item.Start,clip.Start), end=Math.Min(item.End,clip.Start+clip.Length);
                panel.Children.Add(Word(UiF($"屏幕 3D   {Stamp(at+start-clip.Start,true)}"),Ui("选择此运镜"),() =>
                {
                    Seek(at-clip.Start+(start+end)/2);DrawInspector();
                },0,fill:Paper));
            }
            return true;
        }
        void EditShot(SpatialShot next)
        {
            if (!Ready || _session!.Selection != clip) return;
            var list=shots.Select(s=>s==shot ? next : s).ToArray();
            if (_session.SetSpatial(list)) Changed(Math.Clamp(_position,at+Math.Max(0,next.Start-clip.Start),
                at+Math.Min(clip.Length,next.End-clip.Start)-1));
        }
        void Slider(string name,int min,int max,int current,int reset,Func<int,SpatialShot> edit,string unit="°")
        {
            panel.Children.Add(Copy(name,11.5,Sub,540));
            Adjust(panel,min,max,Math.Clamp(current,min,max),unit,v=>EditShot(edit(v)),defaultValue:reset);
        }
        void Strip(string[] names,int selected,Action<int> choose,int columns=3)
        {
            var row=Matrix(Enumerable.Repeat(-1d,columns).ToArray(),Enumerable.Repeat(30d,(names.Length+columns-1)/columns).ToArray());
            row.ColumnSpacing=3;row.RowSpacing=3;
            for(int i=0;i<names.Length;i++)
            {
                int j=i;
                Put(row,ActionKey(Copy(names[i],11.5,i==selected ? AccentBlue:Text,580),names[i],()=>choose(j),
                    0,29,i==selected ? Tint:Paper,7),i%columns,i/columns);
            }
            panel.Children.Add(row);
        }
        panel.Children.Add(Copy($"{Stamp(at+Math.Max(0,shot.Start-clip.Start),true)}   –   {Stamp(at+Math.Min(clip.Length,shot.End-clip.Start),true)}",11,Sub,550));
        Strip([Ui("位置"),Ui("过渡"),Ui("画面效果")],_spatialPage,i=>{_spatialPage=i; DrawInspector();});
        panel.Children.Add(Line());
        if (_spatialPage==0)
        {
            Strip([Ui("向左"),Ui("正面"),Ui("向右"),Ui("俯视"),Ui("斜飞"),Ui("环绕")],-1,i=>EditShot(i switch
            {
                0=>shot with {Pitch=5,Yaw=-26,Roll=-3,Scale=86},
                1=>shot with {Pitch=0,Yaw=0,Roll=0,Scale=100},
                2=>shot with {Pitch=5,Yaw=26,Roll=3,Scale=86},
                3=>shot with {Pitch=32,Yaw=0,Roll=0,Scale=88},
                4=>shot with {Pitch=19,Yaw=-28,Roll=-10,Scale=82,Entrance=SlideFrom.Bottom},
                _=>shot with {Pitch=14,Yaw=28,Roll=7,Scale=83,Follow=true,DynamicTilt=true}
            }));
            Slider(Ui("X 轴旋转"),-75,75,shot.Pitch,0,v=>shot with {Pitch=v});
            Slider(Ui("Y 轴旋转"),-75,75,shot.Yaw,0,v=>shot with {Yaw=v});
            Slider(Ui("Z 轴旋转"),-180,180,shot.Roll,0,v=>shot with {Roll=v});
            Slider(Ui("缩放"),20,500,shot.Scale,100,v=>shot with {Scale=v},"%");
            Slider(Ui("透视"),0,200,shot.Perspective,65,v=>shot with {Perspective=v},"%");
            Strip([Ui("手动定位"),Ui("自动跟随")],shot.Follow ? 1:0,i=>EditShot(shot with {Follow=i==1}),2);
            Strip([Ui("固定倾角"),Ui("动态倾斜")],shot.DynamicTilt ? 1:0,i=>EditShot(shot with {DynamicTilt=i==1}),2);
            Slider(Ui("水平锚点"),0,100,shot.X,50,v=>shot with {X=v},"%");
            Slider(Ui("垂直锚点"),0,100,shot.Y,50,v=>shot with {Y=v},"%");
        }
        else if (_spatialPage==1)
        {
            panel.Children.Add(Copy(Ui("入场方向"),12,Text,600));
            Strip([Ui("无"),Ui("下方"),Ui("左侧"),Ui("右侧"),Ui("上方")],(int)shot.Entrance,i=>EditShot(shot with {Entrance=(SlideFrom)i}),5);
            Strip([Ui("定格聚焦"),Ui("缓缓推进")],shot.SlowPush?1:0,i=>EditShot(shot with {SlowPush=i==1}),2);
            Strip([Ui("弹簧"),Ui("三次"),Ui("五次"),Ui("线性")],shot.Curve==null?(int)shot.Easing:-1,
                i=>EditShot(shot with {Easing=(LensEasing)i,Curve=null}),4);
            Pair(panel,Ui("二次方"),Ui("自定义曲线"),()=>EditShot(shot with {Curve=SpatialCurve.Quadratic}),
                ()=>EditShot(shot with {Curve=shot.Curve??new SpatialCurve(.65f,0,.35f,1)}));
            if(shot.Curve is { } curve)
            {
                void Axis(string label,float value,int reset,Func<float,SpatialCurve> change)=>
                    Slider(label,0,100,(int)Math.Round(value*100),reset,v=>shot with {Curve=change(v*.01f)},"%");
                Axis(Ui("起点控制柄 X"),curve.X1,65,x=>curve with {X1=x});
                Axis(Ui("起点控制柄 Y"),curve.Y1,0,y=>curve with {Y1=y});
                Axis(Ui("终点控制柄 X"),curve.X2,35,x=>curve with {X2=x});
                Axis(Ui("终点控制柄 Y"),curve.Y2,100,y=>curve with {Y2=y});
            }
            if(!shot.SlowPush) Slider(Ui("进入"),0,Math.Max(3000,shot.EnterMs),shot.EnterMs,600,v=>shot with {EnterMs=v}," ms");
            if(shots.Any(s=>s.Start>=shot.End && s.Start-shot.End<=750))
                panel.Children.Add(Tip(Ui("已无缝衔接下个镜头，使用它的入场曲线。")));
            else Slider(Ui("回落"),0,Math.Max(3000,shot.ExitMs),shot.ExitMs,500,v=>shot with {ExitMs=v}," ms");
            Slider(Ui("运动模糊"),0,100,shot.Shutter,40,v=>shot with {Shutter=v},"%");
            var left = Math.Max(clip.Start,shots.LastOrDefault(s=>s.End<=shot.Start)?.End ?? 0);
            var right = Math.Min(clip.Start+clip.Length,shots.FirstOrDefault(s=>s.Start>=shot.End)?.Start ?? long.MaxValue);
            long delta=right-left;
            if(delta>3000)
            {
                int extent=(int)Math.Max(1,delta/90);
                long Pos(int v)=>left+v*90L;
                Slider(Ui("开始时间"),0,extent,(int)((shot.Start-left)/90),0,v=>shot with {Start=Math.Min(shot.End-1,Pos(v))}," ms");
                Slider(Ui("结束时间"),0,extent,(int)((shot.End-left)/90),extent,v=>shot with {End=Math.Max(shot.Start+1,Pos(v))}," ms");
            }
        }
        else
        {
            Slider(Ui("景深虚化"),0,100,shot.Softness,0,v=>shot with {Softness=v},"%");
            Slider(Ui("暗角"),0,100,shot.Vignette,0,v=>shot with {Vignette=v},"%");
            Slider(Ui("聚光"),0,100,shot.Spotlight,0,v=>shot with {Spotlight=v},"%");
            FinishControls(panel,Edit.Look);
        }
        panel.Children.Add(Line());
        panel.Children.Add(Word(Ui("播放此镜头"),Ui("从运镜起点开始"),()=>{Seek(at+Math.Max(0,shot.Start-clip.Start));Play();},0,"\uE768",fill:Tint));
        panel.Children.Add(Word(Ui("重置参数"),Ui("保留起止时间"),()=>EditShot(new SpatialShot(shot.Start,shot.End)),0,fill:Paper));
        return true;
    }
}
