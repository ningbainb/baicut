using BaiCut.Core;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace BaiCut.Desktop;

internal sealed partial class EditorWindow
{
    private sealed record ShelfRow(long Start,long Length,string Name,string Glyph,int Part=-1,
        Guid? Layer=null,ScreenRegion? Region=null,SpatialShot? Camera=null);
    private EditSnapshot? _shelfEdit;
    private Inspector? _indexedSide;
    private Action? _refreshShelfRows;

    private void InspectRow(ShelfRow row)
    {
        if(!Ready || !ReferenceEquals(Edit,_shelfEdit))return;
        PausePlayback();
        _rangeAnchor=null;
        _chosenLayer=row.Layer;
        long point=row.Start;
        if(row.Camera!=null || row.Region!=null) point+=Math.Min(62000,row.Length/2);
        if(row.Part>=0)_session!.Select(row.Part);
        Seek(Math.Min(point,Edit.Duration-1));
        Inspector dest=Inspector.Titles;
        if(row.Layer!=null)
            dest=Edit.Layers.First(s=>s.Id==row.Layer).Card!=null ? Inspector.Motion:Inspector.Layers;
        else if(row.Region!=null || row.Camera!=null)
        {
            _editSpatial=row.Camera!=null;
            _maskMode=row.Region!=null;
            if(row.Region!=null)RecallRegion(_session!.Selection,row.Region);
            dest=Inspector.Effects;
        }
        SwitchTab(dest); FollowCursor(true);
    }

    // DogSC EditorClipShelf is derived from committed edits, not the running
    // transport. Virtualize the rows below the tools within the same scroller.
    private void BuildShelfRows(ScrollViewer scroll,StackPanel column,Inspector side)
    {
        var state=Edit;
        bool audio=side==Inspector.Soundtrack;
        List<ShelfRow> entries=[];
        if(!audio)
        {
            for(int i=0;i<state.Clips.Count;i++)
            {
                var part=state.Clips[i];
                long at=state.At(i);
                if(part.Caption is { } title)entries.Add(new(at,part.Length,title.Value,"\uE8D2",i));
                if(part.Regions!=null)
                    foreach(var r in part.Regions)
                    {
                        long lo=Math.Max(part.Start,r.Start),hi=Math.Min(part.Start+part.Length,r.End);
                        if(hi>lo)entries.Add(new(at+lo-part.Start,hi-lo,RegionName(r.Kind),
                            r.Kind==RegionKind.Spotlight?"\uE7B3":"\uE72E",i,Region:r));
                    }
                if(part.Spatial!=null)
                    foreach(var shot in part.Spatial)
                    {
                        long lo=Math.Max(part.Start,shot.Start),hi=Math.Min(part.Start+part.Length,shot.End);
                        if(hi>lo)entries.Add(new(at+lo-part.Start,hi-lo,shot.SlowPush?Ui("3D · 缓缓推进"):Ui("屏幕 3D"),"\uE809",i,Camera:shot));
                    }
            }
        }
        foreach(var layer in state.Layers)
        {
            if(layer.AudioOnly!=audio)continue;
            var name=layer.Card?.Title ?? (_tracks.TryGetValue(layer.MediaId,out var track) ? Path.GetFileName(track.Source):Ui("媒体"));
            string glyph=audio ? (layer.Volume<=0?"\uE74F":"\uE8D6") :
                layer.Card!=null?"\uE945":layer.Kind==LayerType.Photo?"\uEB9F":"\uE714";
            entries.Add(new(layer.Start,layer.Length,name,glyph,Layer:layer.Id));
        }
        if(entries.Count==0)return;
        entries.Sort((a,b)=>a.Start.CompareTo(b.Start));
        _indexedSide=side; _shelfEdit=state;
        column.Children.Add(Line());
        var header=Matrix([-1,0]);
        Put(header,Copy(audio?Ui("时间线上的音频"):Ui("时间线"),11.5,Sub,550));
        Put(header,Copy(entries.Count.ToString(),11.5,Sub,550),1);
        column.Children.Add(header);
        const int step=51;
        var rows=new Canvas{Height=entries.Count*step,HorizontalAlignment=HorizontalAlignment.Stretch};
        column.Children.Add(rows);
        int first=-1,last=-1;
        double priorWidth=-1;
        void Draw(bool force)
        {
            if(!ReferenceEquals(_shelfEdit,state) || !rows.IsLoaded || rows.ActualWidth<20 || _closed)return;
            var origin=rows.TransformToVisual(column).TransformPoint(new Windows.Foundation.Point()).Y;
            double top=scroll.VerticalOffset-origin;
            int start=Math.Max(0,(int)Math.Floor(top/step)-3);
            int end=Math.Min(entries.Count,(int)Math.Ceiling((top+scroll.ViewportHeight)/step)+3);
            if(!force && start==first && end==last && priorWidth==rows.ActualWidth)return;
            first=start; last=end; priorWidth=rows.ActualWidth;
            rows.Children.Clear();
            for(int i=start;i<end;i++)
            {
                var item=entries[i];
                bool selected=item.Layer!=null ? _chosenLayer==item.Layer :
                    item.Part==_session!.Selected && (item.Region!=null ? _tab==Inspector.Effects && _maskMode &&
                        ReferenceEquals(item.Region,_pickedRegion) : item.Camera!=null ?
                        _tab==Inspector.Effects && _editSpatial && item.Start<=_position &&
                        _position<item.Start+item.Length : _tab==Inspector.Titles);
                var face=Matrix([32,8,-1]);
                face.Margin=new Thickness(7,0,7,0);
                var icon=Put(face,Tile(selected?White:Well,8));
                icon.Width=icon.Height=32; icon.Child=Symbol(item.Glyph,15,selected?Blue:Sub);
                var labels=Put(face,Rail(2,true),2);
                labels.VerticalAlignment=VerticalAlignment.Center;
                labels.Children.Add(Copy(item.Name,12,selected?Blue:Text,560));
                var time=Copy(Stamp(item.Start,true)+"    "+(item.Length/90000d).ToString("0.0")+"s",10.5,Sub,500);
                time.FontFamily=new FontFamily("Consolas"); labels.Children.Add(time);
                var key=ActionKey(face,item.Name,()=>InspectRow(item),rows.ActualWidth,48,selected?Tint:null,10);
                key.HorizontalContentAlignment=HorizontalAlignment.Stretch;
                Pin(rows,key,0,i*step);
            }
        }
        rows.Loaded+=(_,_)=>Draw(false);
        rows.SizeChanged+=(_,_)=>Draw(false);
        scroll.SizeChanged+=(_,_)=>Draw(false);
        scroll.ViewChanged+=(_,_)=>Draw(false);
        _refreshShelfRows=()=>Draw(true);
    }
}
