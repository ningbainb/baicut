using BaiCut.Core;
using BaiCut.Media.Windows;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace BaiCut.Desktop;

internal sealed partial class EditorWindow
{
    private async Task InspectLongFrames()
    {
        if(!Ready || Working || _dialog || _take!=null)return;
        var state=Edit;
        int i=state.Find(Math.Clamp(_position,0,state.Duration-1));
        var anchor=state.Clips[i];
        long offset=state.At(i)-anchor.Start;
        bool Adjacent(int n)=>state.Clips[n].SourceId==anchor.SourceId && state.At(n)-state.Clips[n].Start==offset;
        int first=i,last=i;
        while(first>0 && Adjacent(first-1))first--;
        while(last+1<state.Clips.Count && Adjacent(last+1))last++;
        long from=state.At(first),until=state.At(last)+state.Clips[last].Length;
        var path=_assets[anchor.SourceId].Path;
        PausePlayback();
        _dialog=true;
        try
        {
            var result=await EditorMedia.LongFrames(path,from-offset,until-offset);
            if(!Ready || !ReferenceEquals(state,Edit))return;
            var panel=Rail(8,true);panel.Width=352;
            var box=new ContentDialog{Title=Ui("检查长帧"),Content=panel,CloseButtonText=Ui("关闭"),
                RequestedTheme=_root.RequestedTheme,XamlRoot=_root.XamlRoot};
            panel.Children.Add(Copy(UiF($"主视频   {Stamp(from,true)} – {Stamp(until,true)}"),12,Sub));
            panel.Children.Add(Copy(UiF($"超过 50 ms 的间隔    {result.Count:N0} 处"),14,Text,620));
            TimeSpan90? selected=null;
            foreach(var gap in result.Worst)
            {
                var position=new TimeSpan90(gap.Start+offset,gap.End+offset);
                var row=Matrix([-1,105,64]);
                var stamp=Stamp(position.Start,true);
                var duration=$"{gap.Length/90d:0.0} ms";
                Put(row,Copy(stamp,13,Text,580));
                Put(row,Copy(duration,13,gap.Length>=9000?0xBC6117u:Sub,570),1);
                Put(row,Word(Ui("定位"),Ui("查看 ")+stamp+Ui(" 附近的 ")+duration+Ui(" 长帧"),()=>
                {
                    selected=position;
                    box.Hide();
                },62,height:30,fill:Tint),2);
                panel.Children.Add(row);
            }
            if(result.Count>0)panel.Children.Add(Tip(Ui("按时长列出最多 8 处。定位将设置前后各一秒的临时入出点，Ctrl+L 可循环。")));
            panel.Children.Add(Tip(Ui("静止画面也可能产生长间隔。请回看后判断，原片和剪辑内容不会改变。")));
#if BAICUT_DIAGNOSTICS
            if(Program.Inspect is {} folder && File.Exists(Path.Combine(folder,"gaps.bench")))
            {
                var open=box.ShowAsync();
                try
                {
                    await Task.Delay(380);
                    panel.Background=ColorOf(Paper);
                    panel.UpdateLayout();
                    await Inspection.SaveAsync(panel,folder,"gaps");
                    var gap=result.Worst.Single();
                    if(gap!=new TimeSpan90(135000,157500))throw new InvalidDataException("Unexpected presentation times");
                    selected=gap;
                }
                finally{box.Hide();await open;}
            }
            else
#endif
                await box.ShowAsync();
            if(selected is {} hit && Ready && ReferenceEquals(state,Edit))
                FocusInterval(Math.Max(from,hit.Start-90000),Math.Min(until,hit.End+90000));
        }
        catch(Exception e) when(e is IOException or UnauthorizedAccessException)
        {Notify(Ui("暂时读不到原片，请检查文件位置和权限。"));}
        catch(Exception){Notify(Ui("此片段没有可识别的 MP4 帧时间表，未改变入出点。"));}
        finally{_dialog=false;}
    }
}
