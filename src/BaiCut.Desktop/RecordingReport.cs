using BaiCut.Core;
using BaiCut.Media.Windows;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Windows.ApplicationModel.DataTransfer;

namespace BaiCut.Desktop;

internal sealed partial class RecorderWindow
{
    // Retain only summary numbers while this bar is running. No file paths,
    // window names, pointer data, audio, frame pixels or per-frame history.
    private sealed record TakeMetrics(string Format,string Adapter,(string Key,string Value)[] Rows,string Details);
    private TakeMetrics? _metrics;
    private FeedbackContext? _lastTakeContext;
    private void OpenRecorderFeedback()
    {
        if(_session!=null)return;
        Dismiss();
        UpdateWindow.Feedback(this,Dark,UpdateBlock,_lastTakeContext??new("record"));
    }

    private static FeedbackContext CaptureSummary(RecordedClip clip)
    {
        var duration=clip.Duration.TotalMilliseconds;
        return new("record",new()
        {
            ["width"]=clip.Size.Width.ToString(),["height"]=clip.Size.Height.ToString(),
            ["codec"]=clip.Encoding.Label.Replace(".","",StringComparison.Ordinal),
            ["actualFps"]=((int)Math.Round(clip.Submitted*1000/Math.Max(duration,1))).ToString(),
            ["gapMs"]=((long)Math.Max(0,Math.Round(clip.MaxSourceGapMs))).ToString(),
            ["drops"]=clip.Dropped.ToString(),["durationMs"]=((long)Math.Max(0,duration)).ToString()
        },clip.Adapter);
    }

    private static TakeMetrics DescribeTake(RecordedClip clip)
    {
        static string Clock(long ticks)
        {
            var t=TimeSpan.FromTicks(Math.Max(0,ticks));
            return $"{(int)t.TotalHours:00}:{t.Minutes:00}:{t.Seconds:00}.{t.Milliseconds:000}";
        }
        string format=$"{clip.Size.Width} × {clip.Size.Height}   ·   {clip.Encoding.Label}   ·   {Clock(clip.Duration.Ticks)}";
        var fps=clip.Submitted/Math.Max(.001,clip.Duration.TotalSeconds);
        string start=clip.LongInterval is {} gap?Clock(gap.EndPts-gap.Interval):Ui("无超过 50 ms 的间隔");
        (string Key,string Value)[] rows=[
            (Ui("提交与平均帧率"),UiF($"{clip.Submitted:N0} 帧   ·   {fps:0.00} fps")),
            (Ui("节奏跳过 / 丢弃"),UiF($"{clip.Skipped:N0} / {clip.Dropped:N0} 帧")),
            (Ui("最长源间隔"),$"{clip.MaxSourceGapMs:0.00} ms"),
            (Ui("超过 50 ms"),UiF($"{clip.SourceGaps:N0} 次")),
            (Ui("长间隔起点"),start),
            (Ui("最长到达间隔"),$"{clip.MaxArrivalGapMs:0.00} ms"),
            (Ui("转换 / 提交峰值"),$"{clip.MaxConvertMs:0.00} / {clip.MaxWriteMs:0.00} ms"),
            (Ui("排队峰值"),UiF($"{clip.MaxBuffered:N0} 帧"))];
        string extra=UiF($"接收 {clip.Received} 帧，池 / 队列 / 遮罩丢弃 {clip.PoolDrops} / {clip.QueueDrops} / {clip.MaskDrops} 帧");
        if(clip.LongInterval is {} point)
            extra+=UiF($"\n最长源间隔结束时，交付延迟 {point.DelayMs:0.00} ms，等待锁 {point.LockWaitMs:0.00} ms，队列 {point.QueueDepth} 帧");
        return new(format,clip.Adapter,rows,extra);
    }

    private void ShowReport()
    {
        if(_metrics==null || Phase is not (RecorderPhase.Idle or RecorderPhase.Review))return;
        _toast=null;_sheet=Sheet.Report;Render(false);
    }

    private Canvas ReportCard(TakeMetrics data)
    {
        var card=Row(358,434);
        TitleRow(card,Ui("录制报告"),()=>
        {
            _sheet=Phase==RecorderPhase.Review?Sheet.None:Sheet.Settings;
            Render(false);
        });
        Place(card,TextSlot(data.Format,316,23,12.5,TextInk,600),20,52);
        Place(card,TextSlot(data.Adapter,316,20,11.5,Secondary),20,76);
        Divider(card,105);
        int y=111;
        foreach(var (name,value) in data.Rows)
        {
            Place(card,TextSlot(name,130,27,12,Secondary),20,y);
            Place(card,TextSlot(value,182,27,12.5,TextInk,580,HorizontalAlignment.Right),156,y);
            y+=27;
        }
        Divider(card,y+4);
        Place(card,TextSlot(Ui("静止画面也可能产生长间隔。"),318,20,11.5,Secondary),20,y+11);
        Place(card,TextSlot(Ui("可到剪辑台「标记 → 检查长帧」定位回看。"),318,20,11.5,Secondary),20,y+31);
        var label=Label(Ui("复制性能数据"),12.5,Accent,600);
        Place(card,Key(Label(Ui("反馈这次录制"),12.5,Accent,600),148,33,Ui("反馈这次录制"),OpenRecorderFeedback,Wash,Well,9,false),190,y+58);
        Place(card,Key(label,160,33,Ui("复制性能数据，不含路径和窗口标题"),()=>
        {
            try
            {
                var package=new DataPackage();
                package.SetText(string.Join("\n",new[]{Ui("BaiCut · 录制报告"),data.Format,data.Adapter}
                    .Concat(data.Rows.Select(r=>r.Key+"  "+r.Value)).Append(data.Details)));
                Clipboard.SetContent(package);
                Clipboard.Flush();
                label.Text=Ui("已复制");
            }
            catch(Exception){label.Text=Ui("复制失败，请重试");}
        },Wash,Well,9,false),20,y+58);
        return card;
    }
}
