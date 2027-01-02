using System.Net;
using BaiCut.Core;
using BaiCut.Media.Windows;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Windows.ApplicationModel.DataTransfer;
using Windows.Storage;
using Windows.Storage.Pickers;

namespace BaiCut.Desktop;

internal sealed record FeedbackContext(string Area,Dictionary<string,string>? Metrics=null,string? Gpu=null,string? Suggested=null)
{
    internal static FeedbackContext Error(string area,string stage,int code)=>
        new(area,new(){["stage"]=stage,["code"]=unchecked((uint)code).ToString()});
}

internal sealed partial class UpdateWindow
{
    private sealed class Draft(FeedbackContext source)
    {
        public FeedbackContext Source=source;
        public string Body=source.Suggested??"";
        public int Kind;
        public bool Device,Metrics;
    }
    // Unsent drafts are process-local. Switching contexts must not discard another issue.
    private static readonly Dictionary<string,Draft> Drafts=new();
    private Draft _draft=new(new("other"));
    private FeedbackReport? _frozen;
    private LocalTicket? _attempt,_selected;
    private List<LocalTicket> _tickets=[];
    private bool _publicCopy,_sending,_refreshing,_confirmForget;
    private static long _nextRefresh;
    private bool _gpuChecked;
    private string? _displayGpu;
    private string _historyMessage="";
    private string Area=>_draft.Source.Area;
    private void UseContext(FeedbackContext context)
    {
        if(!Drafts.TryGetValue(context.Area,out var draft)||string.IsNullOrWhiteSpace(draft.Body))
            Drafts[context.Area]=draft=new Draft(context);
        else if(context.Metrics!=null && draft.Source!=context)
        {
            draft.Source=context;
            draft.Metrics=draft.Device=false;
        }
        _draft=draft;
        _publicCopy=false;
        _confirmForget=false;
    }

    private UIElement HeaderAction()
    {
        switch(_page)
        {
            case Page.Feedback:
                var list=new ComboBox{ItemsSource=FeedbackReport.AreaNames,SelectedIndex=Array.IndexOf(FeedbackReport.Areas,Area),
                    MinWidth=110,FontSize=13,CornerRadius=new(8),Background=Well,HorizontalAlignment=HorizontalAlignment.Right};
                AutomationProperties.SetName(list,Ui("相关功能"));
                list.SelectionChanged+=(_,_)=>{
                    if(list.SelectedIndex is <0 or >5)return;
                    string area=FeedbackReport.Areas[list.SelectedIndex];
                    if(area==Area)return;
                    if(!Drafts.TryGetValue(area,out _draft!))Drafts[area]=_draft=new Draft(new(area));
                    Draw();
                };
                return list;
            case Page.Preview:return Button(Ui("修改"),()=>Navigate(Page.Feedback),link:true,glyph:"\uE70F");
            case Page.Detail:return Button(Ui("返回列表"),()=>Navigate(Page.History),link:true,glyph:"\uE72B");
            case Page.Update:return Text(AppStorage.Portable?Ui("便携版 · ZIP"):Ui("安装版 · Windows x64"),12,false,Dim);
            default:return Text(Ui("本机回执"),12,false,Dim);
        }
    }

    private static string? CleanGpu(string? value)
    {
        var text=value?.Trim();
        return text is {Length:>0 and <=96}&&!FeedbackReport.Sensitive(text)&&text.IndexOfAny(['\\','/','\n','\r','<','>'])<0?text:null;
    }
    private FeedbackDevice Device()=>new(AppUpdates.Current,Environment.OSVersion.Version.Build,
        AppStorage.Portable,CleanGpu(_draft.Source.Gpu)??_displayGpu);
    private UIElement WithIcon(string glyph,string text)
    {
        var grid=new Grid{ColumnSpacing=8};
        grid.ColumnDefinitions.Add(new(){Width=GridLength.Auto});
        grid.ColumnDefinitions.Add(new(){Width=new(1,GridUnitType.Star)});
        Place(grid,Icon(glyph,Dim,15));
        Place(grid,Text(text,12,false,Dim),1);
        return grid;
    }

    private StackPanel Option(string title,string sub,string lines,bool selected,Action<bool> apply,string symbol)
    {
        var group=Stack(5);
        var detail=Text(lines,12,false,Dim);
        detail.IsTextSelectionEnabled=true;
        detail.Visibility=Visibility.Collapsed;
        detail.Margin=new(12,0,8,6);
        var words=Stack(1);
        words.Children.Add(Text(title,14,true));
        words.Children.Add(Text(sub,12,false,Dim));
        var icon=Icon("\uE76C",Dim,12);
        var name=new Grid{ColumnSpacing=11};
        name.ColumnDefinitions.Add(new(){Width=GridLength.Auto});
        name.ColumnDefinitions.Add(new(){Width=new(1,GridUnitType.Star)});
        name.ColumnDefinitions.Add(new(){Width=GridLength.Auto});
        if(!_compact)Place(name,Icon(symbol,Dim,17));
        Place(name,words,1);Place(name,icon,2);
        var open=Button(title,()=>{
            bool expand=detail.Visibility!=Visibility.Visible;
            detail.Visibility=expand?Visibility.Visible:Visibility.Collapsed;
            icon.Glyph=expand?"\uE70D":"\uE76C";
            if(expand)DispatcherQueue.TryEnqueue(()=>{if(detail.IsLoaded)detail.StartBringIntoView();});
        },link:true);
        open.Content=name;
        open.HorizontalAlignment=HorizontalAlignment.Stretch;
        open.HorizontalContentAlignment=HorizontalAlignment.Stretch;
        open.Padding=new(4,5,5,5);
        AutomationProperties.SetName(open,Ui("查看")+title);
        group.Children.Add(Pair(open,Toggle(Ui("附带")+title,selected,apply),10));
        group.Children.Add(detail);
        return group;
    }

    private UIElement Form()
    {
        var draft=_draft;
        _body.Children.Add(Segments(FeedbackReport.KindNames,draft.Kind,k=>{draft.Kind=k;Draw();}));
        var count=Text(draft.Body.Length+" / 1000",12,false,Dim);
        var ask=draft.Kind==2?Ui("你希望怎样改进？"):Ui("发生了什么？");
        var group=Stack(8);
        group.Children.Add(Pair(Text(ask,14,true),count));
        var input=new TextBox{Text=draft.Body,MaxLength=1000,AcceptsReturn=true,TextWrapping=TextWrapping.Wrap,
            PlaceholderText=draft.Kind==2?Ui("你希望在哪一步更方便？"):Ui("做了什么操作？实际结果和预期有什么不同？"),
            FontSize=14,Height=_compact?94:132,CornerRadius=new(12),Padding=new(14,10,14,10),Background=Well,
            BorderBrush=Line,VerticalContentAlignment=VerticalAlignment.Top};
        AutomationProperties.SetName(input,ask);
        ScrollViewer.SetVerticalScrollBarVisibility(input,ScrollBarVisibility.Auto);
        var next=Button(Ui("预览反馈"),OpenPreview,true,glyph:"\uE974");
        void Validate()
        {
            draft.Body=input.Text;
            count.Text=$"{draft.Body.Length} / 1000";
            next.IsEnabled=!string.IsNullOrWhiteSpace(draft.Body)&&!_sending;
        }
        input.TextChanged+=(_,_)=>Validate();Validate();
        group.Children.Add(input);_body.Children.Add(group);
        var section=Stack(8);
        section.Children.Add(Pair(Text(Ui("附加诊断信息"),14,true),Text(Ui("可选 · 点击查看详情"),12,false,Dim)));
        var details=Stack(6);
        if(!_gpuChecked&&CleanGpu(_draft.Source.Gpu)==null)
        {
            _gpuChecked=true;
            _displayGpu=Program.Inspect!=null?"AMD Radeon Graphics":PrimaryGpu();
        }
        var device=Device();
        details.Children.Add(Option(Ui("设备与版本"),device.Gpu??("Windows x64 · "+device.Build),
            FeedbackReport.DeviceText(device),draft.Device,v=>draft.Device=v,"\uE964"));
        if(draft.Source.Metrics is {Count:>0} items)
        {
            details.Children.Add(new Border{Height=1,Background=Line});
            var area=FeedbackReport.AreaNames[Array.IndexOf(FeedbackReport.Areas,Area)];
            string lines=FeedbackReport.MetricsText(items);
            details.Children.Add(Option(Ui("本次")+area+Ui("摘要"),string.Join("  ·  ",lines.Split('\n').Take(2)),lines,
                draft.Metrics,v=>draft.Metrics=v,"\uE9D5"));
        }
        section.Children.Add(Card(details,false,11));_body.Children.Add(section);
        _body.Children.Add(WithIcon("\uEA18",Ui("诊断不含录屏、音频、字幕原文、AI 对话或文件路径。")));
        if(_sending)_body.Children.Add(Text(Ui("正在发送上一条反馈，可在「我的反馈」查看结果。"),12,false,Dim));
        return Pair(WithIcon("\uE72E",Ui("默认私密 · 无需登录")),next);
    }

    private void OpenPreview()
    {
        if(_sending)return;
        var report=new FeedbackReport(Area,FeedbackReport.Kinds[_draft.Kind],_draft.Body.Trim(),
            _draft.Device?Device():null,_draft.Metrics?_draft.Source.Metrics:null);
        try{_=report.Json();}
        catch(InvalidDataException)
        {
            Hint(Ui("请检查描述中的本地路径、账号、邮箱、密钥或链接参数，移除后再试。"));
            return;
        }
        if(_frozen?.Json()!=report.Json())_attempt=null;
        _frozen=report;
        _publicCopy=false;
        Navigate(Page.Preview);
    }

    private void CopyReport(string text)
    {
        try
        {
            var data=new DataPackage();data.SetText(text);Clipboard.SetContent(data);Clipboard.Flush();
            Hint(Ui("已复制当前预览内容。"),false);
        }
        catch{Hint(Ui("无法复制，可选中文本手动复制。"));}
    }
    private async Task SaveReport(string text)
    {
        try
        {
            var picker=new FileSavePicker{SuggestedFileName=Ui("BaiCut-反馈报告")};
            picker.FileTypeChoices.Add(Ui("纯文本"),new List<string>{".txt"});
            WinRT.Interop.InitializeWithWindow.Initialize(picker,WinRT.Interop.WindowNative.GetWindowHandle(this));
            var file=await picker.PickSaveFileAsync();
            if(file==null)return;
            await FileIO.WriteTextAsync(file,text);
            Hint(Ui("已保存文本，未发送报告。"),false);
        }
        catch{Hint(Ui("未能保存报告，请检查文件夹写入权限。"));}
    }

    private UIElement Preview()
    {
        var report=_frozen!;
        var text=report.Text(_publicCopy);
        var scope=Segments([Ui("私密反馈"),Ui("公开到 GitHub")],_publicCopy?1:0,i=>{_publicCopy=i==1;Draw();});
        scope.IsHitTestVisible=!_sending;_body.Children.Add(scope);
        _body.Children.Add(WithIcon(_publicCopy?"\uE774":"\uE72E",_publicCopy
            ?Ui("公开后任何人都能看到。这里只保留描述和分类，请先复制文字，到 GitHub 登录并确认发布。")
            :Ui("仅供 BaiCut 维护者处理。由 Cloudflare 私密接收，可同步至专用 GitHub 私库。回执可查询 90 天。")));
        _body.Children.Add(Text(_publicCopy?Ui("准备复制的公开内容"):Ui("将发送的报告内容"),14,true));
        var content=Text(text,13);content.IsTextSelectionEnabled=true;content.LineHeight=21;
        _body.Children.Add(Card(content,true));
        var tools=Stack(18,true);
        tools.Children.Add(Button(Ui("复制全文"),()=>CopyReport(text),link:true,glyph:"\uE8C8"));
        tools.Children.Add(Button(Ui("保存文本"),()=>_=SaveReport(text),link:true,glyph:"\uE74E"));
        _body.Children.Add(tools);
        _body.Children.Add(WithIcon("\uEA18",Ui("请检查手写内容，删除私人信息。不会附加其他工程数据。")));
        var submit=Button(_publicCopy?Ui("前往 GitHub"):Ui("私密提交"),()=>{
            if(_publicCopy)
            {
                try{Launch("https://github.com/ningbainb/baicut/issues/new?template="+
                    (report.Kind=="idea"?"feature":"bug")+".yml");}
                catch{Hint(Ui("无法启动浏览器，请手动打开 BaiCut 的 GitHub Issues。"));}
            }
            else _=Submit(_attempt??=LocalTicket.New(report));
        },true,glyph:_publicCopy?"\uE8A7":"\uE724");
        submit.IsEnabled=!_sending&&!_refreshing;
        return Pair(Button(Ui("返回编辑"),()=>Navigate(Page.Feedback),link:true),submit);
    }
}
