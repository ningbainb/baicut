using BaiCut.Core;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace BaiCut.Desktop;

internal sealed partial class EditorWindow
{
    private readonly Dictionary<int, Border> _hintBars = [];
    private EditSnapshot? _hintSnapshot;
    private int _hintIndex;
    private KeyboardWindow _movedHint;
    private bool _splitHint;

    private IReadOnlyList<KeyboardWindow> KeyWindows()
    {
        if (!ReferenceEquals(_keyCacheEdit, Edit))
        {
            _keyWindows = KeyboardHintTrack.Resolve(Edit, id => _assets.TryGetValue(id, out var a) ? a.Keys : null);
            _keyCacheEdit = Edit;
        }
        return _keyWindows;
    }

    private static int FirstHintAfter(IReadOnlyList<KeyboardWindow> hints, long tick)
    {
        int a = 0, b = hints.Count;
        while (a < b)
        {
            int mid = a + (b - a) / 2;
            if (hints[mid].End <= tick) a = mid + 1;
            else b = mid;
        }
        return a;
    }

    private int FindHint(long tick)
    {
        var list = KeyWindows();
        int i = FirstHintAfter(list, tick);
        return i < list.Count && list[i].Start <= tick ? i : -1;
    }

    private void DrawHintLane(double low, double high)
    {
        _hintBars.Clear();
        if (!ShowKeyLane) return;
        var list = KeyWindows();
        double painted = double.NegativeInfinity;
        for (int i = FirstHintAfter(list, T(low)); i < list.Count; i++)
        {
            var hint = list[i];
            double x = X(hint.Start);
            if (x > high) break;
            if (x < painted) continue;
            x=Math.Max(x,low);
            var face = Tile(0x424B62, 5);
            face.Width = Math.Max(2, Math.Min(high,X(hint.End)-1) - x);
            face.Height = 22;
            face.Opacity=hint.Hidden?.44:1;
            face.IsHitTestVisible = false;
            if (face.Width > 24)
            {
                var (m, k) = KeyboardHintTrack.Labels(hint.Activity);
                var name = Copy(hint.Activity==KeyboardActivity.Typing?Ui(m):face.Width > 10 + (m.Length + 3) * 6 ? $"{m}  {k}" : k, 10.8, White, 580);
                name.Margin = new Thickness(7, 0, 4, 0);
                face.Child = name;
            }
            _hintBars[i] = Pin(_timeline, face, x, KeyRow + 2);
            painted = x + 1.5;
        }
    }

    private void BeginHintMove(int index, double x, long at)
    {
        _hintSnapshot = Edit;
        _hintIndex = index;
        _movedHint = KeyWindows()[index];
        double a = X(_movedHint.Start), b = X(_movedHint.End);
        _splitHint = _pointerMode == 1;
        _dragPart = b - a < 18 ? 0 : x - a < 7 ? -1 : b - x < 7 ? 1 : 0;
        _dragAnchor = at;
        _edge = 6;
        Seek(at);
        if (_hintBars.TryGetValue(index, out var face)) face.Background = ColorOf(Blue);
    }

    private void MoveHint(long tick)
    {
        if (_splitHint || !Ready || !ReferenceEquals(_hintSnapshot, Edit)) return;
        var list = KeyWindows();
        var old = list[_hintIndex];
        long left = _hintIndex == 0 ? 0 : list[_hintIndex - 1].End;
        long right = _hintIndex + 1 >= list.Count ? Edit.Duration : list[_hintIndex + 1].Start;
        long length = old.End - old.Start, min = Math.Min(length, 1500);
        if (_dragPart < 0) _movedHint = old with { Start = Snap(tick,old.Start,0,left,old.End-min) };
        else if (_dragPart > 0) _movedHint = old with { End = Snap(tick,old.End,0,old.Start+min,right) };
        else
        {
            long start = Snap(old.Start+tick-_dragAnchor,old.Start,length,left,right-length);
            _movedHint = old with { Start = start, End = start + length };
        }
        if (_hintBars.TryGetValue(_hintIndex, out var face))
        {
            BoundDragFace(face,_movedHint.Start,_movedHint.End);
            long point=_dragPart>0?_movedHint.End:_movedHint.Start;
            DragReadout(point,KeyRow,Stamp(point,true));
        }
    }

    private void CommitHintMove()
    {
        var state = _hintSnapshot;
        _hintSnapshot = null;
        if (!Ready || !ReferenceEquals(state, Edit)) return;
        if (_splitHint) { ModifyHint(state, _hintIndex, _dragAnchor); return; }
        if (KeyWindows()[_hintIndex] == _movedHint) { DrawTimeline(); return; }
        ModifyHint(state, _hintIndex, null, _movedHint);
    }

    private void ModifyHint(EditSnapshot state, int index, long? split, KeyboardWindow? replacement = null)
    {
        if (!Ready || !ReferenceEquals(state, Edit)) return;
        var hints = KeyWindows().ToList();
        var old = hints[index];
        if (replacement is { } value) hints[index] = value;
        else if (split is not { } at) hints.RemoveAt(index);
        else if (at > old.Start && at < old.End)
        {
            hints[index] = old with { End = at };
            hints.Insert(index + 1, old with { Start = at });
        }
        else { DrawTimeline(); return; }
        if (hints.Count > 10000) { Notify(Ui("按键提示超过一万段，请先缩短工程。")); DrawTimeline(); return; }
        if (_session!.SetKeys(Edit.Keys with { Edits = hints.AsReadOnly() }))
            Changed(replacement?.Start ?? split ?? old.Start);
    }
}
