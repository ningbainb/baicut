using BaiCut.Core;
using Microsoft.UI.Xaml.Controls;

namespace BaiCut.Desktop;

internal sealed partial class EditorWindow
{
    private static string[] ZoomNames => UiOptions<string[]>(static () => [Ui("定格聚焦"),Ui("缓缓推进"),Ui("缓缓拉远")]);
    private void ZoomControls(StackPanel panel,EditClip clip)
    {
        var moves=clip.Pointer?.Moves??[];
        long at=Edit.At(_session!.Selected),last=clip.Start+clip.Length;
        long Tick()=>clip.Start+Math.Clamp(_position-at,0,clip.Length);
        bool CanChange()
        {
            if(!Ready || _session!.Selection!=clip || _dialog)return false;
            if(_clipLocked){Notify(Ui("请先解锁画面轨。"));return false;}
            return true;
        }
        void Add(ZoomPace pace)
        {
            if(!CanChange())return;
            long start=Tick(),end=Math.Min(last,start+180000);
            foreach(var m in moves)if(m.Start>start)end=Math.Min(end,m.Start);
            // Snap the authored hold to the next 3D entrance, leaving the
            // movement's return editable if the neighbour is moved later.
            foreach(var tilt in clip.Spatial??[])
                if(tilt.Start>start && tilt.Start<=end+45000)end=Math.Min(last,tilt.Start);
            long offset=at-clip.Start;
            if(end-start<1500 || !_session!.AddZoom(new(start+offset,end+offset,_focusX,_focusY,_mag,
                Pace:pace,ExitMs:pace==ZoomPace.PullBack?0:450)))
            {Notify(Ui("请在缩放区间之外放置播放头。"));return;}
            Changed(start+offset+Math.Min(56000,(end-start)/2));
        }
        var row=Matrix([-1,3,-1,3,-1]);
        foreach(var pace in Enum.GetValues<ZoomPace>())
            Put(row,Word(ZoomNames[(int)pace],Ui("以蓝框为目标添加缩放"),()=>Add(pace),0,fill:Tint),2*(int)pace);
        panel.Children.Add(row);
        panel.Children.Add(Tip(Ui("从播放头起新增可编辑缩放。相邻 3D 镜头会直接衔接。手动区间优先，移除全部后恢复原来的跟随模式。")));
        foreach(var move in moves.Where(m=>m.End>clip.Start && m.Start<last))
        {
            long a=Math.Max(move.Start,clip.Start), b=Math.Min(move.End,last);
            bool active=a<=Tick() && Tick()<b;
            panel.Children.Add(Word(ZoomNames[(int)move.Pace]+"   "+Stamp(at+a-clip.Start,true)+"   ·   "+move.Percent+"%",Ui("选择此镜头"),()=>
            {
                _mag=move.Percent; _focusX=move.X; _focusY=move.Y;
                Seek(at+a-clip.Start+Math.Min((b-a)/2,54000)); DrawInspector();
            },0,fill:active?Tint:Paper));
            if(!active)continue;
            void Set(ZoomMove? next)
            {
                if(!CanChange())return;
                var list=moves.Where(x=>x!=move).ToList();
                if(next!=null)
                {
                    if(next.End<=next.Start || list.Any(m=>m.End>next.Start && m.Start<next.End))
                    {Notify(Ui("缩放区间不能重叠。"));return;}
                    list.Add(next);
                }
                var style=clip.Pointer!;
                PointerLook? result=list.Count==0 && _assets[clip.SourceId].Pointer==null?null:
                    style with {Moves=list.Count==0?null:list.OrderBy(m=>m.Start).ToArray()};
                if(_session!.SetPointerLook(result))Changed(_position);
            }
            Pair(panel,Ui("应用蓝框"),Ui("移除缩放"),()=>Set(move with {Percent=_mag,X=_focusX,Y=_focusY,Follow=false}),()=>Set(null));
            Pair(panel,Ui("从播放头开始"),Ui("到播放头结束"),()=>Set(move with {Start=Tick()}),()=>Set(move with {End=Tick()}));
            if(move.Pace==ZoomPace.Hold)
            {
                panel.Children.Add(Copy(Ui("进入"),12,Sub,550));
                Adjust(panel,0,Math.Max(3000,move.EnterMs),move.EnterMs,"ms",v=>Set(move with {EnterMs=v}));
            }
            if(move.Pace!=ZoomPace.PullBack)
            {
                panel.Children.Add(Copy(Ui("回落"),12,Sub,550));
                Adjust(panel,0,Math.Max(3000,move.ExitMs),move.ExitMs,"ms",v=>Set(move with {ExitMs=v}));
            }
        }
        if(moves.Length>0)
            panel.Children.Add(Word(Ui("清除本段手动缩放"),Ui("恢复原有运镜"),()=>
            {
                if(CanChange() && _session!.SetPointerLook(_assets[clip.SourceId].Pointer==null ? null:clip.Pointer! with {Moves=null}))
                    Changed(_position);
            },0,fill:Paper));
    }
}
