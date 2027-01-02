#if BAICUT_DIAGNOSTICS
using BaiCut.Core;
using BaiCut.Media.Windows;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media.Imaging;
using System.Diagnostics;
using Windows.Media.Editing;

namespace BaiCut.Desktop;

internal sealed partial class EditorWindow
{
    private sealed partial class SourceMonitor
    {
        internal bool Opened=>_ready&&_player!=null&&_player.PlaybackSession.NaturalVideoWidth>0;
        internal long Clock=>_at;

        // RenderTargetBitmap excludes the hardware video plane. Read the paused
        // frame at the same source PTS for the offscreen layout check.
        internal async Task Still(VideoAsset asset,Func<Task> snap)
        {
            var frame=(Border)_screen.Parent;
            using var stream=await asset.Original().GetThumbnailAsync(EditSession.Time(_at),768,432,VideoFramePrecision.NearestFrame);
            var bitmap=new BitmapImage();await bitmap.SetSourceAsync(stream);
            try{frame.Child=new Image{Source=bitmap,Stretch=Microsoft.UI.Xaml.Media.Stretch.Uniform};await snap();}
            finally{frame.Child=_screen;}
        }
    }

    private sealed partial class ClipBrowser
    {
        internal int Matches=>MatchesQuery?_matches.Length:-1;
        internal int Rows=>_rows.Count;
        internal void Query(string text)=>_find.Text=text;
        internal void Locate(int i)=>Go(i);
        internal void Reorder(int from,int to)=>Move(from,to);
    }

    private async Task CheckClassic(string folder,Func<Func<bool>,string,Task> wait)
    {
        static void Require(bool ok,string details)
        { if(!ok)throw new InvalidDataException("Classic: "+details); }
        AppStorage.DiagnosticHome=Directory.CreateDirectory(Path.Combine(folder,"fixture-data")).FullName;
        _autoSave=false;_prepareIdle=false;
        async Task Capture(string file,bool edit=true)
        {
            await Task.Delay(180);
            _root.UpdateLayout();
            if(edit&&Ready&&_layerPoster.Child==null)
            {
                await StackPoster(Edit,new(_assets),new(_tracks),_previewPixels,_revision,_seekSerial);
                await wait(()=>_layerPoster.Child!=null,"paused editor frame");
                await Task.Delay(90);
            }
            await Inspection.SaveAsync(_root,folder,file,1170);
        }
        async Task ReadyToEdit(string stage)=>await wait(()=>Ready&&!_opening&&_player!=null,stage);
        const long S=90000;
        string project=Path.Combine(folder,"flight.baicut.json");
        string video=Path.Combine(folder,"sample.mp4");
        string insert=Path.Combine(folder,"take.mp4");
        if(!File.Exists(Path.Combine(folder,"only-uhd.bench")))
        {
            await ImportMany([video],false);
            await ReadyToEdit("open flight");
            var src=_session!.Selection;
            long[] ends=[0,146000,298000,425000,540000];
            string[] titles=["从这里出发","穿过山谷","越过云层","落在雪线上"];
            var cuts=Enumerable.Range(0,4).Select(i=>src with{Id=Guid.NewGuid(),Start=ends[i],Length=ends[i+1]-ends[i]});
            var cues=Enumerable.Range(0,4).Select(i=>new CaptionCue(Guid.NewGuid(),ends[i]+2000,ends[i+1]-4000,titles[i],i==1?"Through the valley":""));
            _session=new EditSession(new Dictionary<Guid,long>{{src.SourceId,src.Length}},cuts,new(1,6,0),dialogue:new(cues));
            _session.Select(0);_name="白剪辑 · 飞行日志";
            Changed(52000);
            await ReadyToEdit("composition");
            await Persist(project);
            var key=AppStorage.StorePath(project);
            var now=DateTimeOffset.Now;
            var reel=new BoardMedia(AppStorage.StorePath(video),"穿过山谷",BoardKind.Recording,6*S,now.AddMinutes(-1));
            var take=new BoardMedia(AppStorage.StorePath(insert),"山谷补录",BoardKind.Recording,6*S,now);
            SwitchTab(Inspector.Library);_filterAssets=1;RefreshShelf();
            await Task.Run(()=>BoardStore.Change(db=>{
                db.Add(key,reel);db.Add(key,take);
                db.Add(key,new BoardMedia(AppStorage.StorePath(Path.Combine(folder,"cloud.mp4")),"越过云层",BoardKind.Recording,6*S,now.AddDays(-1)));
            }));
            await wait(()=>_mediaSelection.Count==3,"recording archive watcher");
            await wait(()=>_thumbs.Count>0,"main thumb");
            await Capture("01-shelf");
            var before=Edit;long point=_position;
            ProjectItems(Usage()).First(x=>x.Movie?.Key==reel.Key).Select();
            await wait(()=>_sourceMonitor?.Opened==true,"source open");
            var raw=_sourceMonitor!;
            raw.Toggle();await wait(()=>raw.Clock>15000,"source advancing");
            raw.Toggle();raw.To(S);raw.MarkBoundary(true);raw.To(3*S);raw.MarkBoundary(false);
            Require(raw.Selection.Out-raw.Selection.In==2*S&&point==_position&&before==Edit,"source mutated programme");
            raw.To(S);
            await raw.Still(_assets[src.SourceId],()=>Capture("02-source",false));
            ReturnToEdit();
            Require(before==Edit&&_sourceMonitor==null&&_position==point&&!_parked,"source return");
            Require(await PlaceSource(new(take,S,3*S),point),"insert partial source "+_toastText.Text);
            await ReadyToEdit("range committed");
            Require(Edit.Duration==8*S&&Edit.Clips.Count==6&&_session.Selection.Start==S,"splice clock");
            History(false);
            Require(_toastBox.Visibility==Microsoft.UI.Xaml.Visibility.Collapsed,"stale insertion message after undo");
            await ReadyToEdit("range undone");
            Require(Edit==before,"atomic undo");
            ProjectItems(Usage()).First(x=>x.Movie?.Key==take.Key).Select();
            await wait(()=>_sourceMonitor?.Opened==true,"preview unused");
            ReturnToEdit();Require(Edit==before,"unintended append");
            await EditShelfItem(take,false);
            await wait(()=>_archive?.Items.GetValueOrDefault(take.Key)?.Favorite==true,"favorite persisted");
            ToggleClipIndex();
            await wait(()=>_clipBrowser is {Matches:4,Rows:4},"clip rows");
            await Capture("03-list");
            var pane=_clipBrowser!;
            pane.Query("云层");await wait(()=>pane.Matches==1,"clip search");
            pane.Locate(0);
            Require(_position==300000,"caption hit");
            pane.Reorder(0,1);Require(Edit==before,"filtered reorder");
            pane.Query("穿过山谷");await wait(()=>pane.Matches==4,"source alias search");
            pane.Query("");await wait(()=>pane.Matches==4,"clear search");
            _cueLocked=true;pane.Reorder(1,2);_cueLocked=false;
            Require(Edit==before,"locked track");
            pane.Reorder(1,2);
            await ReadyToEdit("list moved");
            Require(Edit.Clips[2].Id==before.Clips[1].Id&&Edit.Dialogue.Cues[2].Text==titles[1],"list order");
            History(false);await ReadyToEdit("list undo");
            ToggleClipIndex();
            Require(_shelf==Inspector.Library&&_filterAssets==1&&Edit==before,"restore shelf");
            await AddLayer(Path.Combine(folder,"silence.wav"),LayerType.Audio,0);
            await ReadyToEdit("audio bed");
            Require(Edit.Layers.Single().KeepTime,"audio default");
            await Persist(project);Require(_schema==18,"schema upgrade");
            await ImportMany([project],false);
            await ReadyToEdit("reopen schema 18");
            Require(Edit.Layers.Single().KeepTime&&File.Exists(project),"bed persisted");
            Require(Directory.EnumerateFiles(folder,"flight.baicut.v*.json").Any(),"migration backup");
            Program.Trace("Classic OK · archive, source transport, I/O splice, undo, favorite, caption search, locked track, reorder, v18 backup");
        }
        var uhd=Path.Combine(folder,"4k.mp4");
        if(!File.Exists(uhd))return;
        _quality=2160;_disableIndex=true;
        await ImportMany([uhd],false);await ReadyToEdit("open 4K");
        var main=_session!.Selection;
        var asset=_assets[main.SourceId];
        Require(asset.Width==3840&&main.Length>=120*S,"UHD fixture");
        const int count=120;
        var timeline=Enumerable.Range(0,count).Select(i=>main with{Id=Guid.NewGuid(),Start=i%8*15*S,Length=15*S});
        var text=new CaptionTrack(Enumerable.Range(0,count).Select(i=>new CaptionCue(Guid.NewGuid(),i*15*S,(i*15+10)*S,$"讲解 {i:D3}")));
        _session=new EditSession(new Dictionary<Guid,long>{{main.SourceId,main.Length}},timeline,Edit.Look,dialogue:text);
        Changed(0);
        await ReadyToEdit("UHD 120 cuts");
        await wait(()=>_previewPixels.Width==3840,"native preview");
        static long Private(){using var p=Process.GetCurrentProcess();return p.PrivateMemorySize64/1048576;}
        long initial=Private();
        var watch=Stopwatch.StartNew();
        ToggleClipIndex();
        await wait(()=>_clipBrowser is {Matches:count,Rows:>0},"clip window");
        var clips=_clipBrowser!;
        clips.Query("讲解 105");await wait(()=>clips.Matches==1,"UHD search");
        var transport=_player;
        // Account explicitly for the time a single-result preview can use
        // while the user reads its title. Never report this as a cold seek.
        var think=Stopwatch.StartNew();await Task.Delay(300);think.Stop();
        long requested=Stopwatch.GetTimestamp();
        clips.Locate(0);
        Require(_position==105*15*S&&_player==transport,"UHD navigation player changed");
        clips.ClearSearch();await wait(()=>clips.Matches==count&&clips.Rows>0,"context");
        watch.Stop();
        Require(clips.Rows<24,"all timeline rows mounted");
        if(transport?.Direct is {Edited:true} gpu)
        {
            var seek=_seekPresenter;
            await wait(()=>gpu.LastFrame>14*TimeSpan.TicksPerSecond||seek?.PresentedAt>=requested,"source PTS at cut");
            bool paused=seek?.PresentedAt>=requested;
            long stamp=paused?seek!.PresentedSource:gpu.LastFrame;
            Require(Math.Abs(stamp-15*TimeSpan.TicksPerSecond)<TimeSpan.TicksPerSecond/15,"wrong source PTS");
            Program.Trace($"Mapped clip seek to +15s source · result dwell {think.ElapsedMilliseconds} ms · request to {(paused?"paused surface":"GPU Present")} {Stopwatch.GetElapsedTime(requested,paused?seek!.PresentedAt:gpu.LastPresent).TotalMilliseconds:0.0} ms");
            if(paused)Program.Trace("Seek diagnostics "+seek!.Decisions.LastOrDefault());
        }
        long active=Private();
        Play();long at=_position;
        await wait(()=>_position>at+S,"UHD advancing");PausePlayback();
        if(transport?.Direct is {Edited:true} mapped)
        {
            Seek(119*S+S/2);Play();
            await wait(()=>_position>120*S+S/3,"cross source cut");
            Require(_player==transport&&mapped.LastFrame<2*TimeSpan.TicksPerSecond,"cut did not wrap to source start");
            PausePlayback();Program.Trace("Mapped crossing OK");
        }
        ToggleClipIndex();
        PreviewSource(new(AppStorage.StorePath(uhd),"测试",BoardKind.Recording,main.Length,DateTimeOffset.Now));
        await wait(()=>_sourceMonitor?.Opened==true,"4K source");
        Require(_player==null,"retained idle 4K player");
        _sourceMonitor!.Toggle();await wait(()=>_sourceMonitor?.Clock>S/3,"UHD source advancing");
        long rawMemory=Private();
        ReturnToEdit();
        await ReadyToEdit("UHD programme back");
        Require(_sourceMonitor==null&&!_parked&&_clipBrowser==null,"idle source");
        Program.Trace($"Classic UHD OK · 120 cuts · {Edit.Duration/S}s · {clips.Rows} rows · list + query + logical seek + restore {watch.ElapsedMilliseconds} ms · private MiB start={initial},list={active},source={rawMemory},back={Private()}");
    }
}
#endif
