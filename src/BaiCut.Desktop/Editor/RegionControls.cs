using System.Numerics;
using BaiCut.Core;
using BaiCut.Media.Windows;
using Microsoft.UI.Xaml.Controls;

namespace BaiCut.Desktop;

internal sealed partial class EditorWindow
{
    private ScreenRegion? _pickedRegion;
    private static string RegionName(RegionKind kind) => kind switch
    {
        RegionKind.Blur=>Ui("局部柔化"), RegionKind.Cover=>Ui("纯黑遮挡"), _=>Ui("聚光")
    };

    // Keep the selection anchored to source pixels when the camera moves.
    // Enclose all four inverse-projected corners, even on a tilted screen.
    private ScreenRegion RegionBox(EditClip clip,ScreenRegion region,bool toSource)
    {
        long at=Edit.At(_session!.Selected);
        long local=Math.Clamp(_position-at,0,clip.Length-1), tick=clip.Start+local;
        var run=EditorMedia.RunAt(Edit,at+local);
        var follow=EditorMedia.LensFor(Edit,_assets,run);
        var pose=follow?.At(tick-run.Start,clip.Spatial);
        var focus=pose is {Visible:true} f ? new Vector2((float)f.CursorX,(float)f.CursorY) : new Vector2(.5f);
        var asset=_assets[clip.SourceId];
        var plane=SpatialShot.Sample(clip.Spatial,tick,(float)asset.Width/asset.Height,focus,follow)?.Plane;
        var look=Edit.Look.ForClip(clip);
        var span=new Vector2((float)(1-look.CropLeft-look.CropRight),(float)(1-look.CropTop-look.CropBottom));
        var origin=new Vector2((float)look.CropLeft,(float)look.CropTop)+
            span*new Vector2((float)(pose?.Left??0),(float)(pose?.Top??0));
        span/=(float)(pose?.Scale??1);
        double w=toSource ? _blurWidth*.01:region.Width, h=toSource ? _blurHeight*.01:region.Height;
        double x=toSource ? Math.Clamp(_focusX-w/2,0,1-w):region.X;
        double y=toSource ? Math.Clamp(_focusY-h/2,0,1-h):region.Y;
        var lo=Vector2.One;
        var hi=Vector2.Zero;
        for(int i=0;i<4;i++)
        {
            var v=new Vector2((float)(x+(i&1)*w),(float)(y+(i>>1)*h));
            if(toSource) v=origin+(plane?.Unproject(v)??v)*span;
            else { v=(v-origin)/span; v=plane?.Project(v)??v; }
            v=Vector2.Clamp(v,Vector2.Zero,Vector2.One);
            lo=Vector2.Min(lo,v); hi=Vector2.Max(hi,v);
        }
        return region with {X=lo.X,Y=lo.Y,Width=hi.X-lo.X,Height=hi.Y-lo.Y};
    }

    private void RecallRegion(EditClip clip,ScreenRegion region)
    {
        _pickedRegion=region;
        var view=RegionBox(clip,region,false);
        if(view.Width<=0 || view.Height<=0)return;
        _focusX=view.X+view.Width/2; _focusY=view.Y+view.Height/2;
        _blurWidth=Math.Clamp((int)Math.Ceiling(view.Width*100-1e-5),3,100);
        _blurHeight=Math.Clamp((int)Math.Ceiling(view.Height*100-1e-5),3,100);
    }

    private void RegionControls(StackPanel panel,EditClip clip)
    {
        var items=clip.Regions ?? [];
        long first=clip.Start, last=first+clip.Length, at=Edit.At(_session!.Selected);
        long Cursor()=>first+Math.Clamp(_position-at,0,clip.Length);
        int index=Array.FindIndex(items,r=>ReferenceEquals(r,_pickedRegion) && r.Start<last && r.End>first);
        void Commit(ScreenRegion? next,bool add=false)
        {
            if(!Ready || _session!.Selection!=clip || _opening || _dialog) return;
            if(_clipLocked){Notify(Ui("请先解锁画面轨。"));return;}
            if(add && items.Length>=1024){Notify(Ui("该片段的局部效果已达上限。"));return;}
            if(next!=null && (next.Start>=next.End || next.Width<=0 || next.Height<=0 ||
                next.Start>=last || next.End<=first)){Notify(Ui("请检查蓝框位置和起止时间。"));return;}
            var list=items.ToList();
            if(add) list.Add(next!);
            else if(next==null) list.RemoveAt(index);
            else list[index]=next;
            if(!_session.SetRegions(list.OrderBy(r=>r.Start).ToArray()))return;
            _pickedRegion=next;
            Changed(_position);
        }
        void New(RegionKind kind)
        {
            if(_position<at || _position>=at+clip.Length){Notify(Ui("先将播放头移到当前片段内。"));return;}
            var seed=new ScreenRegion(first,last,0,0,1,1,kind,Radius:kind==RegionKind.Cover ? 0:.08);
            Commit(RegionBox(clip,seed,true),true);
        }
        var choices=Matrix([-1,4,-1,4,-1]);
        int col=0;
        foreach(var kind in new[]{RegionKind.Spotlight,RegionKind.Blur,RegionKind.Cover})
        {
            Put(choices,Word(RegionName(kind),Ui("在蓝框内添加")+RegionName(kind),()=>New(kind),0,fill:Tint),col);
            col+=2;
        }
        panel.Children.Add(choices);
        panel.Children.Add(Tip(Ui("蓝框定位后添加效果，默认覆盖整段。敏感内容请用纯黑遮挡。工程仍含原片。")));
        if(!ClipRenderer.Available) panel.Children.Add(Tip(Ui("离线变速和旋转需要 FFmpeg。可直接用鼠标跟随面板调整缩放。")));
        if(items.Length==0)return;
        panel.Children.Add(Line());
        void Pick(ScreenRegion item)
        {
            if(Cursor()<item.Start || Cursor()>=item.End)
                Seek(at+Math.Max(first,item.Start)-first);
            RecallRegion(clip,item);
            DrawInspector();
        }
        if(index>=0)
        {
            var active=items[index];
            panel.Children.Add(Copy(RegionName(active.Kind)+"   ·   "+Stamp(at+Math.Max(0,active.Start-first),true)+
                " – "+Stamp(at+Math.Min(clip.Length,active.End-first),true),12,Text,600));
            Pair(panel,Ui("从播放头开始"),Ui("到播放头结束"),()=>Commit(active with {Start=Cursor()}),()=>Commit(active with {End=Cursor()}));
            Pair(panel,Ui("应用蓝框"),Ui("恢复全段"),()=>Commit(RegionBox(clip,active,true)),()=>Commit(active with {Start=first,End=last}));
            if(active.Kind!=RegionKind.Cover)
            {
                bool blur=active.Kind==RegionKind.Blur;
                panel.Children.Add(Copy(blur ? Ui("柔化强度"):Ui("周边压暗"),12,Text,600));
                Adjust(panel,0,100,(int)Math.Round(100*(blur ? active.Intensity:active.Dim)),"%",
                    n=>Commit(blur ? active with {Intensity=n*.01}:active with {Dim=n*.01}));
                panel.Children.Add(Copy(Ui("圆角"),12,Text,600));
                Adjust(panel,0,50,(int)Math.Round(100*active.Radius),"%",n=>Commit(active with {Radius=n*.01}));
                var modes=Matrix([-1,-1,-1]);
                string[] labels=[Ui("无过渡"),Ui("线性"),Ui("平滑")];
                foreach(var mode in Enum.GetValues<RegionTransition>())
                    Put(modes,Word(labels[(int)mode],Ui("切换过渡"),()=>Commit(active with {Transition=mode}),0,
                        fill:mode==active.Transition ? Tint:Paper),(int)mode);
                panel.Children.Add(modes);
                if(active.Transition!=RegionTransition.None)
                {
                    panel.Children.Add(Copy(Ui("入场 / 退场"),12,Text,600));
                    Adjust(panel,0,Math.Max(2000,active.InMs),active.InMs,"ms",n=>Commit(active with {InMs=n}));
                    Adjust(panel,0,Math.Max(2000,active.OutMs),active.OutMs,"ms",n=>Commit(active with {OutMs=n}));
                }
            }
            panel.Children.Add(Word(Ui("移除此效果"),Ui("从所选片段移除"),()=>Commit(null),0,fill:Paper));
        }
        foreach(var item in items.Where(r=>r.Start<last && r.End>first))
            panel.Children.Add(Word(RegionName(item.Kind)+"    "+Stamp(at+Math.Max(0,item.Start-first),true),
                Ui("选择并定位"),()=>Pick(item),0,fill:ReferenceEquals(item,_pickedRegion)?Tint:Paper));
    }
}
