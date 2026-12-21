namespace EasyDockAlpha;

/// <summary>
/// Pure state machine for "two clean taps of the RIGHT Ctrl key" within a short
/// interval. Left Ctrl, Ctrl+key chords and other keys between taps do not count.
/// </summary>
public sealed class DoubleCtrlDetector
{
    private bool _rightHeld;
    private bool _leftHeld;
    private bool _dirty;
    private long _lastTapMs = -1;

    public int IntervalMs { get; set; } = 500;

    public bool OnKey(int vkCode, bool isDown)
    {
        if (vkCode == NativeMethods.VK_RCONTROL)
        {
            if (isDown)
            {
                if (!_rightHeld)
                {
                    _dirty = _leftHeld; // right Ctrl while left Ctrl is held is a chord
                    _rightHeld = true;
                }
                return false;
            }
            if (!_rightHeld) return false;
            _rightHeld = false;
            return CompleteTap();
        }

        if (vkCode == NativeMethods.VK_LCONTROL || vkCode == NativeMethods.VK_CONTROL)
        {
            if (isDown)
            {
                _leftHeld = true;
                if (_rightHeld) _dirty = true;
                else _lastTapMs = -1;
            }
            else
            {
                _leftHeld = false;
            }
            return false;
        }

        if (isDown)
        {
            if (_rightHeld) _dirty = true;   // Ctrl+key chord
            else _lastTapMs = -1;            // another key between two taps cancels
        }
        return false;
    }

    public void Reset()
    {
        _rightHeld = false;
        _leftHeld = false;
        _dirty = false;
        _lastTapMs = -1;
    }

    private bool CompleteTap()
    {
        if (_dirty)
        {
            _dirty = false;
            _lastTapMs = -1;
            return false;
        }
        long now = Environment.TickCount64;
        bool triggered = _lastTapMs >= 0 && now - _lastTapMs <= IntervalMs;
        _lastTapMs = triggered ? -1 : now;
        return triggered;
    }
}
