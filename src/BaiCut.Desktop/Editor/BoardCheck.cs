#if BAICUT_DIAGNOSTICS
using System.Diagnostics;
using BaiCut.Core;
using BaiCut.Intelligence;
using BaiCut.Media.Windows;
using Microsoft.UI.Xaml.Controls;

namespace BaiCut.Desktop;

internal sealed partial class EditorWindow
{
    private async Task CheckBoard(string folder,Func<Func<bool>,string,Task> wait)
    {
        AppStorage.DiagnosticHome=Directory.CreateDirectory(Path.Combine(folder,"fixture-data")).FullName;
        string path=await CreateBlankFile("飞行日志",folder,new(1,30),default);
        await ImportMany([path],false);
        string key=AppStorage.StorePath(path);
        var start=new DateTimeOffset(2027,1,1,23,59,58,TimeSpan.FromHours(8));
        var take=new BoardMedia(Path.Combine(folder,"山谷补录.mp4"),"山谷补录",BoardKind.Recording,540000,start);
        await Task.Run(()=>
        {
            var db=BoardStore.Change(x=>x.Add("",take));
            if(db.Media.Single().Time.Date!=start.Date)throw new InvalidOperationException("Local recording date changed");
            BoardStore.Change(x=>x.Move(take,key));
            var read=BoardStore.Library();
            if(read.Media.Single().Group!=key||read.Media[0].Time!=take.Time)throw new InvalidOperationException("Reassign");
        });
        await OpenBoard();
        var board=_board??throw new InvalidOperationException("Board failed to open: "+_toastText.Text);
        await board.Exercise(folder,wait);
        _autoSave=false;
        if(!await board.Leave())throw new InvalidOperationException("Board close");
        await wait(()=>Ready&&!_opening&&_player!=null,"precise");
        await Persist(path);
        await ImportMany([path],false);
        await wait(()=>Ready&&!_opening&&_player!=null,"roundtrip");
        if(StoryShot.Read(Edit).Length!=4||Edit.Clips.Count!=6)throw new InvalidOperationException("Lost cut or grouping");
        await OpenBoard();
        if(_board==null||BoardStore.Load(key).Notes.Count==0)throw new InvalidOperationException("Lost note");
        var ready=await EditorMedia.Export(Edit,_assets,720,30,folder,"handoff",null,CancellationToken.None,_tracks);
        await StoryExchange.Bundle(Edit,_name,EditorMedia.Size(Edit,_assets,720),30,ready,Path.Combine(folder,"board.otioz"),default);
        Program.Trace("OTIOZ created");
        var conflict=BoardStore.Load(key);
        bool rejected=false;
        try{BoardStore.Save(key,conflict,conflict.Revision-1);}catch(IOException){rejected=true;}
        if(!rejected)throw new InvalidOperationException("Stale write");
        await _board.ExerciseVersions(wait);
        var ai=AISettings();
        await wait(()=>_checkedSheet?.IsLoaded==true,"assistant settings");
        var controls=Inspection.Descendants(_checkedSheet!).ToArray();
        var selector=controls.OfType<ComboBox>().First(x=>x.Items.Count==Enum.GetValues<Engine>().Length);
        selector.SelectedIndex=Array.IndexOf(Enum.GetValues<Engine>(),Engine.Dsh);
        await Task.Delay(80);
        if(!Inspection.Descendants(_checkedSheet!).OfType<TextBox>().Any(x=>x.PlaceholderText.Contains("headless")))
            throw new InvalidOperationException("DSH model entry hidden");
        _checkedSheet!.Hide();await ai;
        Program.Trace("Board OK · date, destination, split shot, overlay, undo, re-open, stale write, versions, DSH settings");
        string uhd=Path.Combine(folder,"4k.mp4");
        if(File.Exists(uhd))
        {
            _quality=2160;
            await ImportMany([uhd],false);
            await wait(()=>Ready&&!_opening&&_player!=null,"UHD player");
            await Persist(Path.Combine(folder,"uhd.baicut.json"));
            await Task.Delay(300);
            static long Memory(){using var p=Process.GetCurrentProcess();return p.PrivateMemorySize64/1048576;}
            long editor=Memory();var watch=Stopwatch.StartNew();
            await OpenBoard();watch.Stop();
            var active=_board??throw new InvalidOperationException("Missing UHD board");
            long opened=Memory();
            await active.Uhd(wait);
            long range=Memory();
            if(!await active.Leave())throw new InvalidOperationException("UHD return");
            await wait(()=>Ready&&!_opening&&_player!=null,"UHD resumed");
            long at=_position;Play();
            await wait(()=>_position>at+16000,"UHD playback");
            PausePlayback();
            Program.Trace($"Board UHD OK · {watch.Elapsed.TotalMilliseconds:0.0} ms mounted · private MiB editor={editor} board={opened} selected={range} back={Memory()}");
        }
    }

    private sealed partial class CreationBoard
    {
        public async Task Uhd(Func<Func<bool>,string,Task> wait)
        {
            await wait(()=>_cards.Count==1,"4K card");
            await FocusPart(_page.Nodes.Single());
            await wait(()=>_partReady&&_partPlayer?.PlaybackSession.NaturalVideoWidth==3840,"4K part");
            if(e._player!=null)throw new InvalidOperationException("Idle precision player retained");
            SeekPart(13*90000);Play();
            await wait(()=>_point>13*90000+16000,"4K part play");
            PausePart();Unfocus();
        }

        public async Task ExerciseVersions(Func<Func<bool>,string,Task> wait)
        {
            var saved=e.Edit.Clips[0].Id;
            await CopyVersion(false,"短版");
            var next=e._board;
            if(next==null||next==this||next.Version!="短版"||next.Group!=Group||e.Edit.Clips[0].Id!=saved)throw new InvalidOperationException("Version copy failed "+e._toastText.Text);
            await wait(()=>!e._opening,"short version");
            next.Reorder(0,1);
            if(e.Edit.Clips[0].Id==saved)throw new InvalidOperationException("Cannot move shot");
            if(!await next.SaveAll())throw new InvalidOperationException("Cannot save version");
            await next.SwitchVersion(key);
            if(e._board==null||e.Edit.Clips[0].Id!=saved)throw new InvalidOperationException("Version conflict");
            await e._board.Leave();
        }

        public async Task Exercise(string folder,Func<Func<bool>,string,Task> wait)
        {
            static void Check(bool valid,string label)
            {if(!valid)throw new InvalidDataException("Board: "+label);}
            Task Snap(string name)=>Inspection.SaveAsync(e._root,folder,name,1370);
            await wait(()=>_field.ActualWidth>200,"board layout");
            await Task.Run(()=>BoardStore.Change(db=>db.Add("",new BoardMedia(Path.Combine(folder,"起飞准备.mp4"),"Test",BoardKind.Recording,540000,DateTimeOffset.Now))));
            await wait(()=>_index.Media.Count==2,"automatic inbox refresh");
            var source=Path.Combine(folder,"越过云层.mp4");
            await Import([source,Path.Combine(folder,"起飞准备.mp4")]);
            Check(_page.Nodes.Length==2,"two originals");
            var first=_page.Nodes[0];var second=_page.Nodes[1];
            await Note(null,"风把我们托出云层。");
            var memo=_page.Nodes[2];
            _view=new(0,0,1);
            Change(_page with{Nodes=[first with{X=296,Y=126,Width=452},second with{X=26,Y=101,Width=238},memo with{X=26,Y=309,Width=238}]});
            ApplyView();ResetCards();
            var sample=first.Part!;
            for(int i=0;i<4;i++)
            {
                long stamp=i%2*90000;
                var part=(i==0?second.Part!:sample) with{In=stamp,Out=stamp+270000};
                Check(await ApplyPart(part,append:true),"insert "+i+" "+e._toastText.Text);
                EditShot(_shots[i],new(new[]{"起飞准备","穿越山谷","越过云层","降落"}[i],
                    new[]{"检查伞绳，等待风起。","顺着山谷寻找上升气流。","风把我们托出云层。","收伞，回望飞过的山。"}[i],[]));
            }
            var initial=e.Edit;
            Reorder(2,1);History(false);Check(e.Edit==initial,"move and undo");
            Check(e._session!.Split(7*90000)&&e._session.Split(8*90000),"two cuts");
            ReadShots();Check(_shots.Length==4&&_shots[2].Count==3,"projection");
            SelectShot(2);
            _selected=null;_picked=source;FillDrawer();
            await wait(()=>_cards.Count==3&&_images.Count>=2&&_visibleShots.Count==4,"cards and thumbs");
            await wait(()=>_visibleShots.Values.All(item=>Inspection.Descendants(item).OfType<Image>().Any(i=>i.Source!=null)),"storyboard covers");
            await Task.Delay(90);await Snap("01-board");
            Program.Trace("Board layout OK");
            var replacement=_index.Media.First(m=>m.Kind==BoardKind.Recording);
            await PlaceMedia(replacement);
            Drawer(false);
            var clip=Node(_selected)!;
            await FocusPart(clip);
            await wait(()=>_partReady&&_partPlayer?.PlaybackSession.NaturalVideoWidth>0,"source decoder");
            SeekPart(90000);MarkPoint(true);SeekPart(4*90000);MarkPoint(false);
            var range=Node(_focused)!.Part!;
            Check(range.In==90000&&range.Out==4*90000,"in/out");
            await wait(()=>_poster?.Source!=null,"range still");await Snap("02-range");
            var before=e.Edit;AddAlternative(range);
            await wait(()=>_partReady&&_partPlayer?.PlaybackSession.NaturalVideoWidth>0&&_point>range.In+15000,"alternate decode "+e._toastText.Text);
            PausePart();
            Program.Trace($"Alternate playback · {_partPlayer!.PlaybackSession.NaturalVideoWidth} x {_partPlayer.PlaybackSession.NaturalVideoHeight} · {(_point-range.In)/90}ms advanced");
            await wait(()=>_poster?.Source!=null,"alternate still");await Snap("03-audition");
            Check(e.Edit==before&&_audition!=null,"preview wrote timeline");
            Check(await ApplyPart(range,true,true),"adopt "+e._toastText.Text);
            Check(_shots[2].Count==3&&e.Edit.Duration==before.Duration,"precision cut");
            History(false);Check(e.Edit==before,"adoption undo");
            await wait(()=>!e._opening&&e._player!=null,"stage");
            await Task.Delay(180);await Snap("04-story");
            Expand(false);
            var original=_page;
            var many=Enumerable.Range(0,500).Select(i=>first with{Id=Guid.NewGuid(),X=i%25*260,Y=i/25*200,Width=240}).ToArray();
            Change(_page with{Nodes=many},false);ResetCards();Cull();
            var watch=Stopwatch.StartNew();
            long bytes=GC.GetAllocatedBytesForCurrentThread();
            for(int n=0;n<80;n++){_view=new(-n*8,-n*4,.85);ApplyView();Cull();}
            long allocated=GC.GetAllocatedBytesForCurrentThread()-bytes;
            watch.Stop();int mounted=_cards.Count;
            Check(mounted<60,"offscreen cards");
            Program.Trace($"500 nodes · {mounted} mounted · coordinate/update loop {watch.Elapsed.TotalMilliseconds/80:0.000} ms · {allocated/80} bytes/update · not present time");
            _view=original.View;Change(original,false);ResetCards();ApplyView();
            Check(await Flush(),"board save");
            await Task.Delay(180);
            var menu=Sources();
            await wait(()=>e._checkedSheet?.IsLoaded==true,"source menu");
            await Task.Delay(120);await Inspection.SaveAsync(e._checkedSheet!,folder,"05-sources",540);
            e._checkedSheet!.Hide();await menu;
        }
    }
}
#endif
