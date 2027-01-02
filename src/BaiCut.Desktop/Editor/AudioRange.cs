using BaiCut.Core;
using BaiCut.Media.Windows;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using Windows.Media.Core;
using Windows.Media.Playback;
using Windows.Storage;

namespace BaiCut.Desktop;

internal sealed partial class EditorWindow
{
    private async Task AudioRangeAsync(string source)
    {
        if(!Ready || _dialog) return;
        var entry=_tracks.FirstOrDefault(kv=>kv.Value.HasAudio &&
            StringComparer.OrdinalIgnoreCase.Equals(kv.Value.Source,source));
        if(entry.Value==null)return;
        long duration=entry.Value.Duration, start=Math.Clamp(_position,0,Edit.Duration-1);
        long minimum=Math.Min(duration,3000);
        if(duration<1 || Edit.Duration-start<minimum) { Notify(Ui("请将播放头移到音频起点。"));return; }
        PausePlayback();
        InteractionAudio.StopAudition();
        _dialog=true;
        using var stop=new CancellationTokenSource();
        var timer=DispatcherQueue.CreateTimer();
        timer.Interval=TimeSpan.FromMilliseconds(32);
        try
        {
            var session=_session;
            using var file=MediaSource.CreateFromStorageFile(await StorageFile.GetFileFromPathAsync(source));
            using var player=new MediaPlayer { AutoPlay=false,Volume=.7 };
            player.CommandManager.IsEnabled=false;
            player.Source=file;
            var body=Rail(12,true); body.Width=424;
            body.Children.Add(Copy(System.IO.Path.GetFileName(source),13,Text,620));
            var wave=new Canvas { Width=424,Height=92,Background=ColorOf(Well) };
            var region=Pin(wave,Tile(Tint,6),0,0);
            region.Height=92; region.IsHitTestVisible=false;
            var line=Pin(wave,new Polyline {Stroke=ColorOf(Blue,184),StrokeThickness=1.4,IsHitTestVisible=false},0,0);
            var cursor=Pin(wave,new Border{Width=1.5,Height=82,Background=ColorOf(Text),IsHitTestVisible=false},0,5);
            Border Grip()
            {
                var grip=Pin(wave,Tile(Blue,4),0,0);
                grip.Width=9; grip.Height=92; grip.IsHitTestVisible=false;
                var stripe=Tile(White,1);stripe.Width=2;stripe.Height=16;grip.Child=stripe;
                return grip;
            }
            var head=Grip(); var tail=Grip();
            long a=0,b=Math.Min(duration,Edit.Duration-start),now=0;
            double XPos(long t)=>4+416d*t/duration;
            var time=Copy("",11.5,Sub,550);
            var seek=Copy("",11.5,Text,620);
            var actions=Matrix([94,10,-1,90]);
            Button play=null!;
            play=Word(Ui("试听"),Ui("播放或暂停所选音频"),Toggle,94,fill:Tint);
            Put(actions,play);Put(actions,seek,2);
            Put(actions,Word(Ui("重新选择"),Ui("从音频开头重新选段"),()=>{ Pause(); a=0;b=Math.Min(duration,Edit.Duration-start);Set(0); },90,fill:Well),3);
            body.Children.Add(wave);body.Children.Add(time);body.Children.Add(actions);
            body.Children.Add(Tip(Ui("拖动两端选段，点击波形定位。试听暂停后可从原处继续。选段将加入播放头所在位置。")));
            var dialog=new ContentDialog {Title=Ui("音频选段"),XamlRoot=_root.XamlRoot,Content=body,
                PrimaryButtonText=Ui("加入时间线"),CloseButtonText=Ui("取消")};
            void Display()
            {
                Canvas.SetLeft(head,XPos(a)-4); Canvas.SetLeft(tail,XPos(b)-5);
                Canvas.SetLeft(region,XPos(a)); region.Width=Math.Max(1,XPos(b)-XPos(a));
                Canvas.SetLeft(cursor,XPos(now));
                time.Text=UiF($"{Stamp(a,true)}   –   {Stamp(b,true)}        选中 {Stamp(b-a,true)}");
                seek.Text=Stamp(now,true)+"  /  "+Stamp(duration,true);
            }
            void Set(long ticks)
            {
                now=Math.Clamp(ticks,a,b);
                player.PlaybackSession.Position=EditSession.Time(now);
                Display();
            }
            void Pause()
            {
                timer.Stop(); player.Pause();
                play.Content=Copy(Ui("试听"),12.5,Blue,580);
            }
            void Toggle()
            {
                if(timer.IsRunning) { Pause(); return; }
                if(now<a || now>=b-900) Set(a);
                player.Play();timer.Start();play.Content=Copy(Ui("暂停"),12.5,Blue,580);
            }
            timer.Tick+=(_,_)=>{
                now=Math.Clamp(EditSession.Ticks(player.PlaybackSession.Position),a,b);
                if(now>=b-900) { Pause(); Set(a); } else Display();
            };
            player.MediaEnded+=(_,_)=>DispatcherQueue.TryEnqueue(()=>{if(!stop.IsCancellationRequested){Pause();Set(a);}});
            uint? pointer=null;
            int edge=0;
            void Drag(double x)
            {
                long t=(long)Math.Round(Math.Clamp((x-4)/416,0,1)*duration);
                long room=Edit.Duration-start;
                if(edge==-1)
                {
                    a=Math.Clamp(t,0,b-minimum);
                    now=a;
                }
                else if(edge==1)
                {
                    b=Math.Clamp(t,a+minimum,duration); now=b;
                }
                else now=Math.Clamp(t,a,b);
                dialog.IsPrimaryButtonEnabled=b-a<=room;
                dialog.PrimaryButtonText=b-a<=room ? Ui("加入时间线") : Ui("选段超过剩余时长");
                Display();
            }
            wave.PointerPressed+=(_,e)=>{
                var p=e.GetCurrentPoint(wave);
                if(!p.Properties.IsLeftButtonPressed || pointer!=null || !wave.CapturePointer(e.Pointer))return;
                Pause();
                pointer=e.Pointer.PointerId;
                edge=Math.Abs(p.Position.X-XPos(a))<=10 ? -1 : Math.Abs(p.Position.X-XPos(b))<=10 ? 1 : 0;
                Drag(p.Position.X); e.Handled=true;
            };
            wave.PointerMoved+=(_,e)=>{
                if(pointer!=e.Pointer.PointerId)return;
                var p=e.GetCurrentPoint(wave);
                if(!p.Properties.IsLeftButtonPressed) { wave.ReleasePointerCapture(e.Pointer); return; }
                Drag(p.Position.X); e.Handled=true;
            };
            wave.PointerReleased+=(_,e)=>{
                if(pointer!=e.Pointer.PointerId)return;
                pointer=null;wave.ReleasePointerCapture(e.Pointer);
                Set(edge==1 ? a : now);
                e.Handled=true;
            };
            wave.PointerCaptureLost+=(_,_)=>pointer=null;
            async Task LoadPeaks()
            {
                try
                {
                    if(!_peaks.TryGetValue(entry.Key,out var peaks))
                    {
                        peaks=await SpeechReader.Peaks(source,stop.Token);
                        if(stop.IsCancellationRequested)return;
                        _peaks[entry.Key]=peaks;
                    }
                    if(peaks.Length==0)return;
                    var points=new PointCollection();
                    for(int i=0;i<166;i++)
                    {
                        int lo=i*peaks.Length/166,hi=Math.Min(peaks.Length,Math.Max(lo+1,(i+1)*peaks.Length/166));
                        double amp=0;
                        for(int n=lo;n<hi;n++) amp=Math.Max(amp,peaks[n]);
                        double h=Math.Clamp(Math.Sqrt(amp)*40,1,40);
                        points.Add(new(6+2.5*i,46-h));points.Add(new(6+2.5*i,46+h));
                    }
                    line.Points=points;
                }
                catch (Exception) { if(!stop.IsCancellationRequested) time.Text=Ui("无法读取波形，仍可选段。"); }
            }
            Display(); _=LoadPeaks();
            var result=await dialog.ShowAsync();
            stop.Cancel();Pause();
            if(result!=ContentDialogResult.Primary || !Ready || _session!=session || b-a>Edit.Duration-start)return;
            var layer=new LayerClip(Guid.NewGuid(),entry.Value.Kind,start,b-a,a,.75){SharedSource=entry.Key,KeepTime=entry.Value.Kind==LayerType.Audio&&start==0&&b-a==Edit.Duration};
            if(_session!.SetLayer(layer)){_chosenLayer=layer.Id;_tab=Inspector.Layers;Changed(start);}
        }
        catch(Exception ex){Notify(Ui("无法添加音频。")+ex.Message);}
        finally {stop.Cancel();timer.Stop();_dialog=false;}
    }
}
