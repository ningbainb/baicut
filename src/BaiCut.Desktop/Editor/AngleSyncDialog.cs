using BaiCut.Core;
using BaiCut.Media.Windows;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;

namespace BaiCut.Desktop;

internal sealed partial class EditorWindow
{
    // Keep every timestamp in source coordinates until the final placement.
    // Two small, bounded PCM windows, never the complete recording.
    private Task<SyncAudio>? ReadForSync(LayerClip item,long at,CancellationToken token)
    {
        if(!_tracks.TryGetValue(item.MediaId,out var track) || !track.HasAudio)return null;
        int index=Edit.Find(at);
        var cut=Edit.Clips[index];
        var asset=_assets[cut.SourceId];
        if(!asset.HasAudio)return null;
        long first=Math.Max(item.Start,Edit.At(index));
        long stop=Math.Min(item.Start+item.Length,Edit.At(index)+cut.Length);
        long length=Math.Min(stop-first,AngleSync.Window);
        if(length<108000)return null;
        long start=Math.Clamp(at-length/2,first,stop-length);
        return EditorMedia.AlignAudio(asset.Path,cut.Start+start-Edit.At(index),length,
            track.Source,item.Offset+start-item.Start,track.Duration,token);
    }

    private static void PaintSyncWave(Polyline line,float[] data,int first,int length)
    {
        const int columns=148;
        double peak=.002;
        for(int i=Math.Max(first,0);i<Math.Min(data.Length,first+length);i++)peak=Math.Max(peak,data[i]);
        var points=new PointCollection();
        for(int i=0;i<columns;i++)
        {
            float level=0;
            for(int j=Math.Max(0,first+i*length/columns);j<Math.Min(data.Length,first+(i+1)*length/columns);j++)
                level=Math.Max(level,data[j]);
            double x=1+2*i,y=Math.Max(.4,Math.Sqrt(level/peak)*13);
            points.Add(new(x,14-y));points.Add(new(x,14+y));points.Add(new(x,14));
        }
        line.Points=points;
    }

    private async Task SyncDialog(LayerClip item,long requested)
    {
        if(_dialog || !Ready || Working || _take!=null || !Edit.Layers.Contains(item) ||
           !_tracks.TryGetValue(item.MediaId,out var track))return;
        if(_clipLocked){Notify(Ui("请先解锁画面轨。"));return;}
        if(item.Kind!=LayerType.Video && !item.AudioOnly)return;
        var state=Edit;
        long at=Math.Clamp(requested,item.Start,item.Start+item.Length-1);
        bool audio=item.AudioOnly;
        long frame=(long)Math.Round(90000/Math.Clamp(_assets[Edit.Clips[Edit.Find(at)].SourceId].Fps,1,240));
        PausePlayback();
        _dialog=true;
        using var cancel=new CancellationTokenSource();
        try
        {
            var panel=Rail(11,true);panel.Width=380;
            panel.Children.Add(Copy(System.IO.Path.GetFileName(track.Source),12.5,Sub,550));
            var wave=new Canvas{Width=380,Height=84,Background=ColorOf(Well)};
            Polyline Trace(string label,uint color,int y)
            {
                Pin(wave,Copy(label,11,Sub,570),10,y+5);
                Pin(wave,new Border{Width=298,Height=1,Background=ColorOf(Faint)},71,y+14);
                return Pin(wave,new Polyline{Stroke=ColorOf(color),StrokeThickness=1.2,IsHitTestVisible=false},72,y);
            }
            var top=Trace(Ui("主画面"),Blue,9);
            var bottom=Trace(audio?Ui("音轨"):Ui("画中画"),0xD38029,47);
            panel.Children.Add(wave);
            var message=Copy(Ui("读取播放头附近的原声…"),12,Sub);
            message.TextWrapping=TextWrapping.Wrap;
            panel.Children.Add(message);
            var row=Matrix([89,-1,89]);
            var delta=new NumberBox{Minimum=-10000,Maximum=10000,SmallChange=1,LargeChange=10,
                SpinButtonPlacementMode=NumberBoxSpinButtonPlacementMode.Compact,Value=0,Width=178};
            long Advance()=>double.IsFinite(delta.Value)?(long)Math.Round(delta.Value*90):0;
            void AdjustBy(long ticks)=>delta.Value=Math.Clamp((Advance()+ticks)/90d,-10000,10000);
            Put(row,Word(Ui("延后 1 帧"),Ui("按主视频帧率延后"),()=>AdjustBy(-frame),86,fill:Paper));
            Put(row,delta,1);
            Put(row,Word(Ui("提前 1 帧"),Ui("按主视频帧率提前"),()=>AdjustBy(frame),86,fill:Paper),2);
            panel.Children.Add(Copy(Ui("时间差（毫秒）   负数延后，正数提前"),12,Text,600));
            panel.Children.Add(row);
            var local=new CheckBox{Foreground=ColorOf(Text),Content=Ui("只调整对齐点之后的部分   ")+Stamp(at,true),
                IsEnabled=at>=item.Start+EditSession.Minimum && item.Start+item.Length-at>=EditSession.Minimum &&
                    Edit.Layers.Count<2048};
            var preview=Copy("",12,Sub);preview.TextWrapping=TextWrapping.Wrap;
            panel.Children.Add(local);panel.Children.Add(preview);
            var box=new ContentDialog{Title=audio?Ui("音轨同步"):Ui("机位同步"),XamlRoot=_root.XamlRoot,Content=panel,RequestedTheme=_root.RequestedTheme,
                PrimaryButtonText=Ui("应用"),CloseButtonText=Ui("取消"),SecondaryButtonText=Ui("重置"),IsPrimaryButtonEnabled=false};
            SyncAudio? signal=null;
            long? Split()=>local.IsChecked==true?at:null;
            void Display()
            {
                long value=Advance();
                if(signal!=null)PaintSyncWave(bottom,signal.Angle,(int)Math.Round((signal.Nominal+value)/(double)AngleSync.Step),signal.Main.Length);
                var placed=AngleSync.Place(item,value,state.Duration,track.Duration,Split());
                box.IsPrimaryButtonEnabled=placed!=null && value!=0;
                if(placed==null){preview.Text=Ui("对齐后可用素材太短。请减小调整量。");return;}
                long removed=item.Start+item.Length-(Split()??item.Start)-placed.Length;
                preview.Text=(Split()==null?Ui("整段移动"):Ui("此处切开，前段不变"))+"    "+Stamp(placed.Start,true)+" – "+Stamp(placed.Start+placed.Length,true)+
                    (removed>0?Ui("\n超出边界的 ")+Stamp(removed,true)+Ui(" 将被裁去，原文件保留。"):"");
            }
            bool touched=false;
            delta.ValueChanged+=(_,_)=>{touched=true;Display();};
            local.Checked+=(_,_)=>Display();local.Unchecked+=(_,_)=>Display();
            box.SecondaryButtonClick+=(_,args)=>{args.Cancel=true;touched=true;delta.Value=0;Display();};
            async Task Analyze()
            {
                try
                {
                    var reading=ReadForSync(item,at,cancel.Token);
                    if(reading==null){message.Text=Ui("需要两路原声和至少 1.2 秒连续重叠。仍可手动微调。");return;}
                    var data=await reading;
                    if(cancel.IsCancellationRequested)return;
                    signal=data;
                    PaintSyncWave(top,data.Main,0,data.Main.Length);
                    if(data.Match is {} match)
                    {
                        double ms=match.Advance/90d;
                        message.Text=ms==0?Ui("两路声音已对齐。"):UiF($"按原声建议{(ms>0?Ui("提前"):Ui("延后"))} {Math.Abs(ms):0.#} ms    ·    相关度 {match.Score:P0}");
                        if(!touched)delta.Value=ms;
                    }
                    else message.Text=Ui("没有找到唯一的声音对应点，已保留原位置。可按帧微调。");
                    Display();
                }
                catch(OperationCanceledException)when(cancel.IsCancellationRequested){}
                catch(Exception){if(!cancel.IsCancellationRequested)message.Text=Ui("暂时无法读取两路原声。请手动微调。");}
            }
            Display();
            async Task<ContentDialogResult> Present()
            {
#if BAICUT_DIAGNOSTICS
                if(Program.EditorCheck is {} directory && File.Exists(System.IO.Path.Combine(directory,"sync.bench")))
                    return await CheckSyncDialog(box,panel,Analyze,directory);
#endif
                box.Opened+=(_,_)=>_=Analyze();
                return await box.ShowAsync();
            }
            var result=await Present();
            cancel.Cancel();
            if(result!=ContentDialogResult.Primary || !Ready || _clipLocked || Working || !ReferenceEquals(state,Edit))return;
            int index=Edit.Layers.IndexOf(item);
            if(!_session!.AlignLayer(item,Advance(),track.Duration,Split()))return;
            var updated=Edit.Layers[index+(Split()!=null?1:0)];
            _chosenLayer=updated.Id;_tab=Inspector.Layers;
            Changed(Math.Clamp(at,updated.Start,updated.Start+updated.Length-1));
            Notify(Ui("已调整同步。按空格检查，Ctrl+Z 撤销。"));
        }
        catch(Exception ex){Notify(Ui("同步未完成。")+ex.Message);}
        finally{cancel.Cancel();_dialog=false;}
    }
}
