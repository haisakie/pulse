using System.Diagnostics;
using System.Globalization;
using System.IO.Pipes;

namespace Pulse.Core.Clips;

/// <summary>
/// The instant replay. FFmpeg captures the screen with Windows' desktop capture (ddagrab, which stays on the graphics
/// card), encodes with the graphics card's own encoder, and streams the result into <see cref="TsRing"/> in memory.
/// Pulse captures game sound and the microphone itself and feeds them to FFmpeg through two private pipes.
/// </summary>
public sealed class ReplayRecorder : IDisposable
{
    readonly ClipSettings _s;
    readonly Encoder _encoder;
    readonly TsRing _ring = new();
    readonly Stopwatch _clock = Stopwatch.StartNew();
    /// <summary>When the recorder's clock started, on <see cref="InputCapture.NowSeconds"/>'s clock.</summary>
    readonly double _startAbs = InputCapture.NowSeconds;
    /// <summary>The span of the last saved clip or recording, on <see cref="InputCapture.NowSeconds"/>'s clock.</summary>
    public (double From, double To) LastRange { get; private set; }
    /// <summary>When the last saved clip's final frame was captured, on this PC's clock (for kills on its timeline).</summary>
    public DateTime? LastEnd { get; private set; }
    readonly CancellationTokenSource _stop = new();
    readonly List<Task> _tasks = new();
    Process _ffmpeg;
    AudioCapture _game, _mic;
    readonly StringWriter _log = new();

    readonly IntPtr _window;
    readonly int _gamePid;
    readonly List<(string Title, AudioCapture Capture)> _apps = new();

    /// <param name="window">The game's window to record, or Zero to record the whole display.</param>
    /// <param name="gamePid">The game's process, for its own sound track (0 = unknown).</param>
    public ReplayRecorder(ClipSettings settings, Encoder encoder, IntPtr window = default, int gamePid = 0)
    {
        _s = settings;
        _encoder = encoder;
        _window = window;
        _gamePid = gamePid;
        _ring.KeepSeconds = settings.ReplaySeconds + 2;
        // On disk (the default) the replay lives in a temporary file instead of Pulse's memory, like NVIDIA's.
        if (settings.ReplayOnDisk)
        {
            ChunkStore.DeleteLeftovers(Path.Combine(Path.GetTempPath(), "Pulse"));
            _ring.UseDisk(Path.Combine(Path.GetTempPath(), "Pulse", $"replay-{Environment.ProcessId}-{Guid.NewGuid():N}.tmp"));
        }
        // Memory cap: twice what the bitrate needs for the replay, plus room for sound. Stops runaway growth.
        _ring.MaxBytes = (long)Math.Clamp(settings.BitrateMbps, 2, 150) * 125_000L * (settings.ReplaySeconds + 2) * 2 + (64L << 20);
    }

    /// <summary>
    /// True when FFmpeg is still running but no new picture has arrived for a few seconds (the capture broke, for
    /// example when a game switches display mode as a match loads). The caller restarts the recording.
    /// </summary>
    public bool Stalled
    {
        get
        {
            if (!Running || Now < 10) return false;      // give FFmpeg time to start
            double k = _ring.SecondsSinceKeyframe(Now);
            return k < 0 || k > 4;
        }
    }

    public bool Running => _ffmpeg is { HasExited: false };
    public Encoder Encoder => _encoder;
    /// <summary>The game window being recorded, or Zero for the whole display.</summary>
    public IntPtr Window => _window;
    /// <summary>The screen's shape (width / height, from its native resolution), for stretched resolutions. 0 = unknown.</summary>
    public double ScreenAspect { get; set; }

    /// <summary>Stream-copy options that make a stretched-resolution recording play stretched, or "".</summary>
    async Task<string> StretchFor(string ts)
    {
        _stretchAspect = 0;
        if (!_s.StretchToScreen || ScreenAspect <= 0) return "";
        var (w, h) = await ClipLibrary.VideoSize(ts);
        var sar = ClipLibrary.StretchSar(w, h, ScreenAspect);
        if (sar != null) _stretchAspect = ScreenAspect;
        return ClipLibrary.StretchCopyArgs(_encoder.Codec, sar);
    }

    /// <summary>The shape the last saved file is shown at (stretched resolution), or 0 when it's shown as recorded.</summary>
    double _stretchAspect;

    /// <summary>
    /// The picture size for a full-screen game when stretched resolutions should play stretched: the screen's own
    /// shape at the screen's current height (a 4:3 game on a 16:9 screen → 1920×1080). The capture fills it, so a game
    /// that switches to 1440×1080 stretched is recorded stretched, like it looks, instead of in a box with black bars.
    /// (0, 0) for a game in a window (recorded at its own shape) or when the setting is off.
    /// </summary>
    (int W, int H) StretchCanvas()
    {
        if (!_s.StretchToScreen || ScreenAspect <= 0 || _window == IntPtr.Zero || !OperatingSystem.IsWindows()) return default;
        try
        {
            if (!GetWindowRect(_window, out var wr)) return default;
            var mi = new MONITORINFO { cbSize = System.Runtime.InteropServices.Marshal.SizeOf<MONITORINFO>() };
            if (!GetMonitorInfo(MonitorFromWindow(_window, 2), ref mi)) return default;
            var m = mi.rcMonitor;
            // Full screen (exclusive or borderless): the window covers its whole monitor.
            bool full = Math.Abs(wr.Left - m.Left) <= 2 && Math.Abs(wr.Top - m.Top) <= 2 && Math.Abs(wr.Right - m.Right) <= 2 && Math.Abs(wr.Bottom - m.Bottom) <= 2;
            return full ? Canvas(m.Bottom - m.Top, ScreenAspect) : default;
        }
        catch { return default; }
    }

    /// <summary>The fixed picture size this recording was started with ((0, 0): the window's own shape).</summary>
    public (int W, int H) CanvasUsed { get; private set; }

    /// <summary>
    /// The game went full screen (or left it, or changed resolution) since this recording started, so stretched
    /// resolutions would now be recorded boxed in or squeezed: the caller restarts the recording to follow it. This is
    /// what makes stretched res work on its own, with nothing to set up, even when a game starts windowed in its menus.
    /// </summary>
    public bool StretchChanged => _window != IntPtr.Zero && _s.StretchToScreen && ScreenAspect > 0 && OperatingSystem.IsWindows()
        && !IsIconic(_window) && StretchCanvas() != CanvasUsed;   // alt-tabbed out (minimized) isn't a change

    [System.Runtime.InteropServices.DllImport("user32.dll")] static extern bool IsIconic(IntPtr hwnd);

    /// <summary>An even-sized picture of the given height in the screen's shape.</summary>
    internal static (int W, int H) Canvas(int height, double aspect)
    {
        if (height <= 0 || aspect <= 0) return default;
        int h = height / 2 * 2;
        return ((int)Math.Round(h * aspect / 2) * 2, h);
    }

    [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
    struct RECT { public int Left, Top, Right, Bottom; }
    [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
    struct MONITORINFO { public int cbSize; public RECT rcMonitor, rcWork; public uint dwFlags; }
    [System.Runtime.InteropServices.DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr hwnd, out RECT rect);
    [System.Runtime.InteropServices.DllImport("user32.dll")] static extern IntPtr MonitorFromWindow(IntPtr hwnd, uint flags);
    [System.Runtime.InteropServices.DllImport("user32.dll")] static extern bool GetMonitorInfo(IntPtr monitor, ref MONITORINFO info);

    /// <summary>Names of the sound tracks being recorded, in order (track 1 is always all sound).</summary>
    public List<string> TrackTitles { get; } = new();
    public long BufferBytes => _ring.Bytes;
    /// <summary>What the replay takes in Pulse's memory (small when it's kept on disk).</summary>
    public long MemoryBytes => _ring.MemoryBytes;
    public bool OnDisk => _ring.OnDisk;
    /// <summary>What FFmpeg (the recorder) takes, as Task Manager shows it.</summary>
    public long RecorderMemory => Native.TaskManagerMemory(_ffmpeg);
    /// <summary>True once any picture has arrived (false means the video path never worked on this PC).</summary>
    public bool HadVideo => _ring.SecondsSinceVideo(Now) >= 0;
    /// <summary>
    /// 0 = fastest (frames stay on the graphics card), 1 = frames copied once and converted (works with every
    /// driver and window size), 2 = that at 1080p. Pulse steps down when a level gives no picture.
    /// </summary>
    public int VideoLevel { get; init; }
    /// <summary>True when the recorder got first place on the graphics card (needs administrator rights).</summary>
    public bool GpuFirst { get; private set; }
    /// <summary>Set when the HDR step gave no picture on this PC: recordings go the plain way until Vanta restarts.</summary>
    public static bool HdrStepOff;
    /// <summary>The recorded screen is in Windows HDR.</summary>
    public bool HdrScreen { get; private set; }
    /// <summary>Windows' SDR white level (nits) the HDR picture is brought back to; 0 when it isn't (no HDR, or an
    /// encoder that can't).</summary>
    public double SdrWhite { get; private set; }
    public double BufferSeconds => _ring.HeldSeconds(Now);
    /// <summary>The game whose sound has its own track (0: none, it started after this recording did).</summary>
    public int GamePid => _gamePid;
    public int ExitCode => _ffmpeg is { HasExited: true } p ? p.ExitCode : 0;
    /// <summary>The last lines FFmpeg printed (shown when recording fails).</summary>
    public string LastError
    {
        get { lock (_log) { var lines = _log.ToString().Split('\n', StringSplitOptions.RemoveEmptyEntries); return string.Join("\n", lines.TakeLast(4)).Trim(); } }
    }

    double Now => _clock.Elapsed.TotalSeconds;

    /// <summary>CPU time FFmpeg has used, for the "what Clips costs" readout.</summary>
    public TimeSpan CpuTime { get { try { return _ffmpeg?.TotalProcessorTime ?? TimeSpan.Zero; } catch { return TimeSpan.Zero; } } }

    public void Start()
    {
        string id = $"pulse-clips-{Environment.ProcessId}-{Guid.NewGuid():N}";
        NamedPipeServerStream gamePipe = null, micPipe = null;
        if (_s.GameAudio)
        {
            _game = AudioCapture.GameSound();
            _game.Volume = _s.GameVolume / 100f;
            _game.Start();
            gamePipe = new NamedPipeServerStream(id + "-game", PipeDirection.Out, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous, 0, 1 << 16);
        }
        if (_s.Microphone)
        {
            _mic = AudioCapture.Microphone(_s.MicDevice);
            _mic.Volume = _s.MicVolume / 100f;
            _mic.Start();
            micPipe = new NamedPipeServerStream(id + "-mic", PipeDirection.Out, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous, 0, 1 << 16);
        }

        // Separate tracks per app (game, Discord, music) so a clip can mute any of them later.
        var appPipes = new List<(string Title, string Pipe, NamedPipeServerStream Server, AudioCapture Capture)>();
        if (_s.AppTracks && _s.GameAudio && AudioCapture.AppCaptureSupported)
        {
            foreach (var (title, pid) in AppAudio.Sources(_gamePid))
            {
                var cap = AudioCapture.App(pid);
                cap.Volume = _s.GameVolume / 100f;
                cap.Start();
                var name = $"{id}-app{appPipes.Count}";
                appPipes.Add((title, $@"\\.\pipe\{name}", new NamedPipeServerStream(name, PipeDirection.Out, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous, 0, 1 << 16), cap));
                _apps.Add((title, cap));
            }
        }

        InputQueue = Ffmpeg.InputQueueOption;
        // Windows HDR on the screen being recorded: Vanta's encoder brings it back to normal brightness (see Arguments).
        var screen = _window != IntPtr.Zero ? HdrDisplay.ForWindow(_window) : HdrDisplay.ForScreenIndex(Math.Max(0, _s.Monitor));
        HdrScreen = screen.Hdr;
        SdrWhite = screen.Hdr && !HdrStepOff && Ffmpeg.TakesHdrToSdr ? screen.SdrWhiteNits : 0;
        var args = Arguments(_s, _encoder, gamePipe != null ? $@"\\.\pipe\{id}-game" : null, micPipe != null ? $@"\\.\pipe\{id}-mic" : null, _window,
            appPipes.Select(a => (a.Title, a.Pipe)).ToList(), TrackTitles, VideoLevel, CanvasUsed = StretchCanvas(),
            SdrWhite, _window == IntPtr.Zero && SdrWhite > 0 ? HdrDisplay.MonitorAt(Math.Max(0, _s.Monitor)) : IntPtr.Zero);
        _ffmpeg = Process.Start(Ffmpeg.Start(args, redirectOut: true))!;
        // Capture must never wait for the game: at below-normal priority (what Pulse used before) a game loading the CPU
        // made it miss its moment, and clips lost about one frame in 50 (a steady micro-stutter). On the graphics
        // card's own encoder the recorder needs very little CPU, so it can be first in line without costing the game.
        // When frames are copied to the CPU (the compatible ways, or the CPU encoder) it uses real CPU, so it stays level.
        try { _ffmpeg.PriorityClass = RecorderPriority(_encoder, VideoLevel); } catch { }
        // The same on the graphics card. A game holding it near 100% (a boss fight full of effects) left the recorder's
        // small copy of each frame waiting behind the game's work: clips ran smooth, then dropped to 10-15 frames a
        // second for the rest of the fight. Going first on the card costs the game next to nothing (OBS does the same).
        GpuFirst = Native.RaiseGpuPriority(_ffmpeg);

        if (gamePipe != null) _tasks.Add(Pump(gamePipe, _game));
        if (micPipe != null) _tasks.Add(Pump(micPipe, _mic));
        foreach (var a in appPipes) _tasks.Add(Pump(a.Server, a.Capture));
        _tasks.Add(ReadVideo());
        _tasks.Add(Task.Run(ReadLog));
    }

    internal static ProcessPriorityClass RecorderPriority(Encoder e, int videoLevel) =>
        e.Hardware && videoLevel < GpuSteps(e) ? ProcessPriorityClass.AboveNormal : ProcessPriorityClass.Normal;

    /// <summary>How many of the video steps keep the picture on the graphics card (see <see cref="Arguments"/>).</summary>
    internal static int GpuSteps(Encoder e) => e.TakesGpuFrames ? 2 : 1;

    /// <summary>The last video step there is: the processor at 1080p.</summary>
    public static int MaxVideoLevel(Encoder e) => GpuSteps(e) + 1;

    /// <summary>Where the picture goes at a video step, for the log.</summary>
    public static string VideoPath(Encoder e, int videoLevel) =>
        videoLevel < GpuSteps(e) ? "on the graphics card" : videoLevel == GpuSteps(e) ? "converted on the processor" : "converted on the processor, at 1080p";

    /// <summary>The last video step for this recorder's encoder.</summary>
    public int MaxLevel => MaxVideoLevel(_encoder);

    /// <summary>False for FFmpeg builds that refuse -thread_queue_size on inputs (see <see cref="Ffmpeg.InputQueueOption"/>).</summary>
    internal static bool InputQueue = true;
    static string Queue(int n) => InputQueue ? $"-thread_queue_size {n} " : "";

    /// <summary>The FFmpeg command line. Exposed for tests.</summary>
    internal static string Arguments(ClipSettings s, Encoder e, string gamePipe, string micPipe, IntPtr window = default,
        IReadOnlyList<(string Title, string Pipe)> apps = null, List<string> titles = null, int videoLevel = 0, (int W, int H) canvas = default,
        double sdrWhite = 0, IntPtr monitor = default)
    {
        apps ??= Array.Empty<(string, string)>();
        titles ??= new List<string>();
        titles.Clear();
        var a = new List<string> { "-hide_banner", "-loglevel", "warning", "-nostats" };
        int fps = Math.Clamp(s.Fps, 24, 240);
        int cursor = s.RecordCursor ? 1 : 0;

        // Input 0: grabbed on the graphics card. Either the game's own window (Windows Graphics Capture, which keeps
        // working when the game changes display mode or moves screens; no yellow border, size kept and rounded to even
        // numbers for the encoder), or the whole display (Desktop Duplication).
        // A full-screen game with stretching on gets a fixed picture in the screen's shape that the game fills
        // (resize_mode=scale), so a stretched resolution is recorded stretched; otherwise the window's own size, and a
        // window that changes size is fitted inside it (scale_aspect).
        // A screen in Windows HDR (sdrWhite > 0, only with Vanta's own encoder): captured as HDR and brought back to
        // normal brightness on the graphics card, with SDR white where Windows shows it. Before, everything brighter
        // than that came out flat white. A whole HDR screen goes through the same capture (by its monitor handle).
        string hdr = sdrWhite > 0 ? ":sdr_white=" + sdrWhite.ToString("0", CultureInfo.InvariantCulture) : "";
        if (window != IntPtr.Zero && canvas.W > 0 && canvas.H > 0)
            a.Add($"{Queue(64)}-f lavfi -i gfxcapture=hwnd={(long)window}:capture_cursor={cursor}:capture_border=0:display_border=0:max_framerate={fps}:resize_mode=scale:width={canvas.W}:height={canvas.H}{hdr}");
        else if (window != IntPtr.Zero)
            a.Add($"{Queue(64)}-f lavfi -i gfxcapture=hwnd={(long)window}:capture_cursor={cursor}:capture_border=0:display_border=0:max_framerate={fps}:resize_mode=scale_aspect:width=-2:height=-2{hdr}");
        else if (sdrWhite > 0 && monitor != IntPtr.Zero)
        {
            a.Add($"{Queue(64)}-f lavfi -i gfxcapture=hmonitor={(long)monitor}:capture_cursor={cursor}:display_border=0:max_framerate={fps}{hdr}");
            window = monitor; // a frame comes when the screen changes: made steady below, like a window
        }
        else
            a.Add($"{Queue(64)}-f lavfi -i ddagrab=output_idx={Math.Max(0, s.Monitor)}:framerate={fps}:draw_mouse={cursor}");
        // Window capture sends a frame when the game draws one; make it a steady frame rate like the screen capture.
        string src = window != IntPtr.Zero ? $"[0:v]fps={fps}," : "[0:v]";
        int next = 1;
        int gameIn = -1, micIn = -1;
        int offset = Math.Clamp(s.AudioOffsetMs, -500, 500);
        string shift = offset == 0 ? "" : $"-itsoffset {(offset / 1000.0).ToString("0.###", CultureInfo.InvariantCulture)} ";
        string Raw(string pipe) => $"{Queue(128)}{shift}-f f32le -ar {AudioCapture.Rate} -ac 2 -i {pipe}";
        if (gamePipe != null) { a.Add(Raw(gamePipe)); gameIn = next++; }
        if (micPipe != null) { a.Add(Raw(micPipe)); micIn = next++; }

        // Video. Each step down is only taken when the one before gave no picture on this PC (see MaxVideoLevel):
        //  NVIDIA/AMD: 0 = the captured frames straight to the encoder (native size), or resized on the graphics card
        //              for a chosen size; 1 = converted (and resized) on the graphics card; 2 = copied to the processor
        //              and converted there; 3 = the same at 1080p.
        //  Intel/CPU:  0 = mapped to Quick Sync (native) or the processor; 1 = the processor; 2 = the processor at 1080p.
        // The processor steps cost over a whole CPU core at high frame rates (each frame copied off the card and
        // converted), so they're the last resort: before, a chosen size or one failed start sent every frame that way.
        int h = s.Resolution switch { "1440" => 1440, "1080" => 1080, "720" => 720, _ => 0 };
        int gpuSteps = GpuSteps(e);
        int cpuStep = videoLevel - gpuSteps;          // < 0 while still on the graphics card
        if (cpuStep >= 1 && (h == 0 || h > 1080)) h = 1080;
        string v;
        // Even sizes (a game window can be any size; encoders need even ones).
        string gpuSize = h == 0 ? "width=trunc(iw/2)*2:height=trunc(ih/2)*2" : $"width=-2:height={h}";
        if (e.TakesGpuFrames && videoLevel == 0 && h == 0) v = src + "null[v]";
        else if (e.TakesGpuFrames && cpuStep < 0) v = src + $"scale_d3d11={gpuSize}:format=nv12[v]";
        else if (h == 0 && videoLevel == 0 && e.Vendor == "Intel") v = src + "hwmap=derive_device=qsv,format=qsv[v]";
        else if (h == 0) v = src + "hwdownload,format=bgra,scale=trunc(iw/2)*2:trunc(ih/2)*2,format=nv12[v]";
        else v = src + $"hwdownload,format=bgra,scale=-2:{h}:flags=bilinear,format=nv12[v]";

        var appIn = new List<int>();
        foreach (var app in apps) { a.Add(Raw(app.Pipe)); appIn.Add(next++); }

        var filters = new List<string> { v };
        var maps = new List<string> { "-map", "[v]" };
        // With game sound and a microphone, both are also kept on their own: the microphone, and everything you heard
        // without it. Muting the microphone in a clip then keeps all the game's sound. (Before, with app tracks on,
        // muting the mic left only the app tracks, and a game that started after the recording had no track of its
        // own, so its sound went too.)
        bool micTrack = micIn >= 0 && gameIn >= 0;
        bool gameTrack = gameIn >= 0 && micIn >= 0;
        // Track 1: everything mixed (what Discord and players play).
        if (gameIn >= 0 && micIn >= 0)
        {
            string g = gameIn + ":a", m = micIn + ":a";
            if (gameTrack) { filters.Add($"[{gameIn}:a]asplit=2[g1][g2]"); g = "g1"; }
            if (micTrack) { filters.Add($"[{micIn}:a]asplit=2[m1][m2]"); m = "m1"; }
            // A gentle limiter: game and voice added together can go over full scale, which crackles in the clip.
            filters.Add($"[{g}][{m}]amix=inputs=2:duration=longest:dropout_transition=0:normalize=0,alimiter=limit=0.97:level=0[mix]");
            maps.AddRange(new[] { "-map", "[mix]" });
        }
        else if (gameIn >= 0) maps.AddRange(new[] { "-map", $"{gameIn}:a" });
        else if (micIn >= 0) maps.AddRange(new[] { "-map", $"{micIn}:a" });
        if (gameIn >= 0 || micIn >= 0) titles.Add("All sound");
        // Then one track per app, the game sound without the mic, and the mic alone.
        for (int i = 0; i < appIn.Count; i++) { maps.AddRange(new[] { "-map", $"{appIn[i]}:a" }); titles.Add(apps[i].Title); }
        if (gameTrack) { maps.AddRange(new[] { "-map", "[g2]" }); titles.Add(appIn.Count > 0 ? ClipLibrary.WithoutMicTrack : "Game"); }
        if (micTrack) { maps.AddRange(new[] { "-map", micIn >= 0 && gameIn < 0 ? $"{micIn}:a" : "[m2]" }); titles.Add("Microphone"); }

        // The picture gets its own filter graph (FFmpeg runs each graph on its own thread), so the picture never waits
        // on a sound source. In one shared graph, a sound source arriving a little late held up the video, its short
        // queue (8 frames) overflowed and frames were thrown away: clips stuttered with steady 150 ms gaps.
        a.Add("-filter_complex \"" + filters[0] + "\"");
        if (filters.Count > 1) a.Add("-filter_complex \"" + string.Join(";", filters.Skip(1)) + "\"");
        a.AddRange(maps);
        // Pixel rate decides how hard the encoder can work: native is assumed 1440p when not known.
        int outH = h > 0 ? h : 1440;
        a.Add(Encoders.Options(e, Math.Clamp(s.BitrateMbps, 2, 150), fps, (long)outH * outH * 16 / 9 * fps, light: window == IntPtr.Zero, record: true));
        // 256 kb/s per track: clean at any volume. Each extra app track is a copy of part of the sound.
        if (gameIn >= 0 || micIn >= 0) a.Add("-c:a aac -b:a 256k");
        a.Add("-f mpegts -mpegts_start_pid 0x100 -mpegts_flags +initial_discontinuity pipe:1");
        return string.Join(" ", a);
    }

    /// <summary>Feeds one audio source to FFmpeg at exactly real time, filling gaps with silence so sound stays in sync.</summary>
    Task Pump(NamedPipeServerStream pipe, AudioCapture source) => Task.Run(async () =>
    {
        try
        {
            await pipe.WaitForConnectionAsync(_stop.Token);
            source.Trim(0); // start fresh: drop anything captured before FFmpeg was ready
            var clock = Stopwatch.StartNew();
            long written = 0; // floats
            var buf = new float[AudioCapture.Rate * 2 / 5];
            var bytes = new byte[buf.Length * 4];
            while (!_stop.IsCancellationRequested)
            {
                await Task.Delay(10, _stop.Token);
                long due = (long)(clock.Elapsed.TotalSeconds * AudioCapture.Rate) * 2 - written;
                if (due <= 0) continue;
                // Keep the capture queue short (under 100 ms) so the delay between picture and sound stays small.
                source.Trim(AudioCapture.Rate * 2 / 10);
                int want = (int)Math.Min(due, buf.Length);
                int got = source.Read(buf, want);
                if (got < want) Array.Clear(buf, got, want - got); // nothing playing: silence
                Buffer.BlockCopy(buf, 0, bytes, 0, want * 4);
                await pipe.WriteAsync(bytes.AsMemory(0, want * 4), _stop.Token);
                written += want;
            }
        }
        catch (OperationCanceledException) { }
        catch (IOException) { } // FFmpeg closed the pipe
        finally { try { pipe.Dispose(); } catch { } }
    });

    /// <summary>
    /// Takes FFmpeg's output as fast as it comes, on its own high-priority thread, and hands it to a second thread
    /// that stores it (memory or disk). FFmpeg's output pipe is small: if Pulse stops reading for even a few
    /// milliseconds (a slow disk moment, a busy thread pool), FFmpeg has to wait, the frames it captures meanwhile are
    /// lost, and clips stutter with 80-150 ms gaps. Reading never waits on storing now.
    /// </summary>
    Task ReadVideo()
    {
        var queue = new System.Collections.Concurrent.BlockingCollection<(byte[] Data, int Length, double At)>(1024);
        var store = new Thread(() =>
        {
            try
            {
                foreach (var (data, length, at) in queue.GetConsumingEnumerable())
                {
                    _ring.Write(data.AsSpan(0, length), at);
                    System.Buffers.ArrayPool<byte>.Shared.Return(data);
                }
            }
            catch { }
        }) { IsBackground = true, Name = "Vanta replay store", Priority = ThreadPriority.AboveNormal };
        store.Start();
        var done = new TaskCompletionSource();
        var read = new Thread(() =>
        {
            try
            {
                var s = _ffmpeg.StandardOutput.BaseStream;
                while (!_stop.IsCancellationRequested)
                {
                    var buf = System.Buffers.ArrayPool<byte>.Shared.Rent(1 << 16);
                    int n = s.Read(buf, 0, 1 << 16);
                    if (n <= 0) { System.Buffers.ArrayPool<byte>.Shared.Return(buf); break; }
                    // The time it arrived, so a slow store doesn't shift the replay's clock.
                    if (!queue.TryAdd((buf, n, Now))) System.Buffers.ArrayPool<byte>.Shared.Return(buf); // storage stuck for seconds: drop, never block FFmpeg
                }
            }
            catch { }
            finally { queue.CompleteAdding(); store.Join(2000); done.TrySetResult(); }
        }) { IsBackground = true, Name = "Vanta replay reader", Priority = ThreadPriority.Highest };
        read.Start();
        return done.Task;
    }

    async Task ReadLog()
    {
        try
        {
            string line;
            while ((line = await _ffmpeg.StandardError.ReadLineAsync(_stop.Token)) != null)
                lock (_log) { _log.WriteLine(line); if (_log.GetStringBuilder().Length > 20_000) _log.GetStringBuilder().Remove(0, 10_000); }
        }
        catch { }
    }

    /// <summary>
    /// Saves the last <paramref name="seconds"/> as an MP4 in <paramref name="folder"/>. The recording keeps running.
    /// Copying from memory and repackaging takes a second or two; nothing is re-encoded.
    /// </summary>
    public async Task<string> Save(string folder, string name, double seconds, CancellationToken ct = default)
    {
        Directory.CreateDirectory(folder);
        var ts = Path.Combine(Path.GetTempPath(), $"pulse-clip-{Guid.NewGuid():N}.ts");
        try
        {
            double now = Now, clipStart = _ring.StartTimeFor(seconds, now);
            // Writing the replay out (tens of MB) happens on a worker: pressing the key never hitches the app.
            double capStart = clipStart, capEnd = now, len = seconds + 1.5, lead = 0;
            DateTime startWall = DateTime.Now;
            long n = await Task.Run(() =>
            {
                long written;
                using (var f = File.Create(ts)) written = _ring.SaveTo(f, seconds, now);
                // Where the clip really starts and ends in time, by its capture timestamps (not when FFmpeg's output got
                // here), so the keys and clicks overlay, bookmarks and kills line up with the picture exactly.
                double at = Now;
                capStart = _ring.CaptureStartFor(seconds, now, clipStart);
                // The clip starts on its first picture (sound from before it is left out), and the inputs with it.
                // A few ms short, rounded down: the keyframe the clip opens on must never be cut.
                lead = Math.Max(0, Math.Floor((_ring.PictureLeadFor(seconds, now) - 0.005) * 1000) / 1000);
                capStart += lead;
                capEnd = Math.Min(_ring.LastCapture(at), capStart + len); // -t below caps the length
                startWall = DateTime.Now - TimeSpan.FromSeconds(Math.Max(0, at - capStart));
                return written;
            }, ct);
            if (n == 0) throw new InvalidOperationException("There's nothing in the replay yet. It fills up a few seconds after a game starts.");
            var mp4 = UniquePath(folder, name);
            // -t caps the length even if keyframes were far apart (the clip starts at a keyframe, so it's never shorter).
            var stretch = await StretchFor(ts);
            string skip = lead > 0 ? $" -ss {lead.ToString("0.###", CultureInfo.InvariantCulture)}" : "";
            var (code, err) = await CopyOut(ts, mp4, a => $"-hide_banner -loglevel error -y {Probe} -i \"{ts}\" {a}{stretch}{skip} -t {len.ToString("0.###", CultureInfo.InvariantCulture)}", ct, 120_000);
            if (code != 0 || !File.Exists(mp4)) throw new InvalidOperationException("FFmpeg couldn't save the clip: " + err.Trim());
            ClipLibrary.SaveMarks(mp4, MarksBetween(capStart, capEnd));
            LastRange = (_startAbs + capStart, _startAbs + capEnd);
            LastEnd = startWall + TimeSpan.FromSeconds(capEnd - capStart);
            ClipLibrary.SaveAspect(mp4, _stretchAspect);
        return mp4;
        }
        finally { try { File.Delete(ts); } catch { } }
    }

    /// <summary>Saves the newest frame of the replay as a PNG (the last half second is decoded; the last frame wins).</summary>
    public async Task<string> SaveScreenshot(string folder, string name, CancellationToken ct = default)
    {
        Directory.CreateDirectory(folder);
        var ts = Path.Combine(Path.GetTempPath(), $"pulse-shot-{Guid.NewGuid():N}.ts");
        try
        {
            double now = Now;
            long n = await Task.Run(() => { using var f = File.Create(ts); return _ring.SaveTo(f, 0.5, now); }, ct);
            if (n == 0) throw new InvalidOperationException("There's nothing in the replay yet. It fills up a few seconds after a game starts.");
            var png = Path.ChangeExtension(UniquePath(folder, name), ".png");
            var (code, err) = await Ffmpeg.Run($"-hide_banner -loglevel error -y -i \"{ts}\" -an -update 1 \"{png}\"", ct, 60_000);
            if (code != 0 || !File.Exists(png)) throw new InvalidOperationException("FFmpeg couldn't save the screenshot: " + err.Trim());
            return png;
        }
        finally { try { File.Delete(ts); } catch { } }
    }

    // ───────── Bookmarks and long recordings ─────────

    readonly List<double> _marks = new();   // bookmark times on the recorder's clock
    FileStream _session;
    string _sessionTs, _sessionName;
    double _sessionStart;

    /// <summary>A long recording is being written (start/stop hotkey).</summary>
    public bool SessionActive => _session != null;
    public double SessionSeconds => _session != null ? Now - _sessionStart : 0;

    /// <summary>Marks this moment. Saved clips and long recordings that include it show a marker on the timeline.</summary>
    public void AddBookmark()
    {
        lock (_marks)
        {
            _marks.Add(Now);
            _marks.RemoveAll(m => Now - m > Math.Max(_s.ReplaySeconds, 600) + 60 && (_session == null || m < _sessionStart));
        }
    }

    List<double> MarksBetween(double from, double to)
    {
        lock (_marks) return _marks.Where(m => m >= from && m <= to).Select(m => Math.Round(m - from, 2)).ToList();
    }

    /// <summary>Starts writing everything to a file until <see cref="StopSession"/> (memory use stays the same).</summary>
    public void StartSession(string folder, string name)
    {
        if (_session != null) return;
        Directory.CreateDirectory(folder);
        _sessionTs = Path.Combine(folder, $".recording-{Guid.NewGuid():N}.ts");
        _sessionName = name;
        _session = new FileStream(_sessionTs, FileMode.Create, FileAccess.Write, FileShare.Read, 1 << 20);
        _sessionStart = Now;
        _ring.StartTap(_session);
    }

    /// <summary>Finishes the long recording as an MP4 next to the clips. Returns its path.</summary>
    public async Task<string> StopSession(string folder)
    {
        var f = _session;
        if (f == null) return null;
        _session = null;
        _ring.StopTap(f);
        var marks = MarksBetween(_sessionStart, Now);
        LastRange = (_startAbs + _sessionStart, _startAbs + Now);
        try { await f.FlushAsync(); } catch { }
        f.Dispose();
        try
        {
            var mp4 = UniquePath(folder, _sessionName + " session");
            var stretch = await StretchFor(_sessionTs);
            var (code, err) = await CopyOut(_sessionTs, mp4, a => $"-hide_banner -loglevel error -y {Probe} -i \"{_sessionTs}\" {a}{stretch}", default, 30 * 60_000);
            if (code != 0 || !File.Exists(mp4)) throw new InvalidOperationException("FFmpeg couldn't finish the recording: " + err.Trim());
            ClipLibrary.SaveMarks(mp4, marks);
            ClipLibrary.SaveAspect(mp4, _stretchAspect);
        return mp4;
        }
        finally { try { File.Delete(_sessionTs); } catch { } }
    }

    // ───────── A match kept for highlights ─────────

    FileStream _tape;
    string _tapePath;

    /// <summary>A whole match is being written to a temporary file, to cut highlights from when it ends.</summary>
    public bool TapeActive => _tape != null;
    public double TapeSeconds => _tape != null ? Now - _tapeStarted : 0;
    double _tapeStarted;

    /// <summary>Starts keeping everything in a temporary file (deleted after the highlights are cut). Memory use stays the same.</summary>
    public void StartTape(string folder)
    {
        if (_tape != null) return;
        Directory.CreateDirectory(folder);
        _tapePath = Path.Combine(folder, $".match-{Guid.NewGuid():N}.ts");
        _tape = new FileStream(_tapePath, FileMode.Create, FileAccess.Write, FileShare.Read, 1 << 20);
        _tapeStarted = Now;
        _ring.StartTap(_tape);
    }

    /// <summary>Stops the match file. Returns its path and the local time its first frame was recorded, or null.</summary>
    public (string Path, DateTime Start)? StopTape()
    {
        var f = _tape;
        if (f == null) return null;
        _tape = null;
        double first = _ring.StopTap(f);
        try { f.Flush(); } catch { }
        f.Dispose();
        if (first < 0) { try { File.Delete(_tapePath); } catch { } return null; }
        return (_tapePath, DateTime.Now - TimeSpan.FromSeconds(Now - first));
    }

    /// <summary>Deletes a match file Pulse made (only ".match-….ts" files: never anything else).</summary>
    public static void DeleteTape(string path)
    {
        if (string.IsNullOrEmpty(path)) return;
        var name = Path.GetFileName(path);
        if (!name.StartsWith(".match-", StringComparison.Ordinal) || !name.EndsWith(".ts", StringComparison.Ordinal)) return;
        try { File.Delete(path); } catch { }
    }

    /// <summary>Match files left behind by a crash or a power cut (older than 3 hours), except <paramref name="keep"/>.</summary>
    public static void DeleteOldTapes(string folder, string keep = null)
    {
        try
        {
            foreach (var f in Directory.EnumerateFiles(folder, ".match-*.ts"))
                if (f != keep && File.GetLastWriteTimeUtc(f) < DateTime.UtcNow.AddHours(-3)) DeleteTape(f);
        }
        catch { }
    }

    /// <summary>
    /// Cuts <paramref name="seconds"/> from <paramref name="from"/> seconds into a match file as an MP4 clip (no
    /// re-encoding, so it starts at the keyframe just before). Returns its path.
    /// </summary>
    public async Task<string> CutTape(string tape, double from, double seconds, string folder, string name, CancellationToken ct = default)
    {
        Directory.CreateDirectory(folder);
        var mp4 = UniquePath(folder, name);
        string ss = Math.Max(0, from).ToString("0.###", CultureInfo.InvariantCulture), len = seconds.ToString("0.###", CultureInfo.InvariantCulture);
        var stretch = await StretchFor(tape);
        var (code, err) = await CopyOut(tape, mp4, a => $"-hide_banner -loglevel error -y {Probe} -ss {ss} -i \"{tape}\" {a}{stretch} -t {len}", ct, 300_000);
        if (code != 0 || !File.Exists(mp4)) throw new InvalidOperationException("FFmpeg couldn't cut the highlight: " + err.Trim());
        ClipLibrary.SaveAspect(mp4, _stretchAspect);
        return mp4;
    }

    /// <summary>Names each sound track in the MP4 so the trimmer can show them (MPEG-TS can't carry names).</summary>
    /// <summary>
    /// How far FFmpeg reads into a recording to learn each track's format. Its default (5 MB) is a third of a second
    /// at 120 Mb/s, and the recording's sound arrives in bursts up to 0.7 s apart: a sound track that had nothing in
    /// that window had "sample rate not set", and the whole clip failed to save.
    /// </summary>
    internal const string Probe = "-probesize 64M -analyzeduration 10M";

    /// <summary>
    /// Copies a recording into an MP4 with every track. If a sound track still can't be read (an app that made no sound
    /// at all), saves the clip without that track instead of failing: the picture and the other tracks matter more.
    /// <paramref name="args"/> gets the -map options and returns the rest of FFmpeg's input options.
    /// </summary>
    async Task<(int Code, string Err)> CopyOut(string input, string mp4, Func<string, string> args, CancellationToken ct, int timeoutMs)
    {
        string Tail(IReadOnlyList<string> titles) => $"{TitleArgs(titles)} -movflags +faststart \"{mp4}\"";
        var r = await Ffmpeg.Run(args("-map 0 -c copy") + Tail(TrackTitles), ct, timeoutMs);
        if (r.Code == 0 && File.Exists(mp4)) return r;
        if (!r.Err.Contains("sample rate not set") && !r.Err.Contains("Could not write header")) return r;
        var (_, info) = await Ffmpeg.Run($"-hide_banner {Probe} -i \"{input}\"", ct, 60_000); // no output: lists the tracks
        var bad = UnreadableAudio(info);
        if (bad.Count == 0) return r;
        var keep = TrackTitles.Where((_, i) => !bad.Contains(i)).ToList();
        var map = "-map 0 " + string.Join(" ", bad.Select(i => $"-map -0:a:{i}")) + " -c copy";
        try { File.Delete(mp4); } catch { }
        return await Ffmpeg.Run(args(map) + Tail(keep), ct, timeoutMs);
    }

    /// <summary>The sound tracks (0 = the first sound track) that FFmpeg lists with no sample rate.</summary>
    internal static List<int> UnreadableAudio(string ffmpegInfo)
    {
        var bad = new List<int>();
        int a = 0;
        foreach (var line in ffmpegInfo.Split('\n'))
        {
            if (!System.Text.RegularExpressions.Regex.IsMatch(line, @"^\s*Stream #\d+:\d+.*?: Audio:")) continue;
            if (!System.Text.RegularExpressions.Regex.IsMatch(line, @"\b[1-9]\d* Hz\b")) bad.Add(a);
            a++;
        }
        return bad;
    }

    internal static string TitleArgs(IReadOnlyList<string> titles)
    {
        var sb = new System.Text.StringBuilder();
        for (int i = 0; i < titles.Count; i++)
        {
            var t = titles[i].Replace("\"", "");
            sb.Append($" -metadata:s:a:{i} title=\"{t}\" -metadata:s:a:{i} handler_name=\"{t}\"");
        }
        return sb.ToString();
    }

    internal static string UniquePath(string folder, string name)
    {
        foreach (var c in Path.GetInvalidFileNameChars()) name = name.Replace(c, ' ');
        name = string.Join(" ", name.Split(' ', StringSplitOptions.RemoveEmptyEntries));
        if (name.Length > 80) name = name[..80].Trim();
        var stamp = DateTime.Now.ToString("yyyy-MM-dd HH-mm-ss", CultureInfo.InvariantCulture);
        var path = Path.Combine(folder, $"{name} {stamp}.mp4");
        for (int i = 2; File.Exists(path); i++) path = Path.Combine(folder, $"{name} {stamp} ({i}).mp4");
        return path;
    }

    public void Dispose()
    {
        // A match kept for highlights is dropped (it's only temporary).
        if (StopTape() is { } t) try { File.Delete(t.Path); } catch { }
        // A long recording still running is finished first, so nothing recorded is lost.
        if (_session != null) try { StopSession(Path.GetDirectoryName(_sessionTs)).Wait(TimeSpan.FromMinutes(5)); } catch { }
        _stop.Cancel();
        try
        {
            if (_ffmpeg is { HasExited: false })
            {
                // "q" asks FFmpeg to stop cleanly; kill it if it doesn't.
                try { _ffmpeg.StandardInput.Write('q'); _ffmpeg.StandardInput.Flush(); } catch { }
                if (!_ffmpeg.WaitForExit(2000)) _ffmpeg.Kill(true);
            }
        }
        catch { }
        try { Task.WaitAll(_tasks.ToArray(), 2000); } catch { }
        _game?.Dispose();
        _mic?.Dispose();
        foreach (var (_, c) in _apps) c.Dispose();
        _ffmpeg?.Dispose();
        _ring.Dispose();
    }
}
