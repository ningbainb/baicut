#if BAICUT_DIAGNOSTICS
using BaiCut.Core;
using BaiCut.Media.Windows;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace BaiCut.Desktop;

internal sealed partial class EditorWindow
{
    private ContentDialog? _checkedSheet;

    // Render real controls offscreen. No desktop, input capture, or account.
    private async Task CheckInterface(string folder,Func<Func<bool>,string,Task> wait)
    {
        var errors=new HashSet<string>();
        async Task Resize(int width,int height)
        {
            double scale=_root.XamlRoot.RasterizationScale;
            var outer=AppWindow.Size;
            AppWindow.Resize(new(outer.Width+(int)Math.Round((width-_root.ActualWidth)*scale),
                outer.Height+(int)Math.Round((height-_root.ActualHeight)*scale)));
            await Task.Delay(180);
        }
        async Task Snap(string name)
        {
            await Task.Delay(230);
            _root.UpdateLayout();
            // RenderTargetBitmap does not capture the hardware swap chain.
            // Use the actual paused frame from the editor's composition.
            if(Ready&&_catalogWindow==null&&_layerPoster.Child==null)
            {
                await StackPoster(Edit,new(_assets),new(_tracks),_previewPixels,_revision,_seekSerial);
                await wait(()=>_layerPoster.Child!=null,"Paused frame");
                await Task.Delay(80);
            }
            var section=_catalogWindow??_root;
            var buttons=Inspection.Descendants(section).OfType<Button>().ToArray();
            Program.Trace($"{name} {_root.ActualWidth:F0} x {_root.ActualHeight:F0} · {buttons.Length} buttons");
            foreach(var b in buttons)
            {
                var label=AutomationProperties.GetName(b);
                if(b.ActualWidth<=0||b.ActualHeight<=0||string.IsNullOrEmpty(label))continue;
                var point=b.TransformToVisual(section).TransformPoint(new(0,0));
                if(point.Y<0||point.Y>section.ActualHeight)continue;
                if(point.X+b.ActualWidth>section.ActualWidth+1||point.X< -1)
                    Program.Trace($"Overflow {name} {label} {point.X:F1}+{b.ActualWidth:F1}");
            }
            if(name=="03-captions")
            {
                var elements=Inspection.Descendants(_lines).OfType<TextBlock>().ToArray();
                foreach(var cue in Edit.Dialogue.Cues)
                    if(!elements.Any(t=>t.Text==Stamp(cue.Start,true))||!elements.Any(t=>t.Text==cue.Text))
                        errors.Add("Caption timestamp or label missing from visible list");
                var labels=elements.Where(t=>Edit.Dialogue.Cues.Any(c=>c.Text==t.Text))
                    .Select(t=>t.TransformToVisual(_lines).TransformPoint(new(0,0)).X).ToArray();
                if(labels.Length!=4||labels.Max()-labels.Min()>.6)errors.Add("Caption column");
            }
            if(name=="12-english")
            {
                foreach(var item in Inspection.Descendants(_inspector).OfType<TextBlock>().Where(t=>t.IsTextTrimmed))
                    errors.Add("Clipped summary: "+item.Text);
            }
            if(_catalogWindow==null)
            {
                if(Inspection.Descendants(_laneLabels).OfType<TextBlock>().Any(t=>t.IsTextTrimmed))
                    errors.Add(name+" clipped track label");
                var eyes=buttons.Where(b=>AutomationProperties.GetName(b).StartsWith(Ui("显示或隐藏")) &&
                    b.TransformToVisual(_laneLabels).TransformPoint(new(0,0)).X is >=0 and <100)
                    .Select(b=>b.TransformToVisual(_laneLabels).TransformPoint(new(b.ActualWidth/2,0)).X).ToArray();
                if(eyes.Length<3||eyes.Max()-eyes.Min()>0.65)
                    errors.Add("Visibility column: "+string.Join(", ",eyes));
                var nav=_nav.Values.Where(b=>b.IsLoaded&&b.ActualHeight>0).ToArray();
                if(nav.Length>0&&nav[^1].TransformToVisual(_railBox).TransformPoint(new(0,nav[^1].ActualHeight)).Y>_railBox.RowDefinitions[0].ActualHeight+1)
                    errors.Add(name+" shelf controls below visible area");
            }
            await Inspection.SaveAsync(_root,folder,name,(int)Math.Round(_root.ActualWidth));
        }

        await Task.Delay(80);
        Program.Trace("Layout: opening catalog");
        await Resize(1170,765);
        OpenCatalog(new ProjectIndex());
        Program.Trace("Layout: catalog attached");
        await Snap("01-library");
        CloseCatalog();
        await ImportMany([Path.Combine(folder,"sample.mp4")]);
        await wait(()=>Ready&&!_opening&&_player!=null,"Interface source");
        _name="白剪辑 · 飞行日志";
        _session!.SetCanvas(new CanvasLook(1,6,0));
        _session.Split(146000);_session.Split(298000);_session.Split(425000);
        _position=196000;_session.Select(Edit.Find(_position));
        _session.SetDialogue(new CaptionTrack([
            new(Guid.NewGuid(),4500,139000,"从这里出发","Start here"),
            new(Guid.NewGuid(),148000,272000,"穿过山谷","Through the valley"),
            new(Guid.NewGuid(),303000,398000,"越过云层","Above the clouds"),
            new(Guid.NewGuid(),430000,521000,"落在雪线之上","Over the snowline")]));
        UpdateEditor();
        await RebuildPreview();
        await wait(()=>!_opening&&_thumbs.Count>0&&(_directPreview||_still.Source!=null),"Picture");
        Seek(_position);await Task.Delay(280);
        SwitchTab(Inspector.Library);await Snap("02-editor");
        SwitchTab(Inspector.Captions);await Snap("03-captions");
        SwitchTab(Inspector.Titles);await Snap("04-titles");
        SwitchTab(Inspector.Assistant);await Snap("05-assistant");
        SwitchTab(Inspector.Library);OpenStudio();await Snap("06-presets");
        SwitchTab(Inspector.Design);await Snap("07-design");
        SwitchTab(Inspector.Layers);await Snap("08-layers");
        SwitchTab(Inspector.Soundtrack);await Snap("09-audio");
        ShowEditorHelp();await Snap("10-help");HideGuide();
        SwitchTab(Inspector.Captions);ToggleAppearance();
        await Snap("11-dark");
        ToggleAppearance();SwitchLanguage();
        SwitchTab(Inspector.Library);await Snap("12-english");
        await Resize(840,600);
        SwitchTab(Inspector.Assistant);await Snap("13-small-en");
        SwitchTab(Inspector.Effects);await Snap("14-effects-en");
        SwitchLanguage();SwitchTab(Inspector.Library);await Snap("15-small");
        await Resize(1440,900);SwitchTab(Inspector.Library);await Snap("16-wide");
        await Persist(Path.Combine(folder,"sample.baicut.json"));
        async Task Sheet(string name,Func<Task> show)
        {
            var pending=show();
            try
            {
                await wait(()=>_checkedSheet is { IsLoaded:true, ActualWidth:>0 } || pending.IsCompleted,name);
                await Task.Delay(320);
                var sheet=_checkedSheet??throw new InvalidOperationException(name+" not open");
                if(sheet.ActualTheme!=_root.ActualTheme)errors.Add(name+" theme mismatch");
                var content=(FrameworkElement)sheet.Content;
                content.UpdateLayout();
                if(content is ScrollViewer { Content: Border { Child: StackPanel panel } } scroll)
                {
                    double edge=panel.TransformToVisual(scroll).TransformPoint(new(panel.ActualWidth,0)).X;
                    if(scroll.ScrollableHeight>0 && scroll.ActualWidth-edge<10)errors.Add(name+" scrollbar overlap");
                    if(Inspection.Descendants(panel).OfType<TextBlock>().Any(t=>t.IsTextTrimmed))
                        errors.Add(name+" clipped sheet text");
                }
                await Inspection.SaveAsync(sheet,folder,name,(int)Math.Round(sheet.ActualWidth));
                Program.Trace($"{name} {sheet.ActualWidth:F0} × {sheet.ActualHeight:F0} · {sheet.ActualTheme}");
            }
            finally
            {
                _checkedSheet?.Hide();
                await pending;
            }
        }
        _folder=@"D:\Videos\BaiCut";
        await Sheet("17-settings",EditorPreferences);
        await Sheet("18-export",()=>ExportDialog());
        ToggleAppearance();
        await Sheet("19-export-preferences",ExportPreferences);
        ToggleAppearance();SwitchLanguage();
        await Resize(840,600);
        await Sheet("20-compact-en",EditorPreferences);
        await Sheet("21-export-en",()=>ExportDialog());
        if(errors.Count!=0)throw new InvalidOperationException(string.Join(" | ",errors));
        Program.Trace("Interface checks passed.");
    }
}
#endif
