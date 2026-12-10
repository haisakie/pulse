using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Threading;
using Pulse.Core;
using Pulse.Core.Clips;
using Pulse.Core.Measurement;

namespace Pulse.Ui;

public enum ClipsState { Off, NeedsSetup, WaitingForGame, Recording, Problem }

/// <summary>
/// Runs Clips while Pulse is open (or in the tray): starts the instant replay when a game is playing and stops it when
/// the game closes, listens for the save hotkey, saves clips and keeps the folder under its size limit.
/// </summary>
public static class ClipsService
{
    static ClipSettings S => TweakEngine.State.Clips ??= new ClipSettings();

    static DispatcherTimer _timer;
    static ReplayRecorder _rec;
    static HwndSource _hotkeyWindow;
    static HotkeyHook _hook;
    static bool _hotkeyOk;
    static int _failures;
    static DateTime _retryAfter;
    static string _game;
    static bool _saving;
    static TimeSpan _lastCpu;
    static DateTime _lastCpuAt;

    public static ClipsState State { get; private set; } = ClipsState.Off;
    public static string Problem { get; private set; } = "";
    public static string Game => _game;
    public static Core.Clips.Encoder Encoder => _rec?.Encoder;
    public static bool HotkeyWorks => _hotkeyOk;
    public static bool QuickOk { get; private set; } = true;
    public static bool ShotOk { get; private set; } = true;
    /// <summary>Kept for the Clips page: recording quality is never lowered automatically (as in 0.3.4).</summary>
    public static string FitNote => null;

    public static long BufferBytes => _rec?.BufferBytes ?? 0;
    public static long MemoryBytes => _rec?.MemoryBytes ?? 0;
    /// <summary>Everything clipping costs in memory right now: Pulse itself plus its recorder, as Task Manager counts it.</summary>
    public static long TotalMemory
    {
        get
        {
            using var me = Process.GetCurrentProcess();
            return Native.TaskManagerMemory(me) + (_rec?.RecorderMemory ?? 0);
        }
    }
    public static bool OnDisk => _rec?.OnDisk == true;
    // How far Pulse stepped down the video path after one gave no picture (see ReplayRecorder.VideoLevel).
    static int _videoLevel;
    static int _giveUps;
    public static double BufferSeconds => _rec?.BufferSeconds ?? 0;
    /// <summary>FFmpeg's share of all CPU time since the last call (0..100).</summary>
    public static double CpuPercent
    {
        get
        {
            if (_rec == null) return 0;
            var cpu = _rec.CpuTime;
            var now = DateTime.UtcNow;
            double pct = _lastCpuAt == default ? 0 : (cpu - _lastCpu).TotalMilliseconds / Math.Max((now - _lastCpuAt).TotalMilliseconds, 1) / Environment.ProcessorCount * 100;
            _lastCpu = cpu; _lastCpuAt = now;
            return Math.Max(0, pct);
        }
    }

    /// <summary>Raised on the UI thread whenever the state changes.</summary>
    public static event Action Changed;
    /// <summary>Raised on the UI thread when a clip is saved (its path).</summary>
    public static event Action<string> Saved;
    /// <summary>The game that was being recorded closed (its name).</summary>
    public static event Action<string> GameClosed;

    /// <summary>Call once on the UI thread when Pulse starts.</summary>
    static double _screenAspect;

    public static void Init()
    {
        // Links work like Medal's now (ready before you press Share): turned on once for everyone, can be turned off.
        // Clips always fill the screen's shape (never a box with black bars): the old switch for it is gone, and
        // anyone who had turned it off gets it back on.
        if (!S.StretchToScreen) { S.StretchToScreen = true; TweakEngine.Save(); }
        if (!S.InstantLinksDefaulted) { S.InstantLinks = true; S.InstantLinksDefaulted = true; TweakEngine.Save(); }
        // The Windows user name was once filled in for links on its own (it's the PC's name, not yours to share):
        // taken back out, and you're asked for a name (or Anonymous) the next time you share.
        if (S.LinkNameDefaulted && !S.LinkNameChosen && S.LinkName is { Length: > 0 } n0
            && string.Equals(n0, Environment.UserName, StringComparison.OrdinalIgnoreCase))
        {
            S.LinkName = "";
            TweakEngine.Save();
        }
        try
        {
            int left = Ffmpeg.EndLeftovers();
            if (left > 0) TweakEngine.AddLog("clips", $"Ended {left} recorder(s) an earlier Vanta left running");
            Ffmpeg.DropLegacy();
        }
        catch { }
        // Installed before the encoder got Vanta's name: fetch Vanta Encoder quietly. Recording carries on with the old
        // one meanwhile, and the next recording uses the new one.
        if (Ffmpeg.NeedsRename && Ffmpeg.ExpectedSha256.Length > 0)
            _ = Task.Run(async () =>
            {
                try { await Ffmpeg.Install(null, CancellationToken.None); TweakEngine.AddLog("clips", "Updated the encoder to Vanta Encoder"); }
                catch (Exception ex) { TweakEngine.AddLog("clips", "Couldn't update to Vanta Encoder yet: " + ex.Message); }
            });
        if (_timer != null) return;
        // The screen's real shape, for stretched resolutions (read once; reading monitors takes a moment).
        _ = Task.Run(() =>
        {
            try
            {
                var m = Displays.Enumerate().FirstOrDefault(x => x.IsPrimary);
                // Only the monitor's own report (EDID): the largest mode Windows offers can be a custom stretched-res
                // one (1920×1440 on a 1080p panel), and taking that for the screen squeezed 16:9 clips into 4:3.
                if (m?.EdidNative is { Width: > 0, Height: > 0 } n) _screenAspect = n.Width / (double)n.Height;
            }
            catch { }
            UpdateFill();
        });
        UpdateFill();
        _timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(3) };
        _timer.Tick += (_, _) => Tick();
        _timer.Start();
        RegisterHotkey();
        Tick();
    }

    /// <summary>
    /// Every clip is shown and shared at the screen's own shape, never a box with black bars. Before the monitor's
    /// been read, 16:9.
    /// </summary>
    static void UpdateFill() =>
        ClipLibrary.FillAspect = ClipLibrary.ScreenShape(_screenAspect);

    /// <summary>Settings changed: restart the recording with them.</summary>
    static volatile int _generation;

    public static void Restart()
    {
        _generation++;
        StopRecorder();
        _voice?.Dispose(); _voice = null; VoiceError = null;
        _failures = 0;
        _stalls = 0;
        _screenOnly = IntPtr.Zero;
        _videoLevel = 0;
        _levelHadPicture = false;
        _noPicture = 0;
        _giveUps = 0;
        _retryAfter = default;
        RegisterHotkey();
        Tick();
    }

    public static void Shutdown()
    {
        _generation++;
        _timer?.Stop();
        // Wait for the recorder to really stop (it used to be stopped in the background, and when Pulse closed right
        // away, for an update for example, the recorder could be left running on its own).
        var r = _rec;
        _rec = null;
        try { r?.Dispose(); } catch { }
        ReleaseHooks();
    }

    /// <summary>
    /// Quitting from the window or the tray: the hotkeys and hooks are let go at once on the UI thread, and the recorder
    /// is stopped off it (finishing a long recording can take a while, and the UI thread used to freeze for all of it,
    /// so Quit from the tray looked like it did nothing). Waits at most <paramref name="max"/>.
    /// </summary>
    public static async Task ShutdownAsync(TimeSpan max)
    {
        _generation++;
        _timer?.Stop();
        var r = _rec;
        _rec = null;
        try { ReleaseHooks(); } catch { }
        if (r == null) return;
        var stop = Task.Run(() => { try { r.Dispose(); } catch { } });
        await Task.WhenAny(stop, Task.Delay(max));
    }

    static void ReleaseHooks()
    {
        try { if (_input != null) { InputCapture.Release(); _input = null; } } catch { }
        try { _hook?.Dispose(); } catch { }
        _hook = null;
        try { _voice?.Dispose(); } catch { }
        _voice = null;
        if (_hotkeyWindow != null)
        {
            try
            {
                foreach (var id in new[] { HotkeyId, QuickId, ShotId, SessionId, MarkId }) UnregisterHotKey(_hotkeyWindow.Handle, id);
                _hotkeyWindow.Dispose();
            }
            catch { }
            _hotkeyWindow = null;
        }
    }

    static void Set(ClipsState s, string problem = "")
    {
        if (State == s && Problem == problem) return;
        State = s;
        Problem = problem;
        Changed?.Invoke();
    }

    static bool _ticking;
    static bool _paused;
    /// <summary>Stops recording until set back to false (used by the cost test). Takes effect right away.</summary>
    public static bool Paused { get => _paused; set { _paused = value; Tick(); } }
    static int _stalls;
    static IntPtr _screenOnly; // a game window that couldn't be recorded directly

    /// <summary>Windows 11 can record a window without the yellow border Windows 10 forces, so window capture is 11+ only.</summary>
    static bool CanRecordWindow => Environment.OSVersion.Version.Build >= 22000;

    static IntPtr WantWindow(string game)
    {
        if (game == null || S.Capture != "game" || !CanRecordWindow) return IntPtr.Zero;
        var w = GameDetector.GameWindow;
        return w == _screenOnly ? IntPtr.Zero : w;
    }

    static async void Tick()
    {
        // The timer fires every 3 s; the first start can take longer (FFmpeg tests the encoders), so never overlap.
        if (_ticking) return;
        _ticking = true;
        try { await TickCore(); }
        finally
        {
            _ticking = false;
            try { SyncInput(); } catch { }
            try { SyncVoice(); } catch { }
            try { SyncAwake(); } catch { }
        }
    }

    static async Task TickCore()
    {
        if (!S.Enabled) { StopRecorder(); Set(ClipsState.Off); return; }
        if (!Ffmpeg.Installed) { StopRecorder(); Set(ClipsState.NeedsSetup); return; }
        if (Paused) { StopRecorder(); return; } // the "what Clips costs" test is measuring without it
        if (S.RecordsConsole()) { await TickConsole(); return; }

        // Finding the game and its window reads other processes: never on the window thread.
        var (game, window) = await Task.Run(() => { var g = GameDetector.RunningGame(); return (g, WantWindow(g)); });
        var had = _game;
        _game = game;
        if (had != null && game == null) try { GameClosed?.Invoke(had); } catch { }
        bool want = !S.OnlyWhileGaming || game != null;

        if (!want) { StopRecorder(); Set(ClipsState.WaitingForGame); return; }
        // Record the game's own window when possible (see ClipSettings.Capture): found above.
        if (_rec != null && _rec.Window != IntPtr.Zero && window != _rec.Window && !_rec.Stalled && _rec.Running)
            StopRecorder(); // the game opened a new window (or a different game started): follow it
        // A game started while the recording was already running (it starts on the desktop when "Clip the desktop too"
        // is on): restart once so the game gets its own sound track, and muting Discord in a clip keeps the game.
        else if (_rec != null && _rec.Running && !_rec.Stalled && game != null && game != _appTracksFor && S.AppTracks && S.GameAudio
                 && AudioCapture.AppCaptureSupported && GameDetector.GamePid > 0 && _rec.GamePid != GameDetector.GamePid)
        {
            _appTracksFor = game;
            StopRecorder();
        }

        // A new game starts at the fastest way of recording again (what failed for one game may work for the next).
        if (game != _levelGame) { _levelGame = game; _videoLevel = 0; _momentary = 0; _levelHadPicture = false; _noPicture = 0; }
        // Remember that this way of recording gave a picture for this game: a later stall is the game changing display
        // mode (loading a match, switching to a stretched resolution), never a reason to record worse.
        if (_rec != null && _rec.HadVideo) _levelHadPicture = true;
        if (_rec != null && (_rec.Stalled || !_rec.Running) && !_rec.HadVideo && IsMomentary(_rec.LastError) && _momentary < 6)
        {
            _momentary++;
            // Windows refused the screen for a moment (the lock screen, a UAC prompt, a game switching to exclusive
            // fullscreen): not a sign this way of recording doesn't work here. Try again shortly, same way.
            TweakEngine.AddLog("clips", "Windows didn't share the screen for a moment; trying again");
            StopRecorder();
            _retryAfter = DateTime.Now.AddSeconds(5);
            return;
        }
        if (_rec != null && (_rec.Stalled || !_rec.Running) && !_rec.HadVideo && _videoLevel < _rec.MaxLevel
            && (_levelHadPicture ? _stalls < 5 : ++_noPicture < 3))
        {
            if (_levelHadPicture) _stalls++;
            // No picture yet, but this way worked before for this game (or it's only the first tries): the game is
            // probably switching display mode. Same quality again shortly. (Before, one miss here dropped the
            // recording to a slower, lower-quality path for the rest of the game: clips "randomly" got worse.)
            TweakEngine.AddLog("clips", $"No picture for a moment at video level {_videoLevel}; trying again the same way");
            StopRecorder();
            _retryAfter = DateTime.Now.AddSeconds(3);
            return;
        }
        if (_rec != null && (_rec.Stalled || !_rec.Running) && !_rec.HadVideo && _videoLevel < _rec.MaxLevel)
        {
            _noPicture = 0;
            // No picture at all at this quality (some drivers or window sizes don't take the fastest path, which
            // used to leave Balanced and High recording nothing): try the next, more compatible way.
            TweakEngine.AddLog("clips", $"No picture at video level {_videoLevel}: {_rec.LastError}");
            StopRecorder();
            _videoLevel++;
        }
        else if (_rec != null && (_rec.Stalled || !_rec.Running) && _rec.Window != IntPtr.Zero)
        {
            // Recording just the game's window didn't work here: use the whole screen for this game from now on.
            _screenOnly = _rec.Window;
            StopRecorder();
            window = IntPtr.Zero;
        }
        else if (_rec != null && _rec.Stalled)
        {
            // The picture stopped but FFmpeg is still running (usually a display mode change as a match loads, or a
            // switch to exclusive fullscreen). Restart right away so the replay follows the new mode.
            StopRecorder();
            _stalls++;
            if (_stalls >= 5)
            {
                Set(ClipsState.Problem, "Windows stopped giving Vanta the game's picture. Set the game to borderless or windowed fullscreen in its video settings, then turn Clips off and on.");
                _stalls = 0;
                // Each restart makes the game hitch for a moment, so give up for longer each time instead of every 30 s.
                _giveUps++;
                _retryAfter = DateTime.Now.AddSeconds(Math.Min(30 * (1 << Math.Min(_giveUps - 1, 5)), 600));
                return;
            }
        }
        else if (_rec != null && _rec.Running && !_rec.Stalled && (_stretchSeen = _rec.StretchChanged ? _stretchSeen + 1 : 0) >= 2)
        {
            _stretchSeen = 0;
            // The game switched to (or from) full screen at a stretched resolution: follow it, so the clip looks
            // exactly like the game did, without black bars and without anything to set up.
            TweakEngine.AddLog("clips", "The game changed resolution; recording follows it");
            StopRecorder();
        }
        else if (_rec != null && _rec.Running)
        {
            if (_rec.BufferSeconds > 30) { _stalls = 0; _momentary = 0; } // recording fine for a while: forget earlier stalls
            Set(ClipsState.Recording);
            return;
        }

        if (_rec != null && !_rec.Running)
        {
            // FFmpeg stopped on its own (display mode change, driver reset, device lost): try again a few times.
            var why = _rec.LastError;
            StopRecorder();
            _failures++;
            _retryAfter = DateTime.Now.AddSeconds(Math.Min(5 * _failures, 30));
            if (_failures >= 4) { Set(ClipsState.Problem, Explain(why)); return; }
        }
        if (DateTime.Now < _retryAfter) return;

        try
        {
            var encoders = await Encoders.Available();
            var enc = Encoders.Pick(encoders, S.Codec);
            if (enc == null) { Set(ClipsState.Problem, "FFmpeg didn't find a video encoder that works on this PC."); return; }
            int gen = _generation;
            var rec = new ReplayRecorder(S, enc, window, game != null ? GameDetector.GamePid : 0) { ScreenAspect = ClipLibrary.FillAspect, VideoLevel = _videoLevel };
            // Opening the sound devices and starting FFmpeg takes a moment: done on a worker so the app stays smooth.
            try { await Task.Run(rec.Start); }
            catch { _ = Task.Run(rec.Dispose); throw; }
            if (gen != _generation || _rec != null) { _ = Task.Run(rec.Dispose); return; } // settings changed or Vanta is closing
            _rec = rec;
            TweakEngine.AddLog("clips", $"Recording with {enc.Name}, picture {ReplayRecorder.VideoPath(enc, _videoLevel)} (step {_videoLevel})");
            Set(ClipsState.Recording);
        }
        catch (Exception ex)
        {
            StopRecorder();
            _failures++;
            Set(ClipsState.Problem, ex.Message);
        }
    }

    // ───────── Console (capture card) ─────────

    /// <summary>The capture card being recorded (its mode as read when the recording started), or null.</summary>
    public static CaptureSource Card => _rec?.Card;

    /// <summary>
    /// Records a console through a capture card. No game to wait for: the replay runs while Clips is on, filed under
    /// the console's name. When the card gives no picture (console off, another app has the card), it says why and
    /// tries again by itself, slower each time.
    /// </summary>
    static async Task TickConsole()
    {
        _game = string.IsNullOrWhiteSpace(S.ConsoleName) ? "Console" : S.ConsoleName.Trim();
        if (string.IsNullOrWhiteSpace(S.CaptureDevice))
        {
            StopRecorder();
            Set(ClipsState.Problem, "Pick your capture card under Console, on the Clips page.");
            return;
        }
        if (_rec != null && _rec.Card == null) StopRecorder();   // switched from recording this PC
        if (_rec != null && _rec.Running && !_rec.Stalled)
        {
            if (_rec.BufferSeconds > 30) _failures = 0;
            Set(ClipsState.Recording);
            return;
        }
        if (_rec != null)
        {
            var why = _rec.LastError;
            bool hadPicture = _rec.HadVideo;
            StopRecorder();
            _failures++;
            TweakEngine.AddLog("clips", "The capture card stopped: " + (why.Length > 0 ? why : "no picture"));
            _retryAfter = DateTime.Now.AddSeconds(Math.Min(5 * (1 << Math.Min(_failures - 1, 3)), 40));
            if (!hadPicture || _failures >= 3) { Set(ClipsState.Problem, CaptureCards.Explain(why)); return; }
        }
        if (DateTime.Now < _retryAfter) return;
        try
        {
            var encoders = await Encoders.Available();
            var enc = Encoders.Pick(encoders, S.Codec);
            if (enc == null) { Set(ClipsState.Problem, "FFmpeg didn't find a video encoder that works on this PC."); return; }
            int gen = _generation;
            var card = await Task.Run(() => ConsoleSource(S));
            if (gen != _generation) return;
            var rec = new ReplayRecorder(S, enc) { Card = card };
            try { await Task.Run(rec.Start); }
            catch { _ = Task.Run(rec.Dispose); throw; }
            if (gen != _generation || _rec != null) { _ = Task.Run(rec.Dispose); return; }
            _rec = rec;
            TweakEngine.AddLog("clips", $"Recording {card.Video} ({card.Mode?.Label ?? "its own size"}) with {enc.Name}");
            Set(ClipsState.Recording);
        }
        catch (Exception ex)
        {
            StopRecorder();
            _failures++;
            _retryAfter = DateTime.Now.AddSeconds(10);
            Set(ClipsState.Problem, ex.Message);
        }
    }

    /// <summary>The card, its sound and the way it's read, from the settings (asks FFmpeg what the card offers).</summary>
    static async Task<CaptureSource> ConsoleSource(ClipSettings s)
    {
        var modes = await CaptureCards.Modes(s.CaptureDevice);
        var mode = CaptureCards.Pick(modes, s.CaptureMode);
        string audio = s.CaptureAudio;
        if (audio == "none") audio = null;
        else if (string.IsNullOrEmpty(audio))
        {
            var (_, sound) = await CaptureCards.Devices();
            audio = CaptureCards.MatchAudio(s.CaptureDevice, sound);
        }
        return new CaptureSource(s.CaptureDevice, audio, mode);
    }

    [DllImport("kernel32.dll")] static extern uint SetThreadExecutionState(uint flags);
    static bool _awake;

    /// <summary>While a console records, the PC mustn't fall asleep (the screen may still turn off).</summary>
    static void SyncAwake()
    {
        bool want = S.ConsoleKeepAwake && _rec?.Card != null && _rec.Running;
        if (want == _awake) return;
        _awake = want;
        const uint ES_CONTINUOUS = 0x80000000, ES_SYSTEM_REQUIRED = 0x00000001;
        try { SetThreadExecutionState(want ? ES_CONTINUOUS | ES_SYSTEM_REQUIRED : ES_CONTINUOUS); } catch { }
    }

    /// <summary>The newest picture of the replay as a small JPEG (for the console preview), or null.</summary>
    public static async Task<string> PreviewFrame(string file)
    {
        var r = _rec;
        if (r == null || !r.Running || !r.HadVideo) return null;
        try { return await r.SaveFrame(file); }
        catch { return null; }
    }

    static string _levelGame;
    static bool _levelHadPicture;
    static int _stretchSeen; // ticks in a row the game's screen shape differed from the recording's (6 s: not a blip)
    static int _noPicture;
    static string _appTracksFor;
    static int _momentary;

    /// <summary>Errors Windows gives while the screen is briefly unavailable (secure desktop, mode switch), not for good.</summary>
    internal static bool IsMomentary(string ffmpegError)
    {
        var e = ffmpegError ?? "";
        return e.Contains("Operation not permitted", StringComparison.OrdinalIgnoreCase)
            || e.Contains("ACCESS_LOST", StringComparison.OrdinalIgnoreCase)
            || e.Contains("ACCESS_DENIED", StringComparison.OrdinalIgnoreCase)
            || e.Contains("not currently available", StringComparison.OrdinalIgnoreCase);
    }

    static string Explain(string ffmpegError)
    {
        var e = ffmpegError ?? "";
        if (e.Contains("DuplicateOutput", StringComparison.OrdinalIgnoreCase) || e.Contains("ddagrab", StringComparison.OrdinalIgnoreCase))
            return "Windows wouldn't share the screen for recording. Another recorder may be using it, or the display picked in settings isn't connected.";
        if (e.Contains("nvenc", StringComparison.OrdinalIgnoreCase) || e.Contains("amf", StringComparison.OrdinalIgnoreCase) || e.Contains("qsv", StringComparison.OrdinalIgnoreCase))
            return "The graphics card's encoder refused to start. Updating the graphics driver usually fixes this; or try H.264 in the settings.";
        return e.Length > 0 ? "Recording stopped: " + e : "Recording stopped unexpectedly.";
    }

    static InputCapture _input;
    static VoiceClip _voice;
    /// <summary>Why voice clipping isn't listening, if it was turned on and couldn't start.</summary>
    public static string VoiceError { get; private set; }

    /// <summary>Voice clipping listens while the replay records (if turned on).</summary>
    static void SyncVoice()
    {
        bool want = S.VoiceClip && _rec != null && _rec.Running;
        if (want && _voice == null && VoiceError == null)
        {
            _voice = VoiceClip.Start(S.VoicePhrase, () => _ = SaveClip(), out var err);
            VoiceError = err;
        }
        else if (!want && _voice != null) { _voice.Dispose(); _voice = null; }
    }

    /// <summary>Input recording follows the replay: on while it records (if the overlay is turned on).</summary>
    static void SyncInput()
    {
        bool want = S.InputOverlay && _rec != null && _rec.Running && _rec.Card == null;   // a console's buttons aren't on this PC
        if (want && _input == null) { try { _input = InputCapture.Acquire(); } catch { _input = null; } }
        else if (!want && _input != null) { InputCapture.Release(); _input = null; }
        if (_input != null) _input.KeepSeconds = _rec?.SessionActive == true ? 6 * 3600 : S.ReplaySeconds + 60;
    }

    static void SaveInputs(string clip)
    {
        if (_input == null || _rec == null || clip == null) return;
        try { var (from, to) = _rec.LastRange; _input.Slice(from, to).Save(clip); } catch { }
    }

    static void StopRecorder()
    {
        var r = _rec;
        _rec = null;
        _lastCpuAt = default;
        // A match kept for highlights survives the game closing: Riot's match data often arrives a minute later.
        if (r?.StopTape() is { } tape) { DropPendingTape(); _pendingTape = tape; }
        if (r != null) Task.Run(r.Dispose);
    }

    // ───────── VALORANT auto-highlights ─────────

    static (string Path, DateTime Start)? _pendingTape;

    /// <summary>A match is being kept for highlights.</summary>
    public static bool TapeActive => _rec?.TapeActive == true;
    public static double TapeSeconds => _rec?.TapeSeconds ?? 0;

    /// <summary>Space a match file can take: an hour at the clip bitrate, plus room to spare.</summary>
    static long TapeBudgetBytes => (long)((S.BitrateMbps + 0.5) * 1e6 / 8 * 3600) + 5L * 1024 * 1024 * 1024;

    /// <summary>
    /// A VALORANT match started: keep it in a temporary file so its best plays can be cut out when it ends. Skipped when
    /// clips aren't recording or the clips drive is short of space. Returns why it didn't start, or null.
    /// </summary>
    public static string StartMatchTape()
    {
        if (_rec == null || !_rec.Running) return "Clips aren't recording";
        if (_rec.TapeActive) return null;
        CleanOldTapes();
        try
        {
            var drive = new DriveInfo(Path.GetPathRoot(Path.GetFullPath(S.RecordFolder))!);
            if (drive.AvailableFreeSpace < TapeBudgetBytes) return "Not enough free space on the clips drive";
        }
        catch { }
        try { _rec.StartTape(S.RecordFolder); TweakEngine.AddLog("clips", "Keeping this VALORANT match for highlights"); return null; }
        catch (Exception ex) { return ex.Message; }
    }

    /// <summary>
    /// The match is in Riot's records: cut its best plays (3K+, clutches won 1v2 or harder, at most 8) out of the match
    /// file, then delete the file. Returns how many clips were made.
    /// </summary>
    public static async Task<int> FinishMatchTape(Pulse.Core.Games.Valorant.VMatch vm)
    {
        var rec = _rec;
        var tape = rec?.TapeActive == true ? rec.StopTape() : _pendingTape;
        if (tape == null) return 0;
        if (tape == _pendingTape) _pendingTape = null;
        var (file, start) = tape.Value;
        int made = 0;
        string last = null;
        try
        {
            var plays = Pulse.Core.Games.Valorant.Highlights.Find(vm);
            // Only if the file covers this match (not a tape started for the next one).
            if (plays.Count == 0 || plays.Max(p => p.To) < start) return 0;
            foreach (var p in plays.OrderByDescending(p => p.Rank).Take(8).OrderBy(p => p.From))
            {
                double from = (p.From - start).TotalSeconds, len = (p.To - p.From).TotalSeconds;
                if (from + len <= 0) continue;
                if (from < 0) { len += from; from = 0; }
                try
                {
                    var name = (vm.Map is { Length: > 0 } map ? "VALORANT " + map : "VALORANT");
                    var path = rec != null && rec.Running ? await rec.CutTape(file, from, len, S.RecordFolder, name) : await CutPlain(file, from, len, name);
                    S.Titles[Path.GetFileNameWithoutExtension(path)] = p.Title;   // "Ace", "4K", "1v3 clutch"
                    ClipLibrary.SaveEnd(path, p.To);
                    made++;
                    last = path;
                    Application.Current?.Dispatcher.Invoke(() => Saved?.Invoke(path));
                    _ = Task.Run(async () => { try { await ClipLibrary.MakeThumbnail(path); } catch { } Application.Current?.Dispatcher.Invoke(() => Saved?.Invoke(path)); });
                }
                catch (Exception ex) { TweakEngine.AddLog("clips", "Couldn't cut a highlight: " + ex.Message); }
            }
            if (made > 0)
            {
                TweakEngine.Save();
                TweakEngine.AddLog("clips", $"VALORANT highlights: {made} clips from {vm.Map}");
                Application.Current?.Dispatcher.BeginInvoke(() =>
                {
                    ClipToast.Show(Loc.F("{0} highlights clipped", made), vm.Map ?? "", ClipToast.Kind.Ok, last);
                    if (last != null) ClipToast.Picture(last);
                });
                try { ClipLibrary.EnforceLimit(S); } catch { }
            }
            return made;
        }
        finally { ReplayRecorder.DeleteTape(file); }
    }

    /// <summary>Drops a match file without cutting anything (a match that never showed up in Riot's records).</summary>
    public static void DropMatchTape()
    {
        if (_rec?.StopTape() is { } t) ReplayRecorder.DeleteTape(t.Path);
        DropPendingTape();
    }

    static void DropPendingTape()
    {
        if (_pendingTape is { } p) ReplayRecorder.DeleteTape(p.Path);
        _pendingTape = null;
    }

    /// <summary>Match files left behind by a crash or a power cut.</summary>
    static void CleanOldTapes() => ReplayRecorder.DeleteOldTapes(S.RecordFolder, _pendingTape?.Path);

    /// <summary>Cutting after the recorder stopped (VALORANT was closed before the match data arrived).</summary>
    static async Task<string> CutPlain(string tape, double from, double seconds, string name)
    {
        var mp4 = ReplayRecorder.UniquePath(S.RecordFolder, name);
        string ss = from.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture), len = seconds.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture);
        var (code, err) = await Ffmpeg.Run($"-hide_banner -loglevel error -y -ss {ss} -i \"{tape}\" -map 0 -c copy -t {len} -movflags +faststart \"{mp4}\"", default, 300_000);
        if (code != 0 || !File.Exists(mp4)) throw new InvalidOperationException(err.Trim());
        return mp4;
    }

    /// <summary>Saves the instant replay as a clip. Safe to call from anywhere (hotkey, tray, button).</summary>
    public static Task<string> SaveClip() => SaveClip(S.ReplaySeconds);

    /// <summary>
    /// Saves a clip Pulse decided on by itself (a big play the game reported). Quiet: no "nothing to save" notice,
    /// and the popup names the play.
    /// </summary>
    public static async Task<string> SaveAutoClip(int seconds, string title)
    {
        if (_rec == null || !_rec.Running) return null;
        for (int i = 0; i < 20 && _saving; i++) await Task.Delay(250);
        return await SaveClip(Math.Clamp(seconds, 10, Math.Max(S.ReplaySeconds, 10)), title);
    }

    static int _saveAgain;

    public static async Task<string> SaveClip(int seconds, string title = null)
    {
        if (_saving)
        {
            // Pressed again while the last clip is still being written: don't drop it, save another right after.
            if (title == null && _rec is { Running: true }) { _saveAgain = Math.Max(_saveAgain, seconds); Feedback.Pressed(S, seconds); }
            return null;
        }
        if (_rec == null || !_rec.Running)
        {
            if (S.Enabled && title == null) ClipToast.Show(Loc.T("Nothing to save yet"), Loc.T(S.OnlyWhileGaming ? "No game is running. To clip your desktop too, turn on \"Clip the desktop too\" on the Clips page." : "The replay is starting."), false);
            return null;
        }
        _saving = true;
        var pressedAt = DateTime.Now; // the replay ends here
        if (title == null) Feedback.Pressed(S, seconds); // the sound and "Clipping…" popup come the moment the key is pressed (auto clips show when saved)
        try
        {
            var path = await _rec.Save(S.RecordFolder, _game ?? "Desktop", seconds);
            SaveInputs(path);
            ClipLibrary.SaveEnd(path, _rec?.LastEnd ?? pressedAt); // when its last frame was really captured
            if (title != null)
            {
                S.Titles[Path.GetFileNameWithoutExtension(path)] = title;
                TweakEngine.Save();
            }
            QuickLink.Newest = path;
            Feedback.Saved(S, seconds, title != null ? Loc.T("Clip saved") + " · " + Loc.T(title) : null, playSound: title != null, clip: path);
            Saved?.Invoke(path); // show it in the library now; the picture follows
            _ = Task.Run(async () =>
            {
                try { await ClipLibrary.MakeThumbnail(path); } catch { }
                ClipToast.Picture(path); // the popup shows what you clipped
                try { ClipLibrary.EnforceLimit(S); } catch { }
                Application.Current?.Dispatcher.Invoke(() => Saved?.Invoke(path));
            });
            TweakEngine.AddLog("clips", $"Saved a clip: {Path.GetFileName(path)}");
            { var g = _game; int pid = GameDetector.GamePid; _ = Task.Run(() => Pulse.Core.Games.GameIcons.SaveFrom(g, pid)); } // the library shows the game's own icon
            return path;
        }
        catch (Exception ex)
        {
            Feedback.Failed(S);
            ClipToast.Show(Loc.T("Couldn't save the clip"), Loc.T(ex.Message), false);
            return null;
        }
        finally
        {
            _saving = false;
            if (_saveAgain > 0) { int again = _saveAgain; _saveAgain = 0; _ = SaveClip(again); }
        }
    }

    public static bool SessionOk { get; private set; } = true;
    public static bool MarkOk { get; private set; } = true;
    public static bool SessionActive => _rec?.SessionActive == true;
    public static double SessionSeconds => _rec?.SessionSeconds ?? 0;

    /// <summary>Starts or stops a long recording (hotkey, or the button on the Clips page).</summary>
    public static async Task<string> ToggleSession()
    {
        if (_rec == null || !_rec.Running)
        {
            if (S.Enabled) ClipToast.Show(Loc.T("Nothing to record yet"), Loc.T(S.OnlyWhileGaming ? "No game is running. To clip your desktop too, turn on \"Clip the desktop too\" on the Clips page." : "The replay is starting."), false);
            return null;
        }
        if (!_rec.SessionActive)
        {
            try
            {
                _rec.StartSession(S.RecordFolder, _game ?? "Desktop");
                SyncInput();
                ClipToast.Show(Loc.T("Recording started"), Loc.F("Press {0} again to stop.", HotkeyText(S.SessionModifiers, S.SessionKey)), true);
                TweakEngine.AddLog("clips", "Started a long recording");
                Changed?.Invoke();
            }
            catch (Exception ex) { ClipToast.Show(Loc.T("Couldn't start recording"), Loc.T(ex.Message), false); }
            return null;
        }
        ClipToast.Show(Loc.T("Finishing the recording…"), "", true);
        try
        {
            var path = await _rec.StopSession(S.RecordFolder);
            SaveInputs(path);
            SyncInput();
            Feedback.Saved(S, 0, Loc.T("Recording saved"), playSound: true);
            TweakEngine.AddLog("clips", $"Saved a recording: {Path.GetFileName(path)}");
            Saved?.Invoke(path);
            _ = Task.Run(async () =>
            {
                try { await ClipLibrary.MakeThumbnail(path); } catch { }
                Application.Current?.Dispatcher.Invoke(() => Saved?.Invoke(path));
            });
            Changed?.Invoke();
            return path;
        }
        catch (Exception ex)
        {
            ClipToast.Show(Loc.T("Couldn't save the recording"), Loc.T(ex.Message), false);
            return null;
        }
    }

    /// <summary>Marks this moment in the replay (and any long recording).</summary>
    public static void Bookmark()
    {
        if (_rec == null || !_rec.Running) return;
        _rec.AddBookmark();
        if (S.PlaySound) try { System.Media.SystemSounds.Asterisk.Play(); } catch { }
        if (S.ShowSavedPopup) ClipToast.Show(Loc.T("Bookmarked"), Loc.T("It shows as a marker when you open the clip."), true);
    }

    static bool _shooting;

    /// <summary>Saves the current game frame as a PNG.</summary>
    public static async Task<string> SaveScreenshot()
    {
        if (_shooting) return null;
        if (_rec == null || !_rec.Running)
        {
            if (S.Enabled) ClipToast.Show(Loc.T("Nothing to save yet"), Loc.T(S.OnlyWhileGaming ? "No game is running. To clip your desktop too, turn on \"Clip the desktop too\" on the Clips page." : "The replay is starting."), false);
            return null;
        }
        _shooting = true;
        Feedback.ScreenshotPressed(S); // the shutter sound plays the moment the key is pressed
        try
        {
            var path = await _rec.SaveScreenshot(S.ScreenshotsFolder, _game ?? "Desktop");
            Feedback.Screenshot(S);
            TweakEngine.AddLog("clips", $"Saved a screenshot: {Path.GetFileName(path)}");
            return path;
        }
        catch (Exception ex)
        {
            Feedback.Failed(S);
            ClipToast.Show(Loc.T("Couldn't save the screenshot"), Loc.T(ex.Message), false);
            return null;
        }
        finally { _shooting = false; }
    }

    // ───────── Hotkey ─────────

    const int HotkeyId = 0x5011, QuickId = 0x5012, ShotId = 0x5013, SessionId = 0x5014, MarkId = 0x5015, LinkId = 0x5016;
    const int WM_HOTKEY = 0x0312;
    const int MOD_NOREPEAT = 0x4000;

    [DllImport("user32.dll", SetLastError = true)] static extern bool RegisterHotKey(IntPtr hWnd, int id, int fsModifiers, int vk);
    [DllImport("user32.dll")] static extern bool UnregisterHotKey(IntPtr hWnd, int id);

    static void RegisterHotkey()
    {
        if (_hotkeyWindow == null)
        {
            // A message-only window: invisible, never activated, exists only to receive the hotkey.
            _hotkeyWindow = new HwndSource(new HwndSourceParameters("Vanta clips hotkey") { ParentWindow = new IntPtr(-3), WindowStyle = 0 });
            _hotkeyWindow.AddHook((IntPtr hwnd, int msg, IntPtr w, IntPtr l, ref bool handled) =>
            {
                if (msg == WM_HOTKEY)
                {
                    int id = w.ToInt32();
                    if (id == HotkeyId) { handled = true; _ = SaveClip(); }
                    else if (id == QuickId) { handled = true; _ = SaveClip(S.QuickSeconds); }
                    else if (id == ShotId) { handled = true; _ = SaveScreenshot(); }
                    else if (id == SessionId) { handled = true; _ = ToggleSession(); }
                    else if (id == MarkId) { handled = true; Bookmark(); }
                    else if (id == LinkId) { handled = true; _ = QuickLink.CopyNewest(); }
                }
                return IntPtr.Zero;
            });
        }
        foreach (var id in new[] { HotkeyId, QuickId, ShotId, SessionId, MarkId, LinkId }) UnregisterHotKey(_hotkeyWindow.Handle, id);
        ClipToast.LinkKeyText = S.Enabled && S.LinkHotkey ? HotkeyText(S.LinkModifiers, S.LinkKey) : null;
        if (S.ScreenshotKey == 0x2C) { S.ScreenshotKey = 0x76; S.ScreenshotModifiers = 1; } // never take Print Screen from the Snipping Tool (back to Alt+F7)

        // The keyboard listener first: it hears the hotkey while other keys are held and next to other apps.
        if (_hook == null)
        {
            var hook = new HotkeyHook(a => Application.Current?.Dispatcher.BeginInvoke(a));
            if (hook.Start()) _hook = hook;
            else TweakEngine.AddLog("clips", "The keyboard listener couldn't start; using Windows hotkeys instead");
        }
        if (_hook != null)
        {
            var list = new List<HotkeyHook.Binding>();
            if (S.Enabled)
            {
                list.Add(new(S.HotkeyModifiers, S.HotkeyKey, () => _ = SaveClip()));
                if (S.QuickClip) list.Add(new(S.QuickModifiers, S.QuickKey, () => _ = SaveClip(S.QuickSeconds)));
                if (S.Screenshot) list.Add(new(S.ScreenshotModifiers, S.ScreenshotKey, () => _ = SaveScreenshot()));
                if (S.SessionHotkey) list.Add(new(S.SessionModifiers, S.SessionKey, () => _ = ToggleSession()));
                if (S.BookmarkHotkey) list.Add(new(S.BookmarkModifiers, S.BookmarkKey, Bookmark));
                if (S.LinkHotkey) list.Add(new(S.LinkModifiers, S.LinkKey, () => _ = QuickLink.CopyNewest()));
            }
            _hook.Set(list);
            _hotkeyOk = S.Enabled;
            SessionOk = MarkOk = QuickOk = ShotOk = true;
            return;
        }

        SessionOk = !(S.Enabled && S.SessionHotkey) || RegisterHotKey(_hotkeyWindow.Handle, SessionId, S.SessionModifiers | MOD_NOREPEAT, S.SessionKey);
        MarkOk = !(S.Enabled && S.BookmarkHotkey) || RegisterHotKey(_hotkeyWindow.Handle, MarkId, S.BookmarkModifiers | MOD_NOREPEAT, S.BookmarkKey);
        _hotkeyOk = S.Enabled && RegisterHotKey(_hotkeyWindow.Handle, HotkeyId, S.HotkeyModifiers | MOD_NOREPEAT, S.HotkeyKey);
        QuickOk = !(S.Enabled && S.QuickClip) || RegisterHotKey(_hotkeyWindow.Handle, QuickId, S.QuickModifiers | MOD_NOREPEAT, S.QuickKey);
        ShotOk = !(S.Enabled && S.Screenshot) || RegisterHotKey(_hotkeyWindow.Handle, ShotId, S.ScreenshotModifiers | MOD_NOREPEAT, S.ScreenshotKey);
        if (S.Enabled && S.LinkHotkey) RegisterHotKey(_hotkeyWindow.Handle, LinkId, S.LinkModifiers | MOD_NOREPEAT, S.LinkKey);
    }

    /// <summary>"Alt+F10" for the current hotkey.</summary>
    public static string HotkeyText(int mods, int key)
    {
        var parts = new List<string>();
        if ((mods & 2) != 0) parts.Add("Ctrl");
        if ((mods & 1) != 0) parts.Add("Alt");
        if ((mods & 4) != 0) parts.Add("Shift");
        parts.Add(System.Windows.Input.KeyInterop.KeyFromVirtualKey(key).ToString());
        return string.Join("+", parts);
    }

    // ───────── Start with Windows ─────────

    internal const string TaskName = "Pulse", OldTaskName = "Pulse Optimizer clips";

    /// <summary>
    /// At every start: when "start with Windows" is on, make sure the task is really there, points at this copy of
    /// Pulse and has the right settings; fix it if not (an older Pulse made it with Windows' defaults, or Pulse moved).
    /// </summary>
    public static void RepairStartWithWindows()
    {
        try
        {
            var st = TweakEngine.State;
            bool on = st.Settings.StartWithWindows || st.Clips?.StartWithWindows == true || st.MacroOptions?.StartWithWindows == true;
            var exe = Environment.ProcessPath;
            if (!on || string.IsNullOrEmpty(exe)) return;
            if (!StartupTask.RunEntryOk(exe)) StartupTask.SetRunEntry(true, exe);
            if (StartupTask.IsHealthy(TaskName, exe)) return;
            if (StartupTask.Register(TaskName, StartupTask.Xml(exe, "--tray", atSignIn: true)))
                TweakEngine.AddLog("app", "Fixed the start-with-Windows entry (it was missing, pointed at an old copy, or had Windows' battery and 3-day limits)");
        }
        catch { }
    }

    /// <summary>
    /// Starts Pulse in the tray at sign-in (with the admin rights it already has, so no prompt). Clips and Macros share
    /// it: turning it off for one keeps it while the other still wants it.
    /// </summary>
    public static bool SetStartWithWindows(bool on)
    {
        if (!on && (TweakEngine.State.Clips?.StartWithWindows == true || TweakEngine.State.MacroOptions?.StartWithWindows == true
                    || TweakEngine.State.Settings.StartWithWindows)) return true;
        var exe = Environment.ProcessPath;
        StartupTask.Delete(OldTaskName); // the name from before the rename
        if (!on) { StartupTask.Delete(TaskName); StartupTask.SetRunEntry(false, null); return true; }
        if (string.IsNullOrEmpty(exe)) return false;
        bool task = StartupTask.Register(TaskName, StartupTask.Xml(exe, "--tray", atSignIn: true));
        // Both: the task starts Pulse with admin rights, the startup-list entry makes sure it happens even when the
        // task doesn't fire. Either one working is enough.
        StartupTask.SetRunEntry(true, exe);
        return task || StartupTask.RunEntryOk(exe);
    }
}

/// <summary>The short sound and the small popup that confirm a clip was saved, without taking focus from the game.</summary>
static class Feedback
{
    static byte[] _blip, _shutter;

    /// <summary>Right when the hotkey is pressed: the sound plays at once, before saving finishes, so it feels instant.</summary>
    public static void Pressed(ClipSettings s, int seconds = 0)
    {
        if (s.PlaySound) Play();
        if (s.ShowSavedPopup) { ClipToast.Corner = s.PopupCorner; ClipToast.Saving(seconds); }
    }

    /// <summary>When the clip is on disk: the popup (the sound already played on the key press).</summary>
    public static void Saved(ClipSettings s, int seconds, string title = null, bool playSound = false, string clip = null)
    {
        if (s.PlaySound && playSound) Play();
        ClipToast.Corner = s.PopupCorner;
        if (s.ShowSavedPopup) ClipToast.Show(title ?? Loc.T("Clip saved"), seconds > 0 ? Loc.F("Last {0} seconds", seconds) : "", ClipToast.Kind.Ok, clip);
    }

    /// <summary>Saving failed after the sound already said yes: a different, lower sound so it's clear.</summary>
    public static void Failed(ClipSettings s)
    {
        if (s.PlaySound) try { System.Media.SystemSounds.Hand.Play(); } catch { }
    }

    public static void Screenshot(ClipSettings s)
    {
        if (s.ShowSavedPopup) ClipToast.Show(Loc.T("Screenshot saved"), Loc.T("In your clips folder, under Screenshots"), true);
    }

    static void Play(bool screenshot = false)
    {
        try
        {
            var wav = screenshot ? (_shutter ??= Shutter()) : (_blip ??= Blip());
            new System.Media.SoundPlayer(new MemoryStream(wav)).Play();
        }
        catch { }
    }

    /// <summary>Right when the screenshot hotkey is pressed: the shutter sound plays at once.</summary>
    public static void ScreenshotPressed(ClipSettings s)
    {
        if (s.PlaySound) Play(screenshot: true);
    }

    const int SoundRate = 48000;

    static double[] Mallet(double f, double seconds, double decay, double bright)
    {
        int n = (int)(SoundRate * seconds);
        var x = new double[n];
        for (int i = 0; i < n; i++)
        {
            double t = i / (double)SoundRate;
            double attack = Math.Min(1, t / 0.0015);
            x[i] = attack * (Math.Sin(2 * Math.PI * f * t) * Math.Exp(-t / decay)
                + bright * Math.Sin(2 * Math.PI * f * 3.98 * t) * Math.Exp(-t / (decay * 0.25))
                + 0.12 * Math.Sin(2 * Math.PI * f * 10.0 * t) * Math.Exp(-t / 0.006));
        }
        return x;
    }

    /// <summary>A soft click like a camera shutter blade: a very short burst of smoothed noise.</summary>
    static double[] Click(int seed)
    {
        var rng = new Random(seed);
        int n = (int)(SoundRate * 0.01);
        var raw = new double[n];
        for (int i = 0; i < n; i++)
        {
            double g = Math.Sqrt(-2 * Math.Log(1 - rng.NextDouble())) * Math.Cos(2 * Math.PI * rng.NextDouble()); // normal noise
            raw[i] = g * Math.Exp(-(i / (double)SoundRate) / 0.0015);
        }
        var x = new double[n];
        for (int i = 0; i < n; i++) { double sum = 0; int c = 0; for (int j = i - 2; j <= i + 2; j++) if (j >= 0 && j < n) { sum += raw[j]; c++; } x[i] = sum / c * 0.55; }
        return x;
    }

    static void Add(double[] into, double[] what, int at, double gain = 1)
    {
        for (int i = 0; i < what.Length && at + i < into.Length; i++) into[at + i] += what[i] * gain;
    }

    /// <summary>A short room echo mixed in lightly, a 3 ms fade at the end, then a 48 kHz stereo 16-bit WAV.</summary>
    static byte[] Finish(double[] dry, double wetMix)
    {
        int len = dry.Length + (int)(SoundRate * 0.35);
        var wet = new double[len];
        foreach (var (d, g) in new[] { (0.0297, 0.72), (0.0371, 0.68), (0.0411, 0.64), (0.0437, 0.6) })
        {
            int delay = (int)(SoundRate * d);
            var y = new double[len];
            for (int i = delay; i < len; i++) y[i] = (i - delay < dry.Length ? dry[i - delay] : 0) + g * 0.7 * y[i - delay];
            for (int i = 0; i < len; i++) wet[i] += y[i] * 0.25;
        }
        var mix = new double[len];
        double peak = 1e-9;
        for (int i = 0; i < len; i++) { mix[i] = (i < dry.Length ? dry[i] : 0) * (1 - wetMix) + wet[i] * wetMix; peak = Math.Max(peak, Math.Abs(mix[i])); }
        int fade = (int)(SoundRate * 0.003);
        using var ms2 = new MemoryStream();
        using var w = new BinaryWriter(ms2);
        int bytes = len * 4;
        w.Write("RIFF"u8); w.Write(36 + bytes); w.Write("WAVE"u8);
        w.Write("fmt "u8); w.Write(16); w.Write((short)1); w.Write((short)2); w.Write(SoundRate); w.Write(SoundRate * 4); w.Write((short)4); w.Write((short)16);
        w.Write("data"u8); w.Write(bytes);
        for (int i = 0; i < len; i++)
        {
            double gain = 0.55 / peak * (i >= len - fade ? (len - i) / (double)fade : 1);
            double l = mix[i], r = i >= 24 ? mix[i - 24] : 0; // a hair of width: the right side is 0.5 ms later
            w.Write((short)(Math.Clamp(l * gain, -1, 1) * 32767));
            w.Write((short)(Math.Clamp(r * gain, -1, 1) * 32767));
        }
        return ms2.ToArray();
    }

    /// <summary>"Bloop" (clip saved): two quick rising mallet notes, C6 then G6 55 ms later, with a short room echo.</summary>
    internal static byte[] Blip()
    {
        var a = Mallet(1046.5, 0.18, 0.07, 0.25);
        var b = Mallet(1568.0, 0.30, 0.11, 0.25);
        int off = (int)(SoundRate * 0.055);
        var dry = new double[off + b.Length];
        Add(dry, a, 0);
        Add(dry, b, off);
        return Finish(dry, 0.16);
    }

    /// <summary>Screenshot: a soft two-part shutter click, then one bright note from the same family as Bloop (G6).</summary>
    internal static byte[] Shutter()
    {
        var dry = new double[(int)(SoundRate * 0.45)];
        Add(dry, Click(1), 0);
        Add(dry, Click(2), (int)(SoundRate * 0.045), 0.8);
        Add(dry, Mallet(1568.0, 0.3, 0.09, 0.22), (int)(SoundRate * 0.06), 0.9);
        return Finish(dry, 0.15);
    }
}
