using System.Diagnostics;
using BaiCut.Core;
using BaiCut.Media.Windows;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace BaiCut.Desktop;

internal sealed partial class UpdateWindow : Window
{
    private readonly ProgressBar _bar=new(){Minimum=0,Maximum=100};
    private TextBlock? _detail;
    private bool _busy,_checked,_canPause,_hasError;
    private volatile bool _paused;
    private BaiCutRelease? _next;
    private string? _package;
    private string _title=Ui("检查更新"),_message=Ui("仅从 GitHub 查询已发布的 Windows 版本。");
    private string _stage="check";
    private int _code;
    private CancellationTokenSource? _operation;

    private void Status(string title,string text,bool error=false)
    {
        _title=title;_message=text;_hasError=error;
        if(!_closed && _page==Page.Update)Draw();
    }

    private UIElement UpdatePanel()
    {
        var card=Stack(9);
        var info=Stack(3);
        info.Children.Add(Text(Ui("当前版本  ")+AppUpdates.Current+"  ·  "+AppUpdates.LastChecked,12,false,Dim));
        info.Children.Add(Text(_title,18,true));
        var headline=new Grid{ColumnSpacing=14};
        headline.ColumnDefinitions.Add(new(){Width=GridLength.Auto});
        headline.ColumnDefinitions.Add(new(){Width=new(1,GridUnitType.Star)});
        Place(headline,new Border{Background=Paper,Width=45,Height=45,CornerRadius=new(12),Child=Icon(
            _hasError?"\uE7BA":_package!=null?"\uE73E":"\uE895",_hasError?Amber:Blue,21)});
        Place(headline,info,1);
        card.Children.Add(headline);
        _detail=Text(_message,13,false,_hasError?Amber:Dim);card.Children.Add(_detail);
        if(_busy)
        {
            if(_bar.Parent is Panel previous)previous.Children.Remove(_bar);
            _bar.IsIndeterminate=!_canPause;
            card.Children.Add(_bar);
        }
        _body.Children.Add(Card(card,true));
        void Setting(string name,string help,bool current,Func<bool,bool> change)
        {
            var lines=Stack(2);lines.Children.Add(Text(name,14,true));lines.Children.Add(Text(help,12,false,Dim));
            _body.Children.Add(Pair(lines,Toggle(name,current,b=>{
                var ok=change(b);Draw();
                if(!ok)Hint(Ui("无法写入设置，请检查数据目录权限。"));
            })));
        }
        Setting(Ui("每天空闲时检查更新"),Ui("同一版本每天最多提醒一次。"),AppUpdates.Automatic,AppUpdates.SetAutomatic);
        if(!AppStorage.Portable&&AppUpdates.Automatic)
        {
            Setting(Ui("空闲时自动下载"),Ui("仅下载已验证的版本，录制或导出时暂停。"),AppUpdates.AutoStage,AppUpdates.SetAutoStage);
            if(AppUpdates.AutoStage)
                Setting(Ui("退出录制条时自动安装"),Ui("仅在主动退出、无其他窗口或任务且复核通过时安装。"),AppUpdates.AutoInstall,AppUpdates.SetAutoInstall);
        }
        if(AppUpdates.LastFailure is {} bad && BaiCutRelease.SupportedVersion(bad))
        {
            _body.Children.Add(Text(Ui("上次升级 ")+bad+Ui(" 未完成，已暂停此版本的自动重试。"),13,false,Amber));
            _body.Children.Add(Button(Ui("反馈升级回退"),()=>ReportUpdate("rollback"),link:true,glyph:"\uE939"));
        }
        if(_hasError)_body.Children.Add(Button(Ui("反馈此次问题"),()=>ReportUpdate(_stage),link:true,glyph:"\uE939"));
        _body.Children.Add(new Border{Height=1,Background=Line});
        if(_next!=null)
        {
            _body.Children.Add(Text(Ui("这次更新了什么"),15,true));
            var notes=Text(_next.Changes.Length==0?Ui("暂无摘要，可打开发行说明查看详情。"):_next.Changes,13,false,Dim);
            notes.LineHeight=22;
            _body.Children.Add(notes);
        }
        else _body.Children.Add(WithIcon("\uEA18",AppStorage.Portable?
            Ui("只下载便携 ZIP，解压到新目录，原有 Data 和 Recordings 保持不变。"):
            Ui("下载及安装前复核版本、签名清单和文件摘要。安装程序未做 Windows 代码签名。")));
        var notesButton=Button(Ui("发行说明"),()=>{
            try{Launch(_next?.Notes??BaiCutRelease.Releases);}
            catch{Hint(Ui("无法启动浏览器，请访问 baicut.1521003.xyz。"));}
        },link:true,glyph:"\uE8A7");
        var controls=Stack(8,true);
        if(_busy)
        {
            if(_canPause)controls.Children.Add(Button(_paused?Ui("继续"):Ui("暂停"),()=>{_paused=!_paused;Draw();}));
            controls.Children.Add(Button(Ui("取消"),()=>_operation?.Cancel()));
        }
        else
        {
            bool download=_next!=null&&_package==null;
            if(_next!=null)
            {
                var later=Button(Ui("稍后提醒"),()=>{AppUpdates.RemindLater(_next);Close();});
                controls.Children.Add(later);
            }
            var action=_next==null?Ui("重新检查"):download?AppStorage.Portable?Ui("下载 ZIP"):Ui("下载更新"):
                AppStorage.Portable?Ui("打开文件夹"):Ui("退出并安装");
            controls.Children.Add(Button(action,()=>_=RunUpdate(),true));
        }
        if(_compact)
        {
            var column=Stack(4);column.Children.Add(notesButton);column.Children.Add(controls);return column;
        }
        return Pair(notesButton,controls);
    }

    private void ReportUpdate(string stage)
    {
        var data=new Dictionary<string,string>{{"stage",stage}};
        if(stage!="rollback")data["code"]=unchecked((uint)_code).ToString();
        UseContext(new("update",data,null,stage=="rollback"?Ui("上次升级未完成，当前仍在使用旧版。"):null));
        Navigate(Page.Feedback);
    }

    private async Task RunUpdate()
    {
        if(_busy||_closed||Program.Inspect!=null)return;
        _busy=true;_canPause=false;_paused=false;
        _operation=CancellationTokenSource.CreateLinkedTokenSource(_stop.Token);
        var token=_operation.Token;
        try
        {
            if(_next==null)
            {
                _stage="check";_checked=true;
                if(!BaiCutRelease.SupportedVersion(AppUpdates.Current))
                {Status(Ui("开发构建"),Ui("请从发行说明选择公开版本。"));return;}
                Status(Ui("正在检查更新…"),Ui("正在向 GitHub 查询可用版本。"));
                _next=await AppUpdates.Check(token);
                if(_closed)return;
                if(_next==null){Status(Ui("已是最新版本"),Ui("当前通道暂无更高版本。"));return;}
                var cached=Path.Combine(AppUpdates.Staging,_next.Name);
                if(File.Exists(cached))
                {
                    try
                    {
                        using var verified=await UpdateClient.OpenVerified(_next,cached,token);
                        _package=cached;
                    }
                    catch(IOException){}catch(InvalidDataException){}
                }
                Status((_package==null?Ui("发现新版本  "):Ui("已下载并校验  "))+_next.Version,
                    UiF($"{(_next.Portable?Ui("便携 ZIP"):Ui("Windows 安装包"))} · {_next.Size/1048576d:F2} MiB · 已验签更新清单 · 程序未签名"));
            }
            else if(_package==null)
            {
                _stage="download";_canPause=true;_bar.Value=0;
                Status(Ui("正在下载更新"),Ui("优先从 GitHub 下载。"));
                var progress=new Progress<Transfer>(p=>{
                    if(_closed||!_busy||!_canPause)return;
                    _bar.Value=100d*p.Received/p.Total;
                    _message=$"{(p.Official?Ui("GitHub 直连"):Ui("官网加速"))}  ·  {p.Received/1048576d:F1} / {p.Total/1048576d:F1} MiB";
                    if(_page==Page.Update&&_detail!=null)_detail.Text=_message;
                });
                var media=DispatcherQueue.CreateTimer();
                media.Interval=TimeSpan.FromMilliseconds(650);
                media.Tick+=(_,_)=>{
                    if(_closed||_page!=Page.Update||_detail==null)return;
                    _detail.Text=_paused?Ui("下载已暂停。"):EditorMedia.RecordingActive||AppUpdates.Exporting?Ui("正在录制或导出，等待任务结束。"):_message;
                };
                media.Start();
                try{_package=await AppUpdates.Stage(_next,progress,token,()=>_paused);}
                finally{media.Stop();_canPause=false;}
                Status(Ui("校验通过  ·  ")+_next.Version,_next.Portable?
                    Ui("请将 ZIP 解压到新目录，保留旧目录的 Data 和 Recordings。"):
                    Ui("先保存工程并关闭其他窗口，确认后将退出并安装。安装包未做 Windows 代码签名。"));
            }
            else
            {
                _stage="verify";
                if(!_next.Portable&&_block() is {} reason){Status(Ui("暂时不能安装"),reason);return;}
                Status(Ui("正在复核版本…"),Ui("确认此版本未撤回，且文件与已签名的摘要一致。"));
                await AppUpdates.ConfirmRelease(_next,token);
                using var verified=await UpdateClient.OpenVerified(_next,_package,token);
                token.ThrowIfCancellationRequested();
                if(_closed)return;
                if(_next.Portable)
                {
                    using var process=Process.Start(new ProcessStartInfo("explorer.exe"){ArgumentList={"/select,",_package},UseShellExecute=true});
                    Status(Ui("便携包已就绪"),Ui("已打开下载目录。解压到新文件夹后使用。"));return;
                }
                _stage="install";
                if(AppUpdates.StartSetup(_package,_block) is {} message){Status(Ui("暂时不能安装"),message);return;}
                Close();_owner.Close();
            }
        }
        catch(Exception)when(_closed){}
        catch(OperationCanceledException)when(token.IsCancellationRequested)
        {Status(Ui("操作已取消"),Ui("当前版本和工程保持不变。"));}
        catch(InvalidDataException ex)
        {
            _package=null;_next=null;_code=ex.HResult;
            Status(Ui("更新验证未通过"),Ui("版本可能已撤回、过期，或签名和文件摘要不匹配。未启动安装。"),true);
        }
        catch(Exception ex)
        {
            _code=ex.HResult;
            if(ex is FileNotFoundException or DirectoryNotFoundException)_package=null;
            Status(Ui("更新未完成"),ex is IOException or UnauthorizedAccessException?
                Ui("请检查磁盘空间、文件占用和写入权限。"):Ui("请检查网络后重试，也可以手动查看发行说明。"),true);
        }
        finally
        {
            _busy=false;_canPause=false;
            _operation.Dispose();_operation=null;
            if(!_closed&&_page==Page.Update)Draw();
        }
    }
}
