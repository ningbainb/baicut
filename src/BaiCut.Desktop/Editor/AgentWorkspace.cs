using BaiCut.Core;
using BaiCut.Intelligence;
using BaiCut.Media.Windows;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using System.Text.Json;
using Windows.ApplicationModel.DataTransfer;

namespace BaiCut.Desktop;

internal sealed partial class EditorWindow
{
    private EditorBridge? _workspaceBridge;
    private ToolTurn? _remoteTurn;
    private Border? _connectionBar;
    private bool _remoteApproved;
    private WeakReference<EditSession>? _approvedProject;
    private void RememberApprovedProject()=>_approvedProject=_session==null?null:new(_session);
    private bool SameApprovedProject()=>_session==null?_approvedProject==null:
        _approvedProject!=null&&_approvedProject.TryGetTarget(out var session)&&session==_session;
    private readonly Dictionary<string,ProjectEntry> _agentProjects=[];
    private readonly AgentExportJobs _videoJobs=new();
    private readonly Dictionary<string,Guid> _exportOwners=[];
    private RecorderWindow? _assistedRecorder;
    private sealed record ArmPlan(string Id,SourceChoice Target,long Expires,Guid Owner);
    private ArmPlan? _armPlan;
    private (string Id,long Generation,Guid Owner)? _agentRecording;

    private void BeginWorkspace(Guid id,bool connected)
    {
        _remoteApproved=connected;
        if(connected)RememberApprovedProject();
        var bridge=new EditorBridge((name,request,token)=>SendWorkspace(id,name,request,token),default,id)
        {
            Disconnected=connected?null:()=>DispatcherQueue.TryEnqueue(()=>
            {
                if(_workspaceBridge?.Id==id.ToString("N"))_=DisconnectWorkspace(true);
            })
        };
        _workspaceBridge=bridge;
        var bar=_connectionBar=Tile(Chrome,9);
        var row=Rail(6);row.Children.Add(Copy(Ui("MCP · 本机连接"),11.5,Text,620));
        row.Children.Add(Word(Ui("查看方案"),Ui("断开连接并查看草稿"),()=>_=DisconnectWorkspace(true),74,height:25,fill:Tint));
        row.Children.Add(Word(Ui("断开"),Ui("断开并放弃尚未应用的时间线修改"),()=>_=DisconnectWorkspace(false),52,height:25,fill:Well));
        bar.Child=row;bar.HorizontalAlignment=HorizontalAlignment.Center;bar.VerticalAlignment=VerticalAlignment.Top;
        bar.Margin=new Thickness(0,42,0,0);bar.Padding=new Thickness(9,4,6,4);
        bar.BorderBrush=ColorOf(Faint);bar.BorderThickness=new Thickness(.75);
        Put(_root,bar);Grid.SetRowSpan(bar,4);Canvas.SetZIndex(bar,19);
    }

    private async Task DisconnectWorkspace(bool review)
    {
        var server=_workspaceBridge;
        if(server==null)return;
        var turn=_remoteTurn;
        _workspaceBridge=null;_remoteTurn=null;_remoteApproved=false;_approvedProject=null;_agentProjects.Clear();
        _armPlan=null;
        if(_connectionBar!=null)_root.Children.Remove(_connectionBar);
        _connectionBar=null;
        try{await server.DisposeAsync();}catch(Exception e){Program.Trace(e.Message);}
        if(_closed)return;
        EndReviewSpan();
        if(review&&turn?.Tools.Draft.Changed==true&&_session==turn.Source&&turn.Tools.Draft.Basis==Edit)
        {
            CloseCatalog();_turnPreview=turn;SwitchTab(Inspector.Assistant);RefreshChat();DrawInspector();
        }
        else Notify(review&&turn?.Tools.Draft.Changed==true?Ui("工程已变化，未应用过期的方案。"):Ui("外部助手已断开。"));
    }

    private Task<object> SendWorkspace(Guid id,string name,JsonElement args,CancellationToken token)
    {
        var queue=new TaskCompletionSource<object>(TaskCreationOptions.RunContinuationsAsynchronously);
        if(!DispatcherQueue.TryEnqueue(async ()=>
        {
            try
            {
                token.ThrowIfCancellationRequested();
                if(_workspaceBridge?.Id!=id.ToString("N")||_closed||_dialog||_loading||Working)
                    throw new InvalidOperationException(Ui("请先完成软件内的操作。"));
                StudioTools.ValidateRequest(name,args);
                // A manual project switch must not silently broaden a previous
                // grant. Existing job IDs remain usable to stop a task.
                bool control=name is "recording_control" or "recording_status" or "video_export_cancel" or "video_export_status";
                if(!_remoteApproved||!control&&!SameApprovedProject())
                {
                    if(name=="app_status"){queue.TrySetResult(new{connected=true,authorized=false});return;}
                    await ConfirmMediaAsync(Ui("允许本机助手控制 BaiCut？"),
                        Ui("仅授权此次连接。助手可读取当前工程字幕、时间线和转写，并在副本上剪辑。外部助手可能将文字发给服务商。录制、打开其他工程及导出仍需单独确认。"),token);
                    token.ThrowIfCancellationRequested();
                    if(_closed||_workspaceBridge?.Id!=id.ToString("N"))throw new OperationCanceledException(token);
                    _remoteApproved=true;RememberApprovedProject();
                }
                if(StudioTools.IsWorkspaceTool(name))
                {
                    if(name is "project_open" or "project_create"&&_remoteTurn?.Tools.Draft.Changed==true)
                        throw new InvalidOperationException(Ui("有尚未审阅的草稿，请先在编辑器中查看。"));
                    queue.TrySetResult(await WorkspaceTool(id,name,args,token));return;
                }
                if(name is "video_export_status" or "video_export_cancel")
                {
                    queue.TrySetResult(await VideoStatus(id,name,args,token));return;
                }
                if(!Ready)throw new InvalidOperationException(Ui("请先打开一个包含素材的项目。"));
                if(_remoteTurn!=null&&(_remoteTurn.Source!=_session||_remoteTurn.Tools.Draft.Basis!=Edit||
                    _remoteTurn.Tools.LockCaptions!=_cueLocked||_remoteTurn.Tools.LockVideo!=_clipLocked))
                {
                    if(_remoteTurn.Tools.Draft.Changed)
                        throw new InvalidOperationException(Ui("原工程已经变化，请先断开后重新编辑。"));
                    _remoteTurn=null;
                }
                _remoteTurn??=StartTools(connection:id);
                queue.TrySetResult(await DispatchTool(_remoteTurn,name,args,token));
            }
            catch(OperationCanceledException){queue.TrySetCanceled(token);}
            catch(Exception e){queue.TrySetException(e);}
        }))queue.TrySetCanceled();
        return queue.Task.WaitAsync(token);
    }

    private RecorderWindow AgentBar()
    {
        if(Program.Inspect!=null)throw new InvalidOperationException(Ui("此环境不开放录屏。"));
        if(_assistedRecorder?.AgentAvailable==true)return _assistedRecorder;
        _assistedRecorder=new RecorderWindow();
        _assistedRecorder.ShowBar();_agentRecording=null;_armPlan=null;
        return _assistedRecorder;
    }

    private async Task<object> WorkspaceTool(Guid owner,string name,JsonElement p,CancellationToken token)
    {
        string Str(string key,string fallback="")=>p.TryGetProperty(key,out var value)?value.GetString()??fallback:fallback;
        int Int(string key,int fallback)=>p.TryGetProperty(key,out var value)?value.GetInt32():fallback;
        bool Flag(string key)=>p.TryGetProperty(key,out var value)&&value.GetBoolean();
        switch(name)
        {
            case "app_launch":
                Activate();
                if(Flag("showLibrary"))OpenCatalog();
                if(Flag("showRecorder"))AgentBar();
                goto case "app_status";
            case "app_status":
                return new{connected=true,authorized=true,editor=true,hasProject=_project!=null||Ready,
                    hasTimeline=Ready,recorder=_assistedRecorder?.AgentAvailable==true,exporting=_exportCancel!=null};
            case "project_list":
            {
                await ConfirmMediaAsync(Ui("读取项目库"),Ui("允许本次返回项目名称、时长和片段数？不会传送项目路径或素材。"),token);
                var query=Str("search");int offset=Math.Clamp(Int("offset",0),0,100000),limit=Math.Clamp(Int("limit",30),1,100);
                var items=(await Task.Run(ReadIndex,token)).Entries.Where(e=>e.Title.Contains(query,StringComparison.OrdinalIgnoreCase))
                    .OrderByDescending(e=>e.Opened).ToArray();
                if(_agentProjects.Count>=1024)_agentProjects.Clear();
                var selected=items.Skip(offset).Take(limit).Select(e=>
                {
                    string key=Guid.NewGuid().ToString("N");_agentProjects[key]=e;
                    return new{id=key,e.Title,e.ClipCount,duration=e.Duration/90000d};
                }).ToArray();
                return new{total=items.Length,items=selected};
            }
            case "project_create":
            {
                if(Working)throw new InvalidOperationException(Ui("切换工程请用独立的 MCP 连接。"));
                string ratio=Str("aspectRatio","16:9");
                int aspect=ratio=="original"?0:Array.IndexOf(Ratios,ratio);
                var path=await CreateBlank(Str("title"),new(aspect,Int("frameRate",30)));
                if(path==null||path!=_project)throw new InvalidOperationException(Ui("用户未打开新项目。"));
                _remoteTurn=null;RememberApprovedProject();return new{created=true,hasTimeline=Ready};
            }
            case "project_open":
            {
                if(Working||_exportCancel!=null||!_agentProjects.TryGetValue(Str("id"),out var entry))
                    throw new InvalidOperationException(Ui("请在独立连接中使用 project_list 返回的本轮编号。"));
                string path=AppStorage.RestorePath(entry.Key);
                if(!Path.IsPathFullyQualified(path)||path.StartsWith(@"\\",StringComparison.Ordinal)||
                    !path.EndsWith(".json",StringComparison.OrdinalIgnoreCase)||!File.Exists(path))
                    throw new InvalidDataException(Ui("该本机项目不可用。"));
                await ConfirmMediaAsync(Ui("打开项目"),Ui("切换到「")+entry.Title+Ui("」？助手将能读取该项目的时间线和文字。"),token);
                await ImportMany([path],false);
                if(!string.Equals(_project,path,StringComparison.OrdinalIgnoreCase))throw new InvalidOperationException(Ui("未切换工程。"));
                _remoteTurn=null;RememberApprovedProject();return new{opened=true,hasTimeline=Ready};
            }
            case "recording_prepare":
            {
                string kind=Str("source");
                var bar=AgentBar();if(bar.AgentBusy)throw new InvalidOperationException(Ui("已有录制，请先处理。"));
                _armPlan=null;
                var choices=kind switch
                {
                    "display" or "screen"=>Native.Displays(),
                    "window"=>Native.ListWindows(),
                    _=>throw new InvalidDataException(Ui("source 请选择 window 或 display。"))
                };
                if(choices.Count==0)throw new InvalidDataException(Ui("没有可用录制对象。"));
                var choice=SelectBox(Ui("仅本机显示可选对象"),choices.Select(c=>c.Name).ToArray(),-1);choice.Width=396;
                var box=new ContentDialog{XamlRoot=_root.XamlRoot,Title=Ui("选择录制对象"),Content=choice,
                    PrimaryButtonText=Ui("准备用此画面"),CloseButtonText=Ui("取消"),IsPrimaryButtonEnabled=false};
                choice.SelectionChanged+=(_,_)=>box.IsPrimaryButtonEnabled=choice.SelectedIndex>=0;
                _dialog=true;
                try
                {
                    if(await box.ShowAsync().AsTask(token)!=ContentDialogResult.Primary||choice.SelectedIndex<0)
                        throw new InvalidOperationException(Ui("用户已取消。"));
                }
                finally{_dialog=false;}
                _armPlan=new(Guid.NewGuid().ToString("N"),choices[choice.SelectedIndex],Environment.TickCount64+120000,owner);
                return new{planId=_armPlan.Id,expiresIn=120,source=kind,requiresConfirmation=true};
            }
            case "recording_start":
            {
                var plan=_armPlan;
                if(plan==null||plan.Owner!=owner||plan.Id!=Str("planId")||plan.Expires<Environment.TickCount64)
                    throw new InvalidOperationException(Ui("请先让用户重新选择录制对象。"));
                _armPlan=null;
                var bar=AgentBar();
                var message=bar.AgentCaptureSettings(plan.Target);
                await ConfirmMediaAsync(Ui("允许这一次录制？"),message,token);
                token.ThrowIfCancellationRequested();
                if(plan.Expires<Environment.TickCount64)throw new InvalidOperationException(Ui("录制计划已过期。"));
                _agentRecording=(Guid.NewGuid().ToString("N"),bar.AgentStart(plan.Target,message,_project==null?"":AppStorage.StorePath(_project)),owner);
                goto case "recording_status";
            }
            case "recording_status":
            case "recording_control":
            {
                if(_agentRecording is not {} record||record.Owner!=owner||_assistedRecorder?.AgentAvailable!=true||
                   _assistedRecorder.TakeNumber!=record.Generation)
                {
                    if(name=="recording_control")throw new InvalidOperationException(Ui("本连接没有正在录制的会话。"));
                    return new{phase="idle"};
                }
                if(Str("recordingId",name=="recording_control"?"":record.Id)!=record.Id)
                    throw new InvalidDataException(Ui("录制编号已变化。"));
                return _assistedRecorder.AgentCommand(name=="recording_status"?"status":Str("action"),record.Id,record.Generation);
            }
            default:throw new InvalidDataException(Ui("未启用此工具。"));
        }
    }

    private readonly Guid _inlineSession=Guid.NewGuid();
    private async Task<object> VideoStatus(Guid owner,string name,JsonElement p,CancellationToken token)
    {
        var id=p.GetProperty("exportId").GetString()??"";
        if(!_exportOwners.TryGetValue(id,out var caller)||owner!=caller)
            throw new InvalidDataException(Ui("请使用本次连接的导出编号。"));
        if(name=="video_export_cancel")return _videoJobs.Cancel(id);
        double wait=p.TryGetProperty("waitSeconds",out var value)?Math.Clamp(value.GetDouble(),0,10):0;
        return await _videoJobs.Wait(id,TimeSpan.FromSeconds(wait),token);
    }

    private async Task<object> AgentVideo(Guid owner,EditSnapshot state,string name,JsonElement p,
        Dictionary<Guid,VideoAsset> assets,Dictionary<Guid,StudioTrack> tracks,CancellationToken token)
    {
        if(name!="video_export")return await VideoStatus(owner,name,p,token);
        if(_exportCancel!=null||_take!=null||_dialog||_assistedRecorder?.AgentBusy==true)
            throw new InvalidOperationException(Ui("已有录制或导出任务。"));
        int rate=p.TryGetProperty("fps",out var fps)?fps.GetInt32():OutputRate;
        int height=p.TryGetProperty("resolution",out var res)?res.GetInt32():1080;
        var codec=p.TryGetProperty("codec",out var enc)?enc.GetString() switch{"h264"=>ExportCodec.H264,"hevc"=>ExportCodec.Hevc,
            _=>throw new InvalidDataException(Ui("请选择 h264 或 hevc。"))}:ExportCodec.H264;
        if(rate is not (30 or 60)||height is not (720 or 1080 or 2160))throw new InvalidDataException(Ui("视频规格需 720、1080 或 2160p，30 或 60 fps。"));
        string file=SafeName(p.TryGetProperty("name",out var title)?title.GetString()??"BaiCut":_name+Ui(" 剪辑"));
        string folder=_folder;
        await ConfirmMediaAsync(Ui("导出助手方案到本机？"),UiF($"{file}.mp4 · {height}p · {rate} fps · {codec}\n{folder}\n将导出当前草稿，保留工程与原文件。"),token);
        token.ThrowIfCancellationRequested();
        PausePlayback();StopRender();
        var videos=new Dictionary<Guid,VideoAsset>(assets);
        var layers=new Dictionary<Guid,StudioTrack>(tracks);
        var cache=_useSegments?CacheSettings:null;
        var job=_videoJobs.Start(async (progress,cancel)=>
        {
            using var stop=_exportCancel=CancellationTokenSource.CreateLinkedTokenSource(cancel);
            var cancelButton=Word(Ui("取消助手导出"),Ui("停止本轮视频导出"),()=>stop.Cancel(),126,height:30,fill:Well);
            cancelButton.HorizontalAlignment=HorizontalAlignment.Right;cancelButton.VerticalAlignment=VerticalAlignment.Top;
            cancelButton.Margin=new Thickness(0,49,20,0);Put(_root,cancelButton);Grid.SetRowSpan(cancelButton,4);
            Canvas.SetZIndex(cancelButton,20);
            try
            {
                var path=await EditorMedia.Export(state,videos,height,rate,folder,file,progress,stop.Token,layers,codec,cache:cache);
                Notify(Ui("已导出 ")+Path.GetFileName(path));return path;
            }
            catch(OperationCanceledException){Notify(Ui("已取消助手导出。"));throw;}
            catch(Exception ex){Notify(Ui("导出失败。")+ex.Message);throw;}
            finally{_root.Children.Remove(cancelButton);_exportCancel=null;}
        });
        if(_exportOwners.Count>=16)_exportOwners.Remove(_exportOwners.Keys.First());
        _exportOwners[job.ExportId]=owner;
        return job;
    }

    private async Task ConfigureWorkspace()
    {
        if(_workspaceBridge!=null){await DisconnectWorkspace(true);return;}
        if(Working||_dialog||_loading)return;
        _dialog=true;PausePlayback();
        try
        {
            Guid id=Guid.NewGuid();
            var panel=Rail(10,true);panel.Width=415;
            panel.Children.Add(Tip(Ui("仅将配置交给你信任的本机助手。可读取时间线、点击、字幕和转写。工程改动先放入副本，录制和导出仍需你确认。")));
            var mode=SelectBox(Ui("连接方式"),[Ui("当前窗口 · 断开后失效"),Ui("独立启动 · 保留配置，每次确认")],0);
            panel.Children.Add(mode);
            var field=new TextBox{IsReadOnly=true,TextWrapping=TextWrapping.Wrap,MaxHeight=140};panel.Children.Add(field);
            void Update()=>field.Text=AssistantLanguage.Serialize(new{mcpServers=new{baicut=new{type="stdio",command=Environment.ProcessPath,
                args=mode.SelectedIndex==0?new[]{"--baicut-mcp",id.ToString("N")}:new[]{"--baicut-mcp"}}}});
            mode.SelectionChanged+=(_,_)=>Update();Update();
            panel.Children.Add(Tip(Ui("独立模式下，助手调用 app_launch 时打开剪辑器。当前窗口模式通过顶部连接条审阅修改或断开。")));
            var box=new ContentDialog{XamlRoot=_root.XamlRoot,Title=Ui("连接外部助手"),Content=panel,PrimaryButtonText=Ui("复制配置并启用"),CloseButtonText=Ui("取消")};
            if(await box.ShowAsync()!=ContentDialogResult.Primary)return;
            var data=new DataPackage();data.SetText(field.Text);Clipboard.SetContent(data);
            if(mode.SelectedIndex==0){DropPlan();_runs.Clear();BeginWorkspace(id,true);}
            Notify(Ui("连接配置已复制。"));
        }
        catch(Exception e){Notify(e.Message);}
        finally{_dialog=false;}
    }
}
