using BaiCut.Core;
using BaiCut.Media.Windows;

namespace BaiCut.Desktop;

internal sealed partial class EditorWindow
{
    private enum TrackAction { CopyInset, MoveInset, InsertMain, Swap }
    private bool _transferring;
    private bool CanTransfer(TrackAction action)=>Ready && !_transferring && !_clipLocked &&
        (action is TrackAction.Swap or TrackAction.CopyInset || !_cueLocked || Edit.Dialogue.Cues.Count==0);

    // Load only missing handles. A failed read or a concurrent command must
    // leave the old edit, asset dictionary and undo stack untouched.
    private async Task<bool> TransferVideo(TrackAction action,Guid id,long time)
    {
        if(!CanTransfer(action))
        {
            Notify(_transferring?Ui("正在准备跨轨素材。"):Ui("请先解锁画面轨和需要联动的字幕轨。"));
            return false;
        }
        var session=_session!;
        var state=Edit;
        bool down=action is TrackAction.CopyInset or TrackAction.MoveInset;
        var inset=down?null:state.Layers.FirstOrDefault(l=>l.Id==id && l.Kind==LayerType.Video);
        if(!down && inset==null)return false;
        long begin=inset?.Start??0,end=begin+(inset?.Length??0);
        var lower=new Dictionary<Guid,Guid>();
        var fresh=new Dictionary<Guid,StudioTrack>();
        VideoAsset? main=null;
        _transferring=true;
        try
        {
            PausePlayback();
            if(down || action==TrackAction.Swap)
            {
                for(int i=0;i<state.Clips.Count;i++)
                {
                    var clip=state.Clips[i];
                    if(down ? clip.Id!=id : state.At(i)>=end || state.At(i)+clip.Length<=begin)continue;
                    if(!EditSession.CanLower(clip))
                    {
                        Notify(Ui("这段画面包含局部效果。为保护遮挡区域，请先导出这一段再作为画中画使用。"));
                        return false;
                    }
                    if(lower.ContainsKey(clip.SourceId))continue;
                    var source=_assets[clip.SourceId];
                    var key=_tracks.FirstOrDefault(t=>t.Value.Kind==LayerType.Video &&
                        StringComparer.OrdinalIgnoreCase.Equals(t.Value.Source,source.Path)).Key;
                    if(key==Guid.Empty)
                    {
                        key=Guid.NewGuid();
                        fresh.Add(key,await StudioTrack.Load(source.Path,LayerType.Video));
                        if(!Ready || _session!=session || state!=Edit)return false;
                    }
                    lower.Add(clip.SourceId,key);
                }
            }
            if(inset!=null)
            {
                var track=_tracks[inset.MediaId];
                main=_assets.Values.FirstOrDefault(a=>StringComparer.OrdinalIgnoreCase.Equals(a.Path,track.Source));
                if(main==null)
                {
                    if(_assets.Count>=512){Notify(Ui("主轨素材已达工程上限。"));return false;}
                    main=await VideoAsset.Load(track.Source);
                }
            }
            if(!Ready || session!=_session || Edit!=state || _clipLocked ||
                (_cueLocked && Edit.Dialogue.Cues.Count>0 && action is TrackAction.MoveInset or TrackAction.InsertMain))
                return false;
            bool applied=action switch
            {
                TrackAction.InsertMain=>session.ToPrimary(id,main!.Id,main.Duration,time),
                TrackAction.Swap=>session.SwapVideo(id,main!.Id,main.Duration,key=>lower[key]),
                _=>lower.Count==1 && session.ToOverlay(id,lower.Values.First(),time,action==TrackAction.CopyInset)
            };
            if(!applied)
            {
                Notify(action==TrackAction.MoveInset ? Ui("合拢后没有足够空间放下这段视频，可以复制到画中画。") :
                    Ui("无法完整放入该片段，请检查素材时长或工程轨道数量。"));
                return false;
            }
            foreach(var pair in fresh)_tracks.Add(pair.Key,pair.Value);
            bool added=main!=null && _assets.TryAdd(main.Id,main);
            _rangeAnchor=null;
            ClearGroup();
            if(down)
            {
                var item=Edit.Layers[^1];
                _chosenLayer=item.Id;
                _attachLanes=true;_hideOverlay=false;
                _tab=Inspector.Layers;
                time=item.Start;
                Modes();
            }
            else
            {
                _chosenLayer=null;
                _tab=Inspector.Clip;
                time=Edit.At(session.Selected);
            }
            Changed(time);
            if(added){ReadFocus(main!);StartThumbnails(main!);}
            Notify(action switch
            {
                TrackAction.CopyInset=>Ui("已在原位置复制画中画，副本默认静音。"),
                TrackAction.MoveInset=>Ui("已移到画中画，主轨已合拢。"),
                TrackAction.Swap=>Ui("已互换画面，时间线总时长不变。"),
                _=>Ui("已插入主轨，后续片段随之顺延。")
            });
            return true;
        }
        catch(Exception ex){Notify(Ui("跨轨编辑未完成。")+ex.Message);return false;}
        finally{_transferring=false;}
    }
}
