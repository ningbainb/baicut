using BaiCut.Core;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace BaiCut.Desktop;

internal sealed partial class EditorWindow
{
    private readonly Grid _transcript = Matrix(rows: [38, 46, -1, 46]);
    private readonly TextBox _query = new() { PlaceholderText = "查找字幕", Height = 32, MaxLength = 120, FontSize = 12 };
    private readonly ListView _lines = new() { SelectionMode = ListViewSelectionMode.Single, FontSize = 12 };
    private readonly TextBlock _lineCount = Copy("", 12, Sub);
    private EditSnapshot? _indexed;
    private int[] _lineIndices = [];
    private bool _syncLines;

    private void BuildTranscript()
    {
        _transcript.Margin = new Thickness(62, 0, 0, 0);
        _transcript.Visibility = Visibility.Collapsed;
        _transcript.Background = ColorOf(White);
        _transcript.BorderThickness = new Thickness(0, 0, 1, 0);
        _transcript.BorderBrush = ColorOf(Faint);
        var heading = Put(_transcript, Matrix([-1, 0]));
        heading.Margin = new Thickness(15, 3, 15, 0);
        Put(heading, Copy("逐句校对", 14, Text, 650));
        Put(heading, _lineCount, 1);
        Put(_transcript, _query, 0, 1).Margin = new Thickness(12, 3, 12, 8);
        Put(_transcript, _lines, 0, 2);
        _lines.Margin = new Thickness(5, 0, 5, 0);
        _lines.ItemTemplate = (DataTemplate)Microsoft.UI.Xaml.Markup.XamlReader.Load("""
            <DataTemplate xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation">
              <TextBlock Text="{Binding}" FontSize="12" Margin="0,6" TextWrapping="Wrap" MaxLines="3"
                         TextTrimming="CharacterEllipsis" MaxWidth="173" LineHeight="18"/>
            </DataTemplate>
            """);
        var actions = Put(_transcript, Matrix([-1, 6, -1]), 0, 3);
        actions.Margin = new Thickness(12, 4, 12, 8);
        Put(actions, Word("导入 SRT", "导入 UTF-8 字幕", () => _ = ImportSrt(), 0, fill: Paper));
        Put(actions, Word("导出 SRT", "导出当前字幕", () => _ = ExportSrt(), 0, fill: Paper), 2);
        _query.TextChanged += (_, _) => { _indexed = null; RefreshTranscript(); };
        _lines.SelectionChanged += (_, _) =>
        {
            if (_syncLines || !Ready || _lines.SelectedIndex < 0 || _lines.SelectedIndex >= _lineIndices.Length) return;
            int index = _lineIndices[_lines.SelectedIndex];
            if (index >= Edit.Clips.Count) return;
            PausePlayback();
            _session!.Select(index);
            Seek(Edit.At(index));
            FollowCursor(true);
            HighlightSelection();
            DrawInspector();
        };
        Put(_body, _transcript);
    }

    private void RefreshTranscript()
    {
        bool visible = _tab == Inspector.Captions && _session != null && _root.ActualWidth >= 1080;
        _transcript.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;
        double width = visible ? Math.Min(322, Math.Max(266, _root.ActualWidth * .235)) : 62;
        if (Math.Abs(_body.ColumnDefinitions[0].Width.Value - width) > .1) _body.ColumnDefinitions[0].Width = new GridLength(width);
        if (!visible || _session == null) return;
        _syncLines = true;
        try
        {
            if (_indexed != Edit)
            {
                string match = _query.Text.Trim();
                _lineIndices = Enumerable.Range(0, Edit.Clips.Count).Where(i => Edit.Clips[i].Caption is { } cue &&
                    (match.Length == 0 || cue.Value.Contains(match, StringComparison.OrdinalIgnoreCase))).ToArray();
                _lines.ItemsSource = _lineIndices.Select(i => Stamp(Edit.At(i), true) + "\n" + Edit.Clips[i].Caption!.Value.Replace('\n', ' ')).ToArray();
                _lineCount.Text = _lineIndices.Length + " 句";
                _indexed = Edit;
            }
            int pos = Array.BinarySearch(_lineIndices, _session.Selected);
            if (_lines.SelectedIndex != pos)
            {
                _lines.SelectedIndex = pos < 0 ? -1 : pos;
                if (pos >= 0 && _lines.SelectedItem is { } item) _lines.ScrollIntoView(item);
            }
        }
        finally { _syncLines = false; }
    }
}
