using System.Runtime.InteropServices;

namespace Pulse.Core.Clips;

/// <summary>
/// The Clips hotkeys, heard the way Medal and ShadowPlay hear them: a low-level keyboard listener on its own thread.
/// Windows' RegisterHotKey (what Pulse used before) misses a press whenever another modifier is held, so F8 did
/// nothing while you held Shift to walk or Ctrl to crouch, and it fails outright when another app (Medal uses F8)
/// already took the combination. This hears the key whatever else is held, never blocks it from the game, and
/// works alongside other apps. Keys are only compared against the hotkeys; nothing is stored or sent anywhere.
/// </summary>
public sealed class HotkeyHook : IDisposable
{
    public record Binding(int Modifiers, int Key, Action Run);   // Modifiers: 1 Alt, 2 Ctrl, 4 Shift

    volatile Binding[] _bindings = Array.Empty<Binding>();
    readonly Action<Action> _post;
    Thread _thread;
    uint _threadId;
    IntPtr _hook;
    HookProc _proc;   // kept alive: the hook calls it from Windows
    readonly HashSet<int> _down = new();
    readonly ManualResetEventSlim _ready = new();

    /// <param name="post">Runs a matched hotkey's action on the app's thread (the hook itself must return at once).</param>
    public HotkeyHook(Action<Action> post) => _post = post;

    /// <summary>True when the listener is installed (false: fall back to RegisterHotKey).</summary>
    public bool Works { get; private set; }

    public void Set(IEnumerable<Binding> bindings) => _bindings = bindings.Where(b => b.Key != 0).ToArray();

    public bool Start()
    {
        _thread = new Thread(Loop) { IsBackground = true, Name = "Vanta hotkeys", Priority = ThreadPriority.Highest };
        _thread.Start();
        _ready.Wait(3000);
        return Works;
    }

    void Loop()
    {
        _threadId = GetCurrentThreadId();
        _proc = Proc;
        _hook = SetWindowsHookEx(WH_KEYBOARD_LL, _proc, GetModuleHandle(null), 0);
        Works = _hook != IntPtr.Zero;
        _ready.Set();
        if (!Works) return;
        while (GetMessage(out var msg, IntPtr.Zero, 0, 0) > 0) { TranslateMessage(ref msg); DispatchMessage(ref msg); }
        UnhookWindowsHookEx(_hook);
    }

    IntPtr Proc(int code, IntPtr w, IntPtr l)
    {
        if (code >= 0)
        {
            try
            {
                var k = Marshal.PtrToStructure<KBDLLHOOKSTRUCT>(l);
                int msg = w.ToInt32();
                int vk = (int)k.vkCode;
                if (msg is WM_KEYDOWN or WM_SYSKEYDOWN)
                {
                    // Only the first press: holding the key down doesn't save a clip every half second.
                    if (_down.Add(vk) && Match(vk, HeldModifiers()) is { } b) _post(b.Run);
                }
                else if (msg is WM_KEYUP or WM_SYSKEYUP) _down.Remove(vk);
            }
            catch { }
        }
        return CallNextHookEx(IntPtr.Zero, code, w, l);
    }

    static int HeldModifiers()
    {
        int m = 0;
        if (GetAsyncKeyState(0x12) < 0) m |= 1;  // Alt
        if (GetAsyncKeyState(0x11) < 0) m |= 2;  // Ctrl
        if (GetAsyncKeyState(0x10) < 0) m |= 4;  // Shift
        return m;
    }

    /// <summary>
    /// The hotkey for a key press: every modifier it asks for must be held, and extra ones are fine (Shift held to walk).
    /// When two hotkeys share a key (F8 to save, Alt+F8 to record), the one asking for more of what's held wins.
    /// </summary>
    internal Binding Match(int vk, int held) => Match(_bindings, vk, held);

    internal static Binding Match(IReadOnlyList<Binding> bindings, int vk, int held) =>
        bindings.Where(b => b.Key == vk && (b.Modifiers & held) == b.Modifiers)
                .OrderByDescending(b => System.Numerics.BitOperations.PopCount((uint)b.Modifiers))
                .FirstOrDefault();

    public void Dispose()
    {
        if (_threadId != 0) PostThreadMessage(_threadId, WM_QUIT, IntPtr.Zero, IntPtr.Zero);
        _thread?.Join(1000);
        Works = false;
    }

    const int WH_KEYBOARD_LL = 13, WM_KEYDOWN = 0x100, WM_KEYUP = 0x101, WM_SYSKEYDOWN = 0x104, WM_SYSKEYUP = 0x105, WM_QUIT = 0x12;
    delegate IntPtr HookProc(int code, IntPtr w, IntPtr l);
    [StructLayout(LayoutKind.Sequential)] struct KBDLLHOOKSTRUCT { public uint vkCode, scanCode, flags, time; public IntPtr extra; }
    [StructLayout(LayoutKind.Sequential)] struct MSG { public IntPtr hwnd; public uint message; public IntPtr w, l; public uint time; public int x, y; }
    [DllImport("user32.dll", SetLastError = true)] static extern IntPtr SetWindowsHookEx(int id, HookProc fn, IntPtr mod, uint thread);
    [DllImport("user32.dll")] static extern bool UnhookWindowsHookEx(IntPtr hook);
    [DllImport("user32.dll")] static extern IntPtr CallNextHookEx(IntPtr hook, int code, IntPtr w, IntPtr l);
    [DllImport("user32.dll")] static extern short GetAsyncKeyState(int vk);
    [DllImport("user32.dll")] static extern int GetMessage(out MSG msg, IntPtr hwnd, uint min, uint max);
    [DllImport("user32.dll")] static extern bool TranslateMessage(ref MSG msg);
    [DllImport("user32.dll")] static extern IntPtr DispatchMessage(ref MSG msg);
    [DllImport("user32.dll")] static extern bool PostThreadMessage(uint thread, int msg, IntPtr w, IntPtr l);
    [DllImport("kernel32.dll")] static extern IntPtr GetModuleHandle(string name);
    [DllImport("kernel32.dll")] static extern uint GetCurrentThreadId();
}
