using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Media;
using System.Windows.Threading;
using Pulse.Core;

namespace Pulse.Ui;

/// <summary>
/// Notes, on this PC only, when Pulse's own window isn't smooth: each page switch (how long the page took to build,
/// how many frames its animation got and the longest gap between two), and any moment the window stopped answering
/// for more than a tenth of a second. Written to smoothness.log in Pulse's folder (kept small, never sent anywhere), so
/// a choppy window can be looked into with real numbers instead of guesses.
/// </summary>
public static class Smoothness
{
    static string LogPath => Path.Combine(TweakEngine.DataDir, "smoothness.log");
    static readonly object Gate = new();
    static Dispatcher _ui;
    static string _page = "";

    /// <summary>Starts watching. Call once on the UI thread.</summary>
    public static void Start()
    {
        _ui = Dispatcher.CurrentDispatcher;
        try
        {
            if (File.Exists(LogPath) && new FileInfo(LogPath).Length > 400_000) File.Move(LogPath, LogPath + ".old", true);
        }
        catch { }
        int tier = RenderCapability.Tier >> 16;
        Write($"--- Vanta {Core.Clips.Ffmpeg.AppVersion} started. Drawing: {(tier == 2 ? "graphics card" : tier == 1 ? "partly graphics card" : "CPU only (software)")}; " +
              $"screen {RefreshRate()} Hz; Windows {Environment.OSVersion.Version}; {Environment.ProcessorCount} threads");
        var watch = new Thread(Watchdog) { IsBackground = true, Name = "Vanta smoothness watch", Priority = ThreadPriority.BelowNormal };
        watch.Start();
        // Every piece of work the window does, timed: anything over 60 ms is written down with what it was.
        _ui.Hooks.OperationStarted += (_, e) => _started[e.Operation] = Stopwatch.GetTimestamp();
        _ui.Hooks.OperationCompleted += (_, e) => Done(e.Operation);
        _ui.Hooks.OperationAborted += (_, e) => _started.Remove(e.Operation);
    }

    static readonly Dictionary<DispatcherOperation, long> _started = new();
    static readonly System.Reflection.FieldInfo MethodField = typeof(DispatcherOperation).GetField("_method", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);

    static void Done(DispatcherOperation op)
    {
        if (!_started.Remove(op, out var t0)) return;
        double ms = (Stopwatch.GetTimestamp() - t0) * 1000.0 / Stopwatch.Frequency;
        if (ms < 60) return;
        Write($"slow work on the window thread: {ms:0} ms in {Describe(op)} ({op.Priority}, on {_page})");
    }

    /// <summary>What a piece of work was: the method (an async method shows as its own name), or a timer's handlers.</summary>
    static string Describe(DispatcherOperation op)
    {
        try
        {
            if (MethodField?.GetValue(op) is not Delegate d) return "?";
            if (d.Target is DispatcherTimer timer)
            {
                var tick = typeof(DispatcherTimer).GetField("Tick", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)?.GetValue(timer) as Delegate;
                var names = tick?.GetInvocationList().Select(Name) ?? Enumerable.Empty<string>();
                return $"timer every {timer.Interval.TotalMilliseconds:0} ms → {string.Join(", ", names)}";
            }
            // Work posted from async code: the callback is generic plumbing, the real work is its argument.
            var args = ArgsField?.GetValue(op);
            if (args is Delegate inner) return Name(inner);
            if (args is object[] arr && arr.FirstOrDefault(a => a is Delegate) is Delegate first) return Name(first);
            return Name(d);
        }
        catch { return "?"; }
    }

    static readonly System.Reflection.FieldInfo ArgsField = typeof(DispatcherOperation).GetField("_args", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);

    static string Name(Delegate d)
    {
        // An async method resuming: its state machine says which method it is ("<TickCore>d__12" in ClipsService).
        var tt = d.Target?.GetType();
        var machine = tt?.IsGenericType == true ? tt.GenericTypeArguments.FirstOrDefault(a => typeof(System.Runtime.CompilerServices.IAsyncStateMachine).IsAssignableFrom(a)) : null;
        if (machine == null && d.Target is System.Runtime.CompilerServices.IAsyncStateMachine) machine = tt;
        if (machine != null) return $"{machine.DeclaringType?.Name}.{machine.Name}";
        var m = d.Method;
        var type = m.DeclaringType;
        // Lambdas and async methods live in compiler-made nested types: name their outer class and method.
        while (type?.DeclaringType != null && type.Name.Contains('<')) type = type.DeclaringType;
        var target = d.Target?.GetType();
        if (target != null && target.Name.Contains("StateMachine") == false && target.Name.Contains('<')) target = target.DeclaringType;
        return $"{type?.Name}.{m.Name}" + (d.Target is System.Runtime.CompilerServices.IAsyncStateMachine sm ? $" [{sm.GetType().Name}]" : "");
    }

    /// <summary>The window stopped answering: checked 10 times a second from another thread.</summary>
    /// <summary>Game mode: the window rests, so it isn't checked ten times a second (it wakes Vanta for nothing).</summary>
    public static bool Paused { get; set; }

    static void Watchdog()
    {
        while (true)
        {
            Thread.Sleep(100);
            if (_ui == null || _ui.HasShutdownStarted) return;
            if (Paused) { Thread.Sleep(900); continue; }
            var sw = Stopwatch.StartNew();
            var op = _ui.BeginInvoke(DispatcherPriority.Input, new Action(() => { }));
            op.Wait(TimeSpan.FromSeconds(10));
            var ms = sw.Elapsed.TotalMilliseconds;
            if (ms > 100) Write($"window didn't answer for {ms:0} ms (on {_page})");
        }
    }

    /// <summary>A page switch starts: frames are counted until its animation is done.</summary>
    public static void PageSwitch(string page, bool built, double buildMs)
    {
        _page = page;
        if (_ui == null) return;
        var frames = new List<double>();
        TimeSpan last = TimeSpan.Zero;
        var started = Stopwatch.StartNew();
        EventHandler tick = null;
        tick = (_, e) =>
        {
            var t = ((RenderingEventArgs)e).RenderingTime;
            if (t == last) return; // the same frame reported twice
            if (last != TimeSpan.Zero) frames.Add((t - last).TotalMilliseconds);
            last = t;
            if (started.ElapsedMilliseconds < 700) return;
            CompositionTarget.Rendering -= tick;
            if (frames.Count == 0) return;
            frames.Sort();
            double worst = frames[^1], median = frames[frames.Count / 2];
            int slow = frames.Count(f => f > 2.5 * median);
            Write($"switch to {page}: {(built ? $"built now in {buildMs:0} ms" : "already built")}; " +
                  $"{frames.Count} frames in 0.7 s ({frames.Count / 0.7:0} fps), usual frame {median:0.0} ms, longest {worst:0} ms, {slow} hitches");
        };
        CompositionTarget.Rendering += tick;
    }

    static void Write(string line)
    {
        try
        {
            lock (Gate) File.AppendAllText(LogPath, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff}  {line}\r\n");
        }
        catch { }
    }

    static int RefreshRate()
    {
        try
        {
            var dm = new DEVMODE { dmSize = (short)Marshal.SizeOf<DEVMODE>() };
            return EnumDisplaySettings(null, -1, ref dm) ? dm.dmDisplayFrequency : 0;
        }
        catch { return 0; }
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct DEVMODE
    {
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string dmDeviceName;
        public short dmSpecVersion, dmDriverVersion, dmSize, dmDriverExtra;
        public int dmFields, dmPositionX, dmPositionY, dmDisplayOrientation, dmDisplayFixedOutput;
        public short dmColor, dmDuplex, dmYResolution, dmTTOption, dmCollate;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string dmFormName;
        public short dmLogPixels;
        public int dmBitsPerPel, dmPelsWidth, dmPelsHeight, dmDisplayFlags, dmDisplayFrequency;
    }
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern bool EnumDisplaySettings(string device, int mode, ref DEVMODE dm);
}
