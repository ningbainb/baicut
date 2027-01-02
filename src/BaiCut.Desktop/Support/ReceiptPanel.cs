using System.Net;
using BaiCut.Core;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Vortice.DXGI;

namespace BaiCut.Desktop;

internal sealed partial class UpdateWindow
{
    private bool _loadingTickets,_loadedTickets;

    private static string? PrimaryGpu()
    {
        try
        {
            using var factory=DXGI.CreateDXGIFactory2<IDXGIFactory6>(false);
            if(factory.EnumAdapterByGpuPreference<IDXGIAdapter1>(0,GpuPreference.Unspecified,out var gpu).Success && gpu!=null)
                using(gpu)return CleanGpu(gpu.Description1.Description);
        }
        catch{ /* A software-only PC can still send a report. */ }
        return null;
    }

    private async Task LoadTickets()
    {
        if(_loadingTickets||_refreshing||_closed)return;
        _loadingTickets=true;
        try
        {
            var saved=await Task.Run(LocalFeedback.Read);
            if(_closed)return;
            foreach(var ticket in saved)
                if(_tickets.All(x=>x.Id!=ticket.Id))_tickets.Add(ticket);
            _tickets=_tickets.OrderByDescending(x=>x.Created).Take(50).ToList();
            _loadedTickets=true;
        }
        catch{_historyMessage=Ui("无法访问本机回执目录。");}
        finally{_loadingTickets=false;if(!_closed&&_page==Page.History)Draw();}
    }

    private void Remember(LocalTicket item)
    {
        _tickets.RemoveAll(x=>x.Id==item.Id);
        _tickets.Add(item);_tickets.Sort((a,b)=>b.Created.CompareTo(a.Created));
        if(_tickets.Count>50)_tickets.RemoveRange(50,_tickets.Count-50);
        if(_page==Page.Preview||_selected?.Id==item.Id)_selected=item;
    }

    private async Task Submit(LocalTicket item)
    {
        if(_sending||_closed||_refreshing||item.Expired)return;
        if(Program.Inspect!=null){Hint(Ui("检查模式不发送请求。"));return;}
        bool saved=false;
        var before=_page;
        var draft=_draft;
        _confirmForget=false;
        _sending=true;Draw();
        Hint(Ui("正在提交，请勿重复操作。"),false);
        var ct=_stop.Token;
        string message;bool ok=false;
        try
        {
            // Record the same random receipt before the single HTTP attempt, including
            // the case where the server committed but its response was interrupted.
            await LocalFeedback.Save(item);
            saved=true;Remember(item);
            ct.ThrowIfCancellationRequested();
            await FeedbackClient.Public.Send(item.Key,item.Report,ct);
            item=item with {State="received"};ok=true;
            Remember(item);message=Ui("反馈已收到。可凭这台电脑上的回执手动查看处理进度。");
            try{await LocalFeedback.Save(item);}
            catch{message=Ui("反馈已收到，本地状态写入失败，可稍后刷新回执。");}
            if(_attempt?.Key==item.Key)_attempt=null;
            if(before==Page.Preview&&draft.Body.Trim()==item.Report.Description)
            {
                draft.Body="";
                draft.Metrics=draft.Device=false;
            }
        }
        catch(Exception e)
        {
            message=!saved?Ui("无法安全保存本机回执，尚未发送。可以先保存文本。"):e is HttpRequestException{StatusCode:HttpStatusCode.TooManyRequests}
                ?Ui("提交过于频繁。已保留回执，请稍后手动重试。"):e is HttpRequestException{StatusCode:HttpStatusCode.BadRequest}
                ?Ui("服务未接受这些字段。请检查隐私内容，修改后再试。"):Ui("暂未收到确认。可在「我的反馈」刷新或使用同一回执重试。");
        }
        finally{_sending=false;}
        if(_closed)return;
        if(saved&&before==_page&&(_page==Page.Preview||_selected?.Id==item.Id))
        {
            _selected=item;Navigate(Page.Detail);
        }
        else if(_page==Page.History&&!_loadedTickets)_=LoadTickets();
        else Draw();
        Hint(message,!ok);
    }

    private async Task RefreshTickets()
    {
        if(_refreshing||_sending||_closed||_loadingTickets||Program.Inspect!=null)return;
        var remaining=_nextRefresh-Environment.TickCount64;
        if(remaining>0){Hint(UiF($"本次已刷新，请在 {(remaining+999)/1000} 秒后重试。"),false);return;}
        var keys=_tickets.Where(x=>!x.Expired).Select(x=>x.Key).ToArray();
        if(keys.Length==0){Hint(Ui("目前没有可刷新的回执。"),false);return;}
        _nextRefresh=Environment.TickCount64+60000;
        _refreshing=true;Draw();
        try
        {
            var result=await FeedbackClient.Public.Refresh(keys,_stop.Token);
            if(_closed)return;
            foreach(var status in result)
            {
                int index=_tickets.FindIndex(t=>t.Id==status.Id);
                if(index<0)continue;
                var item=_tickets[index];
                var change=item with {State=status.State,Reply=status.Reply,Version=status.Version};
                if(change==item)continue;
                await LocalFeedback.Save(change);
                _tickets[index]=change;
                if(_selected?.Id==change.Id)_selected=change;
            }
            _historyMessage=result.Count==0?Ui("服务未找到有效回执，原记录已保留。"):UiF($"已刷新 {result.Count} 条 · {DateTime.Now:HH:mm}");
        }
        catch{_historyMessage=Ui("未能刷新。请稍后再试，本机记录已保留。");}
        finally
        {
            _refreshing=false;
            if(!_closed&&(_page is Page.History or Page.Detail))Draw();
        }
    }

    private Button RefreshButton()
    {
        var refresh=Button(_refreshing?Ui("正在刷新"):Ui("刷新进度"),()=>_=RefreshTickets(),link:true,glyph:"\uE72C");
        refresh.IsEnabled=!_refreshing&&!_sending&&!_loadingTickets&&_tickets.Any(t=>!t.Expired);
        return refresh;
    }

    private UIElement History()
    {
        if(_tickets.Count==0)_body.Children.Add(Card(Text(_loadingTickets?Ui("正在读取本机回执…"):Ui("还没有私密反馈。提交成功后可以在这里查看进度。"),14,false,Dim),true));
        foreach(var entry in _tickets)
        {
            var row=Stack(4);
            var stamp=Text($"{entry.Id}  ·  {entry.Report.Title}  ·  {DateTimeOffset.FromUnixTimeSeconds(entry.Created).ToLocalTime():MM-dd HH:mm}",12,false,Dim);
            row.Children.Add(Pair(stamp,Text(entry.Status,13,true,entry.State=="pending"?Amber:Blue)));
            var summary=Text(entry.Report.Description.ReplaceLineEndings(" "),14,true);
            summary.MaxLines=2;summary.TextTrimming=TextTrimming.CharacterEllipsis;
            row.Children.Add(summary);
            var button=Button(Ui("查看反馈 ")+entry.Id,()=>{_selected=entry;_confirmForget=false;Navigate(Page.Detail);});
            button.Content=row;
            button.HorizontalAlignment=HorizontalAlignment.Stretch;
            button.HorizontalContentAlignment=HorizontalAlignment.Stretch;
            button.Padding=new(15,13,15,13);button.CornerRadius=new(12);
            _body.Children.Add(button);
        }
        _body.Children.Add(WithIcon("\uE72E",Ui("本机加密保存。最多显示最近 50 条，手动刷新一次查全部。")));
        if(_historyMessage!="")_body.Children.Add(Text(_historyMessage,12,false,Dim));
        return Pair(RefreshButton(),Button(Ui("新建反馈"),()=>Navigate(Page.Feedback),true,glyph:"\uE710"));
    }

    private UIElement Detail()
    {
        var entry=_selected!;
        _body.Children.Add(Pair(Text(entry.Id,21,true),Text(entry.Status,15,true,entry.State=="pending"?Amber:Blue)));
        var reply=entry.Reply.Length>0?entry.Reply:entry.State switch {
            "pending"=>Ui("没有收到服务端确认。可以刷新进度或使用同一个回执重试，不会新建重复工单。"),
            "fixed"=>Ui("此问题已修复。"),"closed"=>Ui("此反馈已关闭。"),"expired"=>Ui("回执已过期，仍可查看本机记录。"),
            "need_info"=>Ui("维护者需要补充信息。"),"investigating"=>Ui("维护者正在排查。"),_=>Ui("已收到你的反馈。稍后可以手动刷新进度。")};
        if(entry.Version!="")reply+=Ui("\n关联版本　")+entry.Version;
        _body.Children.Add(Card(Text(reply,13),true));
        if(_historyMessage!="")_body.Children.Add(Text(_historyMessage,12,false,Dim));
        var report=Text(entry.Report.Text(),13);report.IsTextSelectionEnabled=true;
        _body.Children.Add(report);
        var options=Stack(12,true);
        options.Children.Add(Button(Ui("保存文本"),()=>_=SaveReport(entry.Report.Text()),link:true,glyph:"\uE74E"));
        var forget=Button(_confirmForget?Ui("确认移除"):Ui("移除本机回执"),()=>{
            if(!_confirmForget){_confirmForget=true;Draw();Hint(Ui("仅移除本机副本。移除后无法再查询此回执。"));return;}
            try
            {
                LocalFeedback.Forget(entry);
                _tickets.RemoveAll(t=>t.Id==entry.Id);_confirmForget=false;
                Navigate(Page.History);
            }
            catch{Hint(Ui("未能移除本机回执。"));}
        },link:true);
        forget.IsEnabled=!_sending&&!_refreshing&&!_loadingTickets;options.Children.Add(forget);_body.Children.Add(options);
        if(entry.State=="pending")
        {
            var retry=Button(_sending?Ui("正在提交"):Ui("重试提交"),()=>_=Submit(entry),true);
            retry.IsEnabled=!_sending&&!_refreshing;
            return Pair(RefreshButton(),retry);
        }
        return Pair(RefreshButton(),entry.Version!=""?Button(Ui("查看更新"),()=>Navigate(Page.Update),true):Button(Ui("返回列表"),()=>Navigate(Page.History)));
    }
}
