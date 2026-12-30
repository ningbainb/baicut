namespace BaiCut.Core;

/// <summary>One held pointer moves a panel by the physical screen delta from the original press.</summary>
public sealed class PanelDrag
{
    private uint _pointer;
    private int _offsetX, _offsetY, _x, _y;
    public bool Active { get; private set; }

    public bool Begin(uint pointer, int x, int y, int windowX, int windowY)
    {
        if (Active) return false;
        _pointer = pointer;
        _offsetX = x - windowX;
        _offsetY = y - windowY;
        _x = windowX;
        _y = windowY;
        Active = true;
        return true;
    }

    public bool Move(uint pointer, int x, int y, bool down, out int windowX, out int windowY)
    {
        windowX = _x;
        windowY = _y;
        if (!Active || pointer != _pointer) return false;
        if (!down) { Cancel(); return false; }
        windowX = x - _offsetX;
        windowY = y - _offsetY;
        if (windowX == _x && windowY == _y) return false;
        _x = windowX;
        _y = windowY;
        return true;
    }

    public bool End(uint pointer)
    {
        if (!Active || pointer != _pointer) return false;
        Cancel();
        return true;
    }

    public void Cancel() => Active = false;
}
