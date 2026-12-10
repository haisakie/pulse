using System.Runtime.InteropServices;

namespace Pulse.Core.Pads;

/// <summary>
/// The touchpad as a laptop's trackpad: one finger moves the pointer, pressing it clicks (left side left click, right
/// side right click), two fingers scroll. Sent with Windows' ordinary SendInput, like any mouse.
/// </summary>
public sealed class TouchMouse
{
    /// <summary>Where moves, clicks and scrolls go (Windows in the app; a recorder in tests).</summary>
    public interface ISink { void Move(int dx, int dy); void Button(bool right, bool down); void Wheel(int delta); }

    readonly ISink _out;
    int _lastId = -1, _lastX, _lastY, _scrollY = int.MinValue;
    double _restX, _restY, _scrollRest;
    bool _clicking, _clickRight;

    public TouchMouse(ISink sink = null) { _out = sink ?? new WindowsSink(); }

    /// <summary>One report's touchpad (<paramref name="width"/> is the pad's width in its own units, for left/right).</summary>
    public void Update(PadState s, double speed, int width)
    {
        bool click = s.Has(PadButton.Touchpad);
        if (click != _clicking)
        {
            if (click) _clickRight = s.Touch0.Down && s.Touch0.X > width / 2;
            _out.Button(_clickRight, click);
            _clicking = click;
        }
        if (s.Touch0.Down && s.Touch1.Down)
        {
            // Two fingers: scroll by how far they move together.
            int y = (s.Touch0.Y + s.Touch1.Y) / 2;
            if (_scrollY != int.MinValue)
            {
                _scrollRest += (_scrollY - y) * 4.0 * speed;
                int d = (int)_scrollRest;
                if (d != 0) { _out.Wheel(d); _scrollRest -= d; }
            }
            _scrollY = y;
            _lastId = -1;
            return;
        }
        _scrollY = int.MinValue;
        if (!s.Touch0.Down) { _lastId = -1; return; }
        if (s.Touch0.Id != _lastId) { _lastId = s.Touch0.Id; _lastX = s.Touch0.X; _lastY = s.Touch0.Y; _restX = _restY = 0; return; }
        // A little faster when the finger moves fast, like a trackpad.
        double dx = s.Touch0.X - _lastX, dy = s.Touch0.Y - _lastY;
        double gain = 0.6 * speed * (1 + Math.Min(Math.Sqrt(dx * dx + dy * dy) / 40, 1.5));
        _restX += dx * gain; _restY += dy * gain;
        int mx = (int)_restX, my = (int)_restY;
        if (mx != 0 || my != 0) { _out.Move(mx, my); _restX -= mx; _restY -= my; }
        _lastX = s.Touch0.X; _lastY = s.Touch0.Y;
    }

    /// <summary>Lets go of a held click (the mode changed or the controller went away).</summary>
    public void Release()
    {
        if (_clicking) { _out.Button(_clickRight, false); _clicking = false; }
        _lastId = -1; _scrollY = int.MinValue;
    }

    sealed class WindowsSink : ISink
    {
        [StructLayout(LayoutKind.Sequential)]
        struct MOUSEINPUT { public int dx, dy; public int mouseData; public uint dwFlags, time; public IntPtr dwExtraInfo; }
        [StructLayout(LayoutKind.Sequential)]
        // The mouse is the biggest member of INPUT's union, so this is INPUT's full size (40 bytes on 64-bit).
        struct INPUT { public uint type; public MOUSEINPUT mi; }
        [DllImport("user32.dll")] static extern uint SendInput(uint n, INPUT[] inputs, int size);

        const uint MOVE = 0x0001, LEFTDOWN = 0x0002, LEFTUP = 0x0004, RIGHTDOWN = 0x0008, RIGHTUP = 0x0010, WHEEL = 0x0800;

        static void Send(uint flags, int dx = 0, int dy = 0, int data = 0) =>
            SendInput(1, new[] { new INPUT { type = 0, mi = new MOUSEINPUT { dx = dx, dy = dy, mouseData = data, dwFlags = flags } } }, Marshal.SizeOf<INPUT>());

        public void Move(int dx, int dy) => Send(MOVE, dx, dy);
        public void Button(bool right, bool down) => Send(right ? (down ? RIGHTDOWN : RIGHTUP) : (down ? LEFTDOWN : LEFTUP));
        public void Wheel(int delta) => Send(WHEEL, data: delta);
    }
}
