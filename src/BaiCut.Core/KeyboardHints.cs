namespace BaiCut.Core;

public enum KeyboardActivity { Copy = 1, Cut = 2, Paste = 3, Undo = 4, Redo = 5, SelectAll = 6, Find = 7, Save = 8, Typing = 9 }
public readonly record struct KeyboardEvent(long Tick, KeyboardActivity Activity);
public readonly record struct KeyboardHintLook(bool Enabled = false, int Scale = 100, int Opacity = 100, int BackgroundOpacity = 81)
{
    // Null follows the original sidecars. An empty list deliberately suppresses every hint.
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<KeyboardWindow>? Edits { get; init; }

    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public bool EnglishTyping {get;init;}

    public KeyboardHintLook Slice(params (long Begin, long End)[] spans)
    {
        if (Edits == null) return this;
        var output = new List<KeyboardWindow>();
        long cursor = 0;
        foreach (var (begin, end) in spans)
        {
            if (begin < 0) { cursor += end; continue; }
            foreach (var hint in Edits)
            {
                if (hint.Start >= end) break;
                long a = Math.Max(hint.Start, begin), b = Math.Min(hint.End, end);
                if (a < b) output.Add(hint with{Start=cursor+a-begin,End=cursor+b-begin});
            }
            cursor += end - begin;
        }
        return this with { Edits = output.AsReadOnly() };
    }

    public void Validate()
    {
        if (Scale is < 50 or > 160 || Opacity is < 0 or > 100 || BackgroundOpacity is < 0 or > 100)
            throw new InvalidDataException("键盘提示参数无效。");
        if (Edits == null) return;
        if (Edits.Count > 10000) throw new InvalidDataException("按键提示超过一万段。");
        long previous = 0;
        foreach (var hint in Edits)
        {
            if (hint.Start < previous || hint.Start >= hint.End || !Enum.IsDefined(hint.Activity))
                throw new InvalidDataException("按键提示的时间或快捷键无效。");
            previous = hint.End;
        }
    }
}
public readonly record struct KeyboardWindow(long Start, long End, KeyboardActivity Activity)
{
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public bool Hidden {get;init;}
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public bool Muted {get;init;}
}
public readonly record struct ActiveKeyboardHint(KeyboardActivity Activity, string ModifierText, string KeyText, double Visibility)
{
    public int TypingPose {get;init;}
}

/// <summary>
/// Faithful pure-C# port of DogSC KeyboardHints.swift.
/// Never stores characters, typed text, or passwords — only anonymous input activity and modifier shortcuts.
/// </summary>
public static class KeyboardHintTrack
{
    private const long HoldTicks = 94_500;       // 1.05 s
    private const double EnterTicks = 35_100d;   // 0.39 s
    private const double LeaveTicks = 18_450d;   // 0.205 s

    public static (string Modifiers, string Key) Labels(KeyboardActivity activity) => activity switch
    {
        KeyboardActivity.Copy => ("Ctrl", "C"),
        KeyboardActivity.Cut => ("Ctrl", "X"),
        KeyboardActivity.Paste => ("Ctrl", "V"),
        KeyboardActivity.Undo => ("Ctrl", "Z"),
        KeyboardActivity.Redo => ("Ctrl Shift", "Z"),
        KeyboardActivity.SelectAll => ("Ctrl", "A"),
        KeyboardActivity.Find => ("Ctrl", "F"),
        KeyboardActivity.Save => ("Ctrl", "S"),
        KeyboardActivity.Typing => ("正在输入", ""),
        _ => ("Ctrl", "")
    };

    public static IReadOnlyList<KeyboardWindow> Resolve(EditSnapshot edit, Func<Guid, IReadOnlyList<KeyboardEvent>?> lookup) =>
        edit.Keys.Edits ?? BuildWindows(BuildTimelineEvents(edit, lookup), edit.Duration);

    public static List<KeyboardEvent> BuildTimelineEvents(EditSnapshot edit, Func<Guid, IReadOnlyList<KeyboardEvent>?> lookup)
    {
        var result = new List<KeyboardEvent>();
        for (int i = 0; i < edit.Clips.Count; i++)
        {
            var clip = edit.Clips[i];
            if (lookup(clip.SourceId) is not { Count: > 0 } events) continue;
            long outBase = edit.At(i);
            long clipEnd = clip.Start + clip.Length;
            foreach (var ev in events)
            {
                if (!Enum.IsDefined(ev.Activity) || ev.Tick < clip.Start || ev.Tick >= clipEnd) continue;
                result.Add(new KeyboardEvent(outBase + (ev.Tick - clip.Start), ev.Activity));
            }
        }
        result.Sort((a, b) => a.Tick.CompareTo(b.Tick));
        return result;
    }

    public static List<KeyboardWindow> BuildWindows(IReadOnlyList<KeyboardEvent> events, long duration)
    {
        var windows = new List<KeyboardWindow>();
        long prior=0;
        if (duration <= 0 || events.Count == 0) return windows;
        foreach (var ev in events)
        {
            if (ev.Tick < 0 || ev.Tick >= duration) continue;
            long end = Math.Min(duration,ev.Tick+(ev.Activity==KeyboardActivity.Typing?112500:HoldTicks));
            long gap=ev.Tick-prior;prior=ev.Tick;
            if (windows.Count > 0)
            {
                var prev = windows[^1];
                if (prev.Activity==KeyboardActivity.Typing&&ev.Activity==prev.Activity&&gap<=162000)
                {
                    windows[^1]=prev with{End=Math.Max(prev.End,end)};continue;
                }
                if (ev.Tick <= prev.Start)
                {
                    windows[^1] = new KeyboardWindow(prev.Start, Math.Max(prev.End, end), ev.Activity);
                    continue;
                }
                if (prev.End > ev.Tick) windows[^1] = prev with { End = ev.Tick };
            }
            if (end > ev.Tick) windows.Add(new KeyboardWindow(ev.Tick, end, ev.Activity));
        }
        return windows;
    }

    public static ActiveKeyboardHint? Evaluate(IReadOnlyList<KeyboardWindow> windows, long tick)
    {
        if (windows.Count == 0) return null;
        int lo = 0, hi = windows.Count;
        while (lo < hi)
        {
            int mid = (lo + hi) / 2;
            if (windows[mid].Start <= tick) lo = mid + 1; else hi = mid;
        }
        if (lo == 0) return null;
        return Evaluate(windows[lo-1],tick);
    }

    public static ActiveKeyboardHint? Evaluate(KeyboardWindow win,long tick)
    {
        if(win.Hidden||tick<win.Start||tick>=win.End)return null;
        double span = win.End - win.Start;
        double enter = (tick - win.Start) / Math.Min(EnterTicks, span * 0.62);
        double leave = (win.End - tick) / Math.Min(LeaveTicks, span * 0.32);
        double eased = Math.Min(EaseOutCubic(enter), 1.0 - EaseOutCubic(1.0 - leave));
        if (eased <= 0.005) return null;
        var (mods, key) = Labels(win.Activity);
        return new ActiveKeyboardHint(win.Activity,mods,key,Math.Clamp(eased,0,1)){TypingPose=win.Activity==KeyboardActivity.Typing?(int)((tick-win.Start)/3000%30):0};
    }

    public static FrameRect Placement(CaptureSize canvas,int width,int height,double visibility)
    {
        double offset=1-Math.Clamp(visibility,0,1),scale=1-.06*offset;
        int x=(int)Math.Round(canvas.Width*.96-width+offset*(.44*height+width*.03));
        int y=(int)Math.Round(canvas.Height*.05+offset*.03*height);
        return new(Math.Max(0,x),y,Math.Max(1,(int)Math.Round(width*scale)),Math.Max(1,(int)Math.Round(height*scale)));
    }

    private static double EaseOutCubic(double t)
    {
        double u = Math.Clamp(t, 0, 1);
        double inv = 1.0 - u;
        return 1.0 - inv * inv * inv;
    }
}
