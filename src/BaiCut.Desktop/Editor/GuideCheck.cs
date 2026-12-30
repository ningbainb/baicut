#if BAICUT_DIAGNOSTICS
using BaiCut.Core;
using Microsoft.UI.Xaml;

namespace BaiCut.Desktop;

internal sealed partial class EditorWindow
{
    private async Task CheckGuides(string folder)
    {
        async Task Snapshot(string name)
        {
            await Task.Delay(240);
            await Inspection.SaveAsync(_root, folder, name, 1170);
        }
        OpenCatalog(new());
        var catalog = _catalogWindow;
        ShowEditorHelp();
        await Snapshot("help");
        BeginEditorTour(true);
        await Snapshot("assistant-guide");
        HideGuide(true);
        if (_catalogWindow != catalog || catalog?.Visibility != Visibility.Visible || GuideJournal.Seen(GuideKind.Editor))
            throw new InvalidOperationException("Assistant demo lost the library or completed the editor guide.");
        CloseCatalog();
        await ImportMany([Path.Combine(folder, "sample.mp4")]);
        if (!Ready) throw new InvalidOperationException("Guide fixture failed to open.");
        var edit = Edit;
        var position = _position;
        OfferEditorTour();
        await Snapshot("guide");
        for (int i = 0; i < 7; i++)
        {
            if (_editorTour?.Index != i || _guideOverlay == null || _guideCard == null)
                throw new InvalidOperationException("Guide page " + i);
            if (i == 4)
            {
                AdvanceLesson(false);
                if (_editorTour.Index != 3) throw new InvalidOperationException("Back failed.");
                AdvanceLesson(true);
                await Snapshot("guide-cuts");
            }
            if (i == 5)
            {
                double dpi = Native.GetDpiForWindow(_hwnd) / 96d;
                AppWindow.Resize(new Windows.Graphics.SizeInt32((int)(872 * dpi), (int)(640 * dpi)));
                await Snapshot("guide-narrow");
                if (GuideAnchor() != _fileButton) throw new InvalidOperationException("Narrow window export fallback.");
            }
            await Task.Delay(120);
            if (_lesson == null || _guideRing == null || _guideRing.ActualWidth < 1 ||
                Microsoft.UI.Xaml.Controls.Canvas.GetLeft(_guideCard) + _guideCard.ActualWidth > _root.ActualWidth + 1 ||
                Microsoft.UI.Xaml.Controls.Canvas.GetTop(_guideCard) + _guideCard.ActualHeight > _root.ActualHeight + 1)
                throw new InvalidOperationException("Anchor or bounds at " + i);
            AdvanceLesson(true);
        }
        _offeredGuide = false;
        OfferEditorTour();
        if (_guideOverlay != null || _lesson != null || !GuideJournal.Seen(GuideKind.Editor))
            throw new InvalidOperationException("Guide cleanup or completion failed.");
        ToggleAppearance();
        BeginEditorTour();
        AdvanceLesson(true);
        await Snapshot("guide-dark");
        HideGuide(true);
        if (Edit != edit || position != _position || _lesson != null) throw new InvalidOperationException("Guide changed project.");
        Program.Trace("Guide OK: catalog, assistant, seven anchors, resize, back, completion, replay, unchanged project.");
    }
}
#endif
