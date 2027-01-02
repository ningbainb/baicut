using System.Text.Json;
using BaiCut.Core;
using BaiCut.Intelligence;
using BaiCut.Media.Windows;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Windows.Media.Editing;
using Windows.Storage.Streams;

namespace BaiCut.Desktop;

internal sealed partial class EditorWindow
{
    private sealed partial class CreationBoard
    {
        private sealed record Connection(string Name,VideoApi Api);
        private sealed record Job(string Project,string Id,string Address,string Canvas,string Node="",string Resource="");
        private string _idea="",_dreamModel="",_dreamCanvas="",_apiKey="",_serviceName="";
        private VideoApi _api=new("","");
        private int _seconds=5;
        private static string Profiles=>Path.Combine(BoardStore.Home,"sources.json");
        private static string Jobs=>Path.Combine(BoardStore.Home,"jobs.json");

        private static TextBox Field(string title,string value,string example,int max=300,bool multiline=false)=>
            new(){Header=title,Text=value,PlaceholderText=example,MaxLength=max,FontFamily=InterfaceStyle.TextFace,
                FontSize=13,CornerRadius=new(8),TextWrapping=multiline?TextWrapping.Wrap:TextWrapping.NoWrap,
                AcceptsReturn=multiline,MinHeight=multiline?84:32,MaxHeight=multiline?160:62};

        private async Task<ContentDialogResult> Panel(string title,FrameworkElement content,string action,string? secondary=null,string? cancel=null)
        {
            if(!Alive||e._dialog)return ContentDialogResult.None;
            e._dialog=true;
            var view=new ContentDialog{Title=title,Content=content,XamlRoot=Root.XamlRoot,PrimaryButtonText=action,
                SecondaryButtonText=secondary??"",CloseButtonText=cancel??Ui("取消")};
            try{return await e.ShowSheet(view);}
            finally{e._dialog=false;}
        }

        private async Task Sources()
        {
            if(!Alive||Busy||e._dialog)return;
            PausePart();e.PausePlayback();
            try
            {
                var choices=Rail(7,true);choices.Width=396;
                choices.Children.Add(Tip(Ui("原片保存在本机。只有点击确认，才会联系选中的服务。")));
                int action=-1;
                var dlg=new ContentDialog{XamlRoot=Root.XamlRoot,Title=Ui("添加素材"),Content=e.SheetBody(choices),CloseButtonText=Ui("关闭")};
                void Option(string icon,string title,string detail,int i)
                {
                    var row=Matrix([35,-1,23],[26,21]);row.Margin=new(11,5,7,5);
                    var picture=Put(row,Mark(icon,21,AccentBlue));Grid.SetRowSpan(picture,2);
                    Put(row,Copy(title,13.5,Text,630),1);Put(row,Copy(detail,11.5,Sub),1,1);
                    var arrow=Put(row,Mark("right",14,Sub),2);Grid.SetRowSpan(arrow,2);
                    var b=ActionKey(row,title,()=>{action=i;dlg.Hide();},0,58,Well,10);
                    b.HorizontalContentAlignment=HorizontalAlignment.Stretch;choices.Children.Add(b);
                }
                Option("folder",Ui("本机素材"),Ui("导入作者提供的视频、图片或音频"),0);
                Option("sparkle",Ui("本机 Agent"),CodexCatalog.Label(e._options)+Ui("  ·  写分镜或补镜提示词"),1);
                Option("sliders",Ui("视频 API"),Ui("通用 JSON 接口  ·  自定义字段与进度查询"),2);
                Option("media",Ui("即梦画布"),Ui("可选本机 CLI  ·  先询价，零积分才可提交"),3);
                Option("export",Ui("媒体直链"),Ui("查看来源后再下载，支持图片和声音"),4);
                var recent=BoardStore.Read<Job[]>(Jobs,[]).Where(j=>BoardStore.Same(j.Project,key)).Take(12).ToArray();
                if(recent.Length!=0)
                {
                    choices.Children.Add(Copy(Ui("最近任务"),12,Sub,620));
                    for(int i=0;i<recent.Length;i++)
                    {
                        var job=recent[i];
                        string caption=job.Canvas!=""?Ui("即梦画布"):VideoApi.Link(job.Address).Host;
                        Option("repeat",caption,(job.Id==""?Ui("继续询价  ·  ")+job.Node:Ui("查进度  ·  ")+job.Id),5+i);
                    }
                }
                e._dialog=true;
                try{await e.ShowSheet(dlg);}finally{e._dialog=false;}
                if(!Alive||action<0)return;
                if(Program.Inspect!=null&&action>0)throw new InvalidOperationException(Ui("检查模式不连接外部服务。"));
                if(action==0)await PickFiles();
                else if(action==1)await WriteIdea();
                else if(action==2)await ApiDialog(null);
                else if(action==3)await Jimeng(null);
                else if(action==4)
                {
                    string? link=await Ask(Ui("直接下载地址"),"",8192);
                    if(!string.IsNullOrWhiteSpace(link))await Receive(new(Download:VideoApi.Link(link)));
                }
                else
                {
                    var job=recent[action-5];
                    if(job.Canvas!="")await Jimeng(job);else await ApiDialog(job);
                }
            }
            catch(OperationCanceledException){if(Alive)e.Notify(Ui("已停止等待。可在最近任务中查询已提交的任务。"));}
            catch(Exception ex){if(Alive)e.Notify(ex is HttpRequestException?Ui("素材服务连接失败，没有自动重试。"):ex.Message);}
        }

        private async Task<T> Work<T>(string title,Func<CancellationToken,Task<T>> run)
        {
            if(!Alive||e._dialog)throw new OperationCanceledException();
            using var stop=CancellationTokenSource.CreateLinkedTokenSource(_cancel.Token);
            var body=Rail(10,true);body.Width=357;
            body.Children.Add(new ProgressBar{IsIndeterminate=true,Height=5});
            body.Children.Add(Tip(title==Ui("正在本机打包剪辑")?Ui("只在本机处理，取消后删除临时文件。"):Ui("关闭仅停止本机等待。已经受理的云端任务可能仍会继续。")));
            var dialog=new ContentDialog{XamlRoot=Root.XamlRoot,Title=title,CloseButtonText=Ui("停止等待"),Content=body};
            bool done=false;
            dialog.Closing+=(_,_)=>{if(!done)stop.Cancel();};
            e._dialog=true;
            var wait=e.ShowSheet(dialog);
            try{return await run(stop.Token);}
            finally{done=true;dialog.Hide();try{await wait;}finally{e._dialog=false;}}
        }

        private async Task WriteIdea()
        {
            var provider=e._options;
            var content=Rail(10,true);content.Width=394;
            content.Children.Add(Copy(CodexCatalog.Label(provider),14,Text,630));
            var brief=Field(Ui("告诉助手你想拍什么"),_idea,Ui("例如，帮我写一个从桌面切到产品特写的 5 秒镜头"),4000,true);
            content.Children.Add(brief);
            content.Children.Add(Tip(Ui("只将上面这段文字发送给已选助手，不传工程、视频、音频或路径。助手可能使用账号额度。")));
            var choice=await Panel(Ui("分镜助手"),content,Ui("发送这段文字"),Ui("更换助手"));
            _idea=brief.Text;
            if(choice==ContentDialogResult.Secondary){await e.AISettings();if(Alive)await WriteIdea();return;}
            if(choice!=ContentDialogResult.Primary||string.IsNullOrWhiteSpace(_idea))return;
            string answer=await Work(Ui("正在写补镜提示词"),token=>ModelClient.Request(provider,
                new("你是创作者的分镜助手。将要求改写成一段简短可直接使用的视频提示词。给出景别、动作、运镜、时长和衔接。只返回文本，不使用工具，不执行命令。",_idea,800,false),token));
            var result=Rail(9,true);result.Width=390;
            var text=Field(Ui("可以继续修改"),answer[..Math.Min(4000,answer.Length)],"",4000,true);
            result.Children.Add(text);result.Children.Add(Tip(Ui("不会自动调用视频服务。可保存为便签，或在补镜时使用这段提示词。")));
            var decision=await Panel(Ui("助手建议"),result,Ui("存为便签"),Ui("带到补镜"));
            if(decision==ContentDialogResult.None)return;
            _idea=text.Text;
            if(decision==ContentDialogResult.Primary){Unfocus();await Note(null,_idea);}
            else await Sources();
        }

        private void RememberJob(Job receipt)
        {
            var list=BoardStore.Read<Job[]>(Jobs,[]);
            var next=list.Where(t=>!BoardStore.Same(t.Project,key)||t.Address!=receipt.Address||t.Canvas!=receipt.Canvas||
                (receipt.Node!=""?receipt.Node!=t.Node:receipt.Id!=t.Id)).Prepend(receipt).Take(128).ToArray();
            BoardStore.Commit(Jobs,next);
        }

        private async Task ApiDialog(Job? previous)
        {
            var stored=BoardStore.Read<Connection[]>(Profiles,[]);
            var profile=stored.FirstOrDefault(p=>p.Api.Endpoint==previous?.Address);
            var chosen=previous==null||previous.Address==_api.Endpoint?_api:profile?.Api??new VideoApi(previous.Address,"");
            var form=Rail(9,true);form.Width=410;
            var address=Field(Ui("提交地址"),chosen.Endpoint,"https://example.com/v1/videos",768);
            var model=Field(Ui("模型标识"),chosen.Model,Ui("按服务填写"),160);
            var service=Field(Ui("名称"),previous==null?_serviceName:profile?.Name??"",Ui("例如，我的视频服务"),64);
            var token=new PasswordBox{Header=Ui("Bearer 密钥 · 仅本次打开创作板有效"),Password=chosen.Endpoint==_api.Endpoint?_apiKey:"",
                FontSize=13,MaxLength=2048};
            var prompt=Field(Ui("提示词"),_idea,Ui("描述镜头内容与运镜"),4000,true);
            var seconds=Field(Ui("时长（秒）"),_seconds.ToString(),"5",3);
            var fields=Field(Ui("POST 请求模板"),chosen.Template,VideoApi.Default,16384,true);
            var output=Field(Ui("视频链接字段"),chosen.ResultPath,"data.0.url");
            var id=Field(Ui("任务编号字段"),chosen.JobPath,"data.id");
            var status=Field(Ui("GET 查询路径"),chosen.StatusPath,Ui("留空为提交地址/$id"));
            var state=Field(Ui("任务状态字段"),chosen.StatePath,"data.status");
            address.TextChanged+=(_,_)=>{if(address.Text!=_api.Endpoint)token.Password="";};
            if(previous==null)
            {
                Button list=null!;
                list=Choice(Ui("选择已保存的接口或模板"),Ui("恢复本机接口"),()=>
                {
                    void Fill(string name,VideoApi api)
                    {
                        service.Text=name;address.Text=api.Endpoint;model.Text=api.Model;
                        fields.Text=api.Template;output.Text=api.ResultPath;id.Text=api.JobPath;
                        status.Text=api.StatusPath;state.Text=api.StatePath;token.Password="";
                    }
                    var options=stored.Select(p=>(p.Name,(Action)(()=>Fill(p.Name,p.Api)))).ToList();
                    options.Add((Ui("通用 JSON"),()=>Fill("",new("",""))));
                    options.Add((Ui("火山方舟 · 视频任务"),()=>Fill(Ui("方舟视频"),
                        new("https://ark.cn-beijing.volces.com/api/v3/contents/generations/tasks","",VideoApi.Ark))));
                    e.Menu(list,options);
                },height:33);
                form.Children.Add(list);form.Children.Add(service);
            }
            else address.IsReadOnly=true;
            form.Children.Add(address);form.Children.Add(token);
            if(previous==null)
            {
                form.Children.Add(model);form.Children.Add(prompt);form.Children.Add(seconds);
                form.Children.Add(Tip(Ui("只发送模板填写的字段。$prompt、$model 和 $seconds 分别替换为文字、模型名和数字。模板里不要放密钥。")));
            }
            else form.Children.Add(Tip(Ui("只查询一次任务 ")+previous.Id));
            var mapping=Rail(7,true);
            if(previous==null)mapping.Children.Add(fields);
            mapping.Children.Add(status);mapping.Children.Add(output);mapping.Children.Add(id);mapping.Children.Add(state);
            mapping.Children.Add(Tip(Ui("常用返回格式可留空。嵌套字段使用点号，数组从 0 开始。")));
            form.Children.Add(new Expander{Header=Ui("字段映射和请求模板"),Content=mapping,HorizontalAlignment=HorizontalAlignment.Stretch,
                HorizontalContentAlignment=HorizontalAlignment.Stretch});
            form.Children.Add(Tip(Ui("仅发送文字，不发送本机文件。第三方 API 可能收费。")));
            var action=await Panel(Ui("视频 API"),e.SheetBody(form),previous==null?Ui("查看请求"):Ui("查询一次"),previous==null?Ui("仅保存接口"):null);
            if(action==ContentDialogResult.None)return;
            var api=new VideoApi(address.Text.Trim(),model.Text.Trim(),fields.Text.Trim(),output.Text.Trim(),id.Text.Trim(),status.Text.Trim(),state.Text.Trim());
            var uri=VideoApi.Link(api.Endpoint);
            if(uri.Query!=""||uri.Fragment!="")throw new InvalidDataException(Ui("请使用不含查询参数的地址，密钥放在单独输入框。"));
            api.Status("test");
            _api=api;_serviceName=service.Text.Trim();_apiKey=token.Password;
            _idea=prompt.Text;
            if(action==ContentDialogResult.Secondary)
            {
                api.Body("test",5);
                string name=_serviceName.Length==0?uri.Host:_serviceName;
                BoardStore.Commit(Profiles,stored.Where(p=>p.Name!=name).Prepend(new Connection(name,api)).Take(32).ToArray());
                e.Notify(Ui("已保存接口模板，未发送请求。"));return;
            }
            if(previous==null)
            {
                if(!int.TryParse(seconds.Text,out _seconds))throw new InvalidDataException(Ui("请填写时长。"));
                string payload=api.Body(_idea,_seconds);
                var check=Rail(10,true);check.Width=398;
                check.Children.Add(Tip(api.Endpoint));check.Children.Add(new TextBox{Text=payload,TextWrapping=TextWrapping.Wrap,
                    IsReadOnly=true,AcceptsReturn=true,MaxHeight=202,FontSize=12});
                check.Children.Add(Tip(Ui("本次只提交一次。服务可能计费，视频生成后由你决定是否下载。")));
                if(await Panel(Ui("确认视频请求"),check,Ui("确认提交一次"))!=ContentDialogResult.Primary)return;
            }
            var receipt=await Work(Ui("正在连接视频服务"),cancel=>api.Send(_idea,_seconds,_apiKey,previous?.Id??"",cancel));
            if(receipt.Job!="")RememberJob(new(key,receipt.Job,api.Endpoint,""));
            await Receive(receipt);
        }

        private async Task Jimeng(Job? old)
        {
            if(await Task.Run(Dreamina.Find)==null)
            {
                var form=Rail(9,true);form.Width=379;
                form.Children.Add(Tip(Ui("未找到即梦画布 CLI。可按官方指引安装并登录，或继续使用本机素材和其他接口。BaiCut 不会自动安装。")));
                if(await Panel(Ui("即梦画布"),form,Ui("打开官方指引"))==ContentDialogResult.Primary)
                    await Windows.System.Launcher.LaunchUriAsync(new("https://jimeng.jianying.com/tutorials/canvas-cli"));
                return;
            }
            if(old is {Id.Length:>0})
            {
                var ticket=old.Resource.Length>0?new MediaReceipt(old.Id,Resource:old.Resource,Project:old.Canvas):
                    await Work(Ui("正在查询即梦任务"),t=>Dreamina.Query(old.Canvas,old.Id,t));
                if(ticket.Resource!="")RememberJob(old with{Resource=ticket.Resource});
                await Receive(ticket);return;
            }
            string project=old?.Canvas??_dreamCanvas;
            string node=old?.Node??"";
            if(node=="")
            {
                var form=Rail(9,true);form.Width=404;
                var canvas=Field(Ui("即梦画布 ID"),project,Ui("留空会在当前已登录空间新建 BaiCut 画布"),120);
                var model=Field(Ui("视频模型 ID"),_dreamModel,Ui("按即梦画布 CLI 列表填写"),128);
                var prompt=Field(Ui("提示词"),_idea,Ui("例如，山谷穿云，镜头缓慢向前推进"),4000,true);
                var seconds=Field(Ui("时长（秒）"),_seconds.ToString(),"5",3);
                form.Children.Add(canvas);form.Children.Add(model);
                using var stop=new CancellationTokenSource();
                Button list=null!;
                list=Word(Ui("查询即梦视频模型"),Ui("仅查询模型列表，可能联网"),async ()=>
                {
                    list.IsEnabled=false;
                    try
                    {
                        var rows=await Dreamina.Models(stop.Token);
                        if(list.IsLoaded)e.Menu(list,rows.Select(m=>(m.Name+"  ·  "+m.Id,(Action)(()=>model.Text=m.Id))));
                    }
                    catch(Exception){if(!stop.IsCancellationRequested)model.PlaceholderText=Ui("无法读取，请检查登录状态。");}
                    finally{list.IsEnabled=true;}
                },0,fill:Well);
                form.Children.Add(list);form.Children.Add(prompt);form.Children.Add(seconds);
                var part=Node(_focused)?.Part;
                var send=new CheckBox{Content=Ui("附带入点这一帧（不上传声音或整段视频）"),FontSize=12,IsChecked=false};
                if(part!=null&&part.Media.Kind is not (BoardKind.Audio or BoardKind.Photo)&&!_hidden.Contains(part.Media.Path))form.Children.Add(send);
                form.Children.Add(Tip(Ui("会在即梦保存云端草稿并询价。只有明确报价为 0 积分，才会显示提交按钮。")));
                var choice=await Panel(Ui("即梦补镜"),e.SheetBody(form),Ui("保存草稿并询价"));
                stop.Cancel();
                if(choice!=ContentDialogResult.Primary)return;
                project=_dreamCanvas=canvas.Text.Trim();_dreamModel=model.Text.Trim();_idea=prompt.Text.Trim();
                if(!int.TryParse(seconds.Text,out _seconds)||_seconds is <1 or >600||_idea.Length==0||_dreamModel.Length==0)
                    throw new InvalidDataException(Ui("请填写模型标识、提示词和时长。"));
                if(project!="")VideoApi.Identifier(project);
                node=await Work(Ui("正在保存即梦草稿"),async t=>
                {
                    string? still=null;
                    try
                    {
                        if(send.IsChecked==true&&part!=null)
                        {
                            var source=await VideoAsset.Load(part.Media.Path);
                            var fit=new CaptureSize(1280,720).Fit(source.Width,source.Height);
                            using var thumb=await source.Original().GetThumbnailAsync(EditSession.Time(part.In),fit.Width,fit.Height,VideoFramePrecision.NearestFrame);
                            still=Path.Combine(Path.GetTempPath(),"BaiCut-"+Guid.NewGuid().ToString("N")+".jpg");
                            await using var f=new FileStream(still,FileMode.CreateNew,FileAccess.Write,FileShare.None,65536,true);
                            using var input=thumb.AsStreamForRead();
                            await input.CopyToAsync(f,t);
                        }
                        if(project=="")project=_dreamCanvas=await Dreamina.Project(t);
                        return await Dreamina.Draft(project,_dreamModel,_idea,_seconds,still,t);
                    }
                    finally{if(still!=null&&File.Exists(still))File.Delete(still);}
                });
                RememberJob(new(key,"","",project,node));
            }
            if(!await Work(Ui("正在查询积分"),t=>Dreamina.Quote(project,node,t)))
            {e.Notify(Ui("未确认是零积分，保留云端草稿，没有提交。"));return;}
            var check=Rail(10,true);check.Width=369;
            check.Children.Add(Tip(Ui("即梦本次报价为 0 积分。只提交这份草稿，不自动下载。")));
            check.Children.Add(Tip(Ui("画布 ")+project+"\n"+Ui("节点 ")+node));
            if(await Panel(Ui("提交到即梦？"),check,Ui("提交一次"))!=ContentDialogResult.Primary)return;
            string id=Guid.NewGuid().ToString();
            RememberJob(new(key,id,"",project,node));
            await Work(Ui("正在提交即梦任务"),async token=>{await Dreamina.Submit(project,node,id,token);return true;});
            e.Notify(Ui("已提交，可在「添加素材 → 最近任务」按需查询。"));
        }

        private async Task Receive(MediaReceipt ticket)
        {
            if(ticket.Download==null&&ticket.Resource.Length==0)
            {
                if(ticket.Job.Length==0)throw new InvalidDataException(Ui("服务没有提供任务编号或下载链接。"));
                e.Notify(Ui("已保留任务。稍后在「添加素材 → 最近任务」查询。")+" "+ticket.State);return;
            }
            var body=Rail(10,true);body.Width=378;
            body.Children.Add(Copy(ticket.Download?.Authority??Ui("即梦画布"),15,Text,640));
            body.Children.Add(Tip(Ui("只下载这份媒体到工程素材目录。下载后放到创作板，不会覆盖时间线或原文件。")));
            if(ticket.Download!=null)body.Children.Add(Tip(ticket.Download.GetLeftPart(UriPartial.Path)));
            if(await Panel(Ui("保存到本机？"),body,Ui("下载并放到板上"),cancel:Ui("暂不下载"))!=ContentDialogResult.Primary)return;
            var folder=ProjectMediaFolder(e._folder);
            string result=await Work(Ui("正在下载素材"),t=>ticket.Download!=null?
                VideoApi.Download(ticket.Download,folder,t):Dreamina.Download(ticket,folder,t));
            await Import([result],generated:true);
        }
    }
}
