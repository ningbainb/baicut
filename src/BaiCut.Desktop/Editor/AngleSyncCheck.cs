#if BAICUT_DIAGNOSTICS
using BaiCut.Core;
using BaiCut.Media.Windows;
using Windows.Storage;
using Microsoft.UI.Xaml.Controls;

namespace BaiCut.Desktop;

internal sealed partial class EditorWindow
{
    private static async Task<ContentDialogResult> CheckSyncDialog(ContentDialog box,StackPanel panel,Func<Task> analyze,string directory)
    {
        var open=box.ShowAsync();
        try
        {
            await Task.Delay(260);
            await analyze();
            panel.Background=ColorOf(Paper);
            panel.UpdateLayout();
            await Task.Delay(100);
            await Inspection.SaveAsync(panel,directory,"sync-controls");
            return box.IsPrimaryButtonEnabled?ContentDialogResult.Primary:ContentDialogResult.None;
        }
        finally{box.Hide();await open;}
    }

    private async Task CheckAngleSync(string folder,Func<Func<bool>,string,Task> until)
    {
        await ImportMany([Path.Combine(folder,"sample.mp4")],false);
        await until(()=>Ready && !_opening && _player!=null,"Main video");
        var phone=await StorageFile.GetFileFromPathAsync(Path.Combine(folder,"angle.mp4"));
        var saved=await CopyPhoneProject("手机",[phone],folder,null,CancellationToken.None);
        await AddLayer(saved.First,LayerType.Video,0,muted:true);
        await until(()=>!_opening && _player!=null,"Mobile inset");
        var before=Edit;
        var inset=Edit.Layers.Single();
        if(inset.Volume!=0)throw new InvalidDataException("Echo guard");
        await SyncDialog(inset,3*90000);
        var next=Edit.Layers.Single();
        Program.Trace($"Detected offset {next.Offset/90d} ms");
        if(Math.Abs(next.Offset-36000)>450 || next.Start!=0 || next.Volume!=0)
            throw new InvalidDataException("Wrong sync estimate");
        await until(()=>!_opening,"Aligned preview");
        if(!_session!.Undo() || !ReferenceEquals(before,Edit) || !_session.Redo() || Edit.Layers.Single()!=next)
            throw new InvalidDataException("Alignment history");
        // Check the phone track onset in isolation. After its trimmed end
        // switch to the original angle to exercise the last AAC packet.
        _session.SetVolume(0);
        if(!_session.Split(next.Start+next.Length) || !_session.SetVolume(1))
            throw new InvalidDataException("Test tail audio split");
        _session.SetLayer(next with {Volume=1});
        string file=Path.Combine(folder,"aligned.baicut.json");
        await Persist(file);
        await LoadProject(file);
        if(Edit.Layers.Single().Offset!=next.Offset || Edit.Clips[0].Volume!=0)
            throw new InvalidDataException("Alignment reload");
        await EditorMedia.Export(Edit,_assets,720,30,folder,"aligned",null,CancellationToken.None,_tracks);
        var check=await EditorMedia.AlignAudio(Path.Combine(folder,"sample.mp4"),0,8*90000,
            Path.Combine(folder,"aligned.mp4"),0,8*90000,CancellationToken.None);
        Program.Trace($"Windows reimport offset {check.Match?.Advance/90d} ms");
        if(check.Match is not { } match || Math.Abs(match.Advance)>AngleSync.Step)
            throw new InvalidDataException("AAC lead after reimport");
        Program.Trace("Muted phone import, raw audio alignment, undo, reload and export.");
    }
}
#endif
