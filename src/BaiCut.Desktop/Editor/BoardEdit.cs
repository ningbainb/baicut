using System.Text.Json;
using BaiCut.Core;
using BaiCut.Media.Windows;
using Microsoft.UI.Xaml.Controls;

namespace BaiCut.Desktop;

internal sealed partial class EditorWindow
{
    private sealed partial class CreationBoard
    {
        private static string? Side(string path,string extension)
        {
            var f=new FileInfo(Path.ChangeExtension(path,extension));
            return f.Exists&&!f.Attributes.HasFlag(FileAttributes.ReparsePoint)?f.FullName:null;
        }

        private static string? Camera(string path)=>Side(path,".camera.mov")??Side(path,".camera.mp4");
        private static bool Stems(string path)=>Side(path,".mic.m4a")!=null&&Side(path,".system.m4a")!=null;

        private void TimelineChanged(long position,bool history=true)
        {
            if(history)Remember(null);
            e.PausePlayback();
            e._position=Math.Clamp(position,0,Math.Max(0,e.Edit.Duration-1));
            e._cueId=null;e._chosenLayer=null;e._rangeAnchor=null;e.ClearGroup();
            e._session!.Select(e.Edit.Find(e._position));
            e.QueueRecovery();e.UpdateSaveLabel();
            IndexProject();ReadShots();ResetCards();FillDrawer();Story();RefreshButtons();
            if(_expanded)
            {
                ShowInspector();
                e.UpdateEditor();_=e.RebuildPreview();
            }
        }

        internal static async Task<(List<LayerClip> Layers,Dictionary<Guid,StudioTrack> Files,double Volume)> PartTracks(
            EditorWindow e,BoardPart part,VideoAsset source,StoryShot? shot,long at,long length,bool keep)
        {
            var layers=new List<LayerClip>();
            var files=new Dictionary<Guid,StudioTrack>();
            double volume=part.Sound&&!keep?1:0;

            async Task Sound(string path,LayerType type,long pos,long offset,long duration,double gain)
            {
                var track=files.Concat(e._tracks).FirstOrDefault(p=>p.Value.Kind==type&&BoardStore.Same(p.Value.Source,path));
                var asset=track.Value??await StudioTrack.Load(path,type);
                long size=Math.Min(duration,asset.Duration-offset);
                if(size<=0)return;
                var id=Guid.NewGuid();
                if(track.Value==null)files.Add(id,asset);
                layers.Add(new LayerClip(id,type,pos,size,offset,gain){SharedSource=track.Value!=null?track.Key:null});
            }
            if(keep&&shot is {} previous)
            {
                for(int i=previous.First;i<previous.Next;i++)
                {
                    var old=e.Edit.Clips[i];var original=e._assets[old.SourceId];
                    if(old.Volume>0&&original.HasAudio)
                        await Sound(original.Path,LayerType.Audio,at+e.Edit.At(i)-previous.Start,old.Start,old.Length,old.Volume);
                }
            }
            else if(part.Sound&&!part.Mic&&Stems(source.Path))
            {
                await Sound(Path.ChangeExtension(source.Path,".system.m4a"),LayerType.SystemSound,at,part.In,length,1);
                volume=0;
            }
            if(part.Camera&&Camera(source.Path) is {} movie&&Side(source.Path,".camera.json") is {} sync&&new FileInfo(sync).Length<=2048)
            {
                var data=JsonSerializer.Deserialize<CameraSync>(await File.ReadAllTextAsync(sync),JsonSerializerOptions.Web);
                if(data is {Offset:>=0,ScreenLength:>0}&&Math.Abs(data.ScreenLength-source.Duration)<=9000)
                {
                    var video=await StudioTrack.Load(movie,LayerType.Video);var id=Guid.NewGuid();
                    long offset=checked(data.Offset+part.In);
                    long size=Math.Min(length,video.Duration-offset);
                    if(size>=EditSession.Minimum)
                    {
                        files.Add(id,video);
                        layers.Add(new LayerClip(id,LayerType.Video,at,size,offset,0,29,96,47)
                            {Portrait=PortraitStyle.Recorded(data.Shape,data.Background)});
                    }
                }
            }
            return (layers,files,volume);
        }

        private async Task<bool> ApplyPart(BoardPart part,bool adopt=false,bool keep=false,bool append=false)
        {
            if(Busy||!Alive||e._dialog||e._loading||e.Working||e.Ready&&!e.CanWrite(true,false))return false;
            var shot=append?null:Target;
            if(adopt&&shot==null)return false;
            long at=adopt?shot!.Value.Start:shot?.End??e._session?.Current.Duration??0;
            long length=adopt?shot!.Value.Length:part.Out-part.In;
            if(length<=0||length>part.Out-part.In)
            {e.Notify(Ui("选段短于目标镜头，请重新选择范围。"));return false;}
            var media=part.Media;
            var before=e._session?.Current;
            _busy=true;
            try
            {
                if(media.Kind==BoardKind.Audio)
                {
                    if(!e.Ready||adopt){e.Notify(Ui("请先加入一段画面，再为镜头配音。"));return false;}
                    long head=shot?.Start??e._position;
                    var audio=await StudioTrack.Load(media.Path,LayerType.Audio);
                    long amount=Math.Min(length,Math.Min(audio.Duration-part.In,e.Edit.Duration-head));
                    if(!Alive||amount<1||before!=e.Edit)return false;
                    Guid id=Guid.NewGuid();
                    if(!e._session!.SetLayer(new(id,LayerType.Audio,head,amount,part.In,.8)))return false;
                    e._tracks.Add(id,audio);Unfocus();TimelineChanged(head);
                    return true;
                }
                if(_hidden.Contains(media.Path)){e.Notify(Ui("原片包含局部遮挡，请在精剪中调整。"));return false;}
                VideoAsset? source=e._assets.Values.FirstOrDefault(a=>BoardStore.Same(a.Path,media.Path));
                if(source==null&&e._assets.Count>=512)throw new InvalidDataException(Ui("项目已达到素材上限。"));
                if(source==null)
                {
                    source=media.Kind==BoardKind.Photo?
                        await StillMaker.MakeAsync(media.Path,ProjectMediaFolder(e._folder),_cancel.Token):
                        await VideoAsset.Load(media.Path);
                }
                if(!Alive)return false;
                if(!adopt&&part.Out==media.Duration&&Math.Abs(source.Duration-part.Out)<=3000)length=source.Duration-part.In;
                if(part.In+length>source.Duration||length<1)throw new IOException(Ui("原片长度已变化，请重新选段。"));
                var marks=e._assets.ContainsKey(source.Id)?null:e.ReadMarkers(source);
                var pointer=part.Pointer?source.Pointer?.Default:null;
                var (layers,files,volume)=await PartTracks(e,part,source,shot,at,length,keep);
                if(!Alive||before!=e._session?.Current)return false;
                if(e._session==null)
                {
                    if(e._projectSetup is not {} setup)return false;
                    var first=new EditClip(Guid.NewGuid(),source.Id,part.In,length,volume){Pointer=pointer};
                    e._session=new EditSession(new Dictionary<Guid,long>{{source.Id,source.Duration}},[first],
                        new(setup.Aspect,0,0){RatioWidth=setup.Width,RatioHeight=setup.Height},layers,marks:marks);
                    e._savedState=null;
                }
                else
                {
                    bool success=adopt?
                        e._session.AdoptShot(shot!.Value,source.Id,source.Duration,part.In,length,keep,pointer,volume,layers,marks):
                        e._session.InsertShot(shot,source.Id,source.Duration,part.In,length,pointer,volume,layers,marks);
                    if(!success)throw new InvalidDataException(Ui("镜头已变化、包含隐私遮挡或超出工程容量，未更改。"));
                    Remember(null);
                }
                foreach(var pair in files)e._tracks.Add(pair.Key,pair.Value);
                if(e._assets.TryAdd(source.Id,source))e.ReadFocus(source);
                if(adopt){_audition=null;StopPart();ShowOriginal(false);}
                else Unfocus();
                TimelineChanged(at,false);
                return true;
            }
            catch(Exception ex){if(Alive)e.Notify(Ui("无法放入时间线。")+ex.Message);return false;}
            finally{_busy=false;}
        }

        private void EditShot(StoryShot shot,ShotNote note)
        {
            var notes=new Dictionary<Guid,ShotNote>(_page.Notes){[shot.Id]=note};
            Change(_page with{Notes=notes});Story();
            if(_expanded)ShowInspector();
        }

        private void AddAlternative(BoardPart part)
        {
            if(Target is not {} shot||part.Media.Kind==BoardKind.Audio)return;
            var info=Info(shot);
            if(info.Alternatives.Length>=40){e.Notify(Ui("单个镜头最多保留 40 个备选。"));return;}
            if(!info.Alternatives.Contains(part))EditShot(shot,info with{Alternatives=[..info.Alternatives,part]});
            Unfocus();Expand(true,false);Audition(part);
        }

        private void Reorder(int from,int to)
        {
            if(Busy||_audition!=null||from<0||from>=_shots.Length||to<0||to>=_shots.Length||!e.CanWrite(true,false))return;
            try
            {
                if(!e._session!.MoveShot(_shots[from],to))return;
                TimelineChanged(e.Edit.At(e._session.Selected));
            }
            catch(Exception ex){e.Notify(ex.Message);}
        }

        private void RemoveShot(StoryShot shot)
        {
            if(Busy||_audition!=null||!e.CanWrite(true,false))return;
            var selected=new TimelineSelection();
            for(int i=shot.First;i<shot.Next;i++)selected.Primary.Add(e.Edit.Clips[i].Id);
            if(e._session!.DeleteSelection(selected))TimelineChanged(shot.Start);
            else e.Notify(Ui("至少保留一个镜头。"));
        }

        private string Version=>_index.Versions.Find(v=>BoardStore.Same(v.Key,key))?.Name??Ui("主版");
        private IEnumerable<(string,Action)> Versions()
        {
            foreach(var v in _index.Versions.Where(v=>BoardStore.Same(v.Group,Group)))
                yield return ((BoardStore.Same(v.Key,key)?"✓  ":"    ")+v.Name,()=>_=SwitchVersion(v.Key));
            yield return (Ui("重命名当前版本…"),()=>_=NewVersion(true));
            yield return (Ui("复制为新版本…"),()=>_=NewVersion(false));
        }

        private async Task NewVersion(bool rename)
        {
            if(Busy||_audition!=null){e.Notify(Ui("请先结束试放。"));return;}
            var name=await Ask(rename?Ui("重命名版本"):Ui("新版本名称"),rename?Version:Ui("短版"),36);
            await CopyVersion(rename,name);
        }

        private async Task CopyVersion(bool rename,string? name)
        {
            if(string.IsNullOrWhiteSpace(name)||!Alive)return;
            if(_index.Versions.Any(v=>BoardStore.Same(v.Group,Group)&&v.Name==name)){e.Notify(Ui("版本名称已存在。"));return;}
            _busy=true;
            string? next=null;
            try
            {
                bool conflict=_saveConflict;
                if((!conflict||rename)&&!await SaveAll())return;
                if(conflict)_saveDelay?.Stop();
                if(!rename)
                {
                    string title=SafeName(e._name+" · "+name);
                    string parent=Path.GetDirectoryName(AppStorage.RestorePath(Group))??e._folder;
                    string path=await PublishProject(parent,title,stage=>
                    {
                        var draft=e.Ready?e.DescribeProject(stage,e._schema) with{Name=title}:
                            new ProjectFile(17,title,[],[],new(e._projectSetup!.Value.Aspect,0,0),[],0,0){Setup=e._projectSetup};
                        return Task.FromResult(EncodeProject(draft));
                    },_cancel.Token);
                    next=AppStorage.StorePath(path);
                    await Task.Run(()=>BoardStore.Save(next,_page with{Revision=1},0));
                }
                string group=Group;
                _index=await Task.Run(()=>BoardStore.Change(db=>
                {
                    if(rename)db.Versions.RemoveAll(v=>BoardStore.Same(v.Key,key));
                    if(!db.Versions.Any(v=>BoardStore.Same(v.Key,key)))db.Versions.Add(new(key,group,rename?name:Version));
                    if(next!=null)db.Versions.Add(new(next,group,name));
                }));
                if(conflict&&next!=null)
                {
                    // Both documents have been saved under a new, unoccupied path.
                    _written=_page.Revision;_saveConflict=false;
                    e._savedState=e._session?.Current;e._metadataChange=false;
                }
                Story();
            }
            catch(Exception ex){e.Notify(ex.Message);return;}
            finally{_busy=false;}
            if(next!=null)await SwitchVersion(next);
        }

        private async Task SwitchVersion(string next)
        {
            if(Busy||BoardStore.Same(next,key))return;
            if(!BoardStore.Project(next)){e.Notify(Ui("找不到该版本的工程。"));return;}
            if(!await Leave())return;
            await e.ImportMany([AppStorage.RestorePath(next)],false);
            if(e._project!=null)await e.OpenBoard();
        }
    }
}
