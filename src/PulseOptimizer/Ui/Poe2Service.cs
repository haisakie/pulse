using System.Diagnostics;
using System.Windows;
using System.Windows.Threading;
using Pulse.Core;
using Pulse.Core.Measurement;
using Pulse.Core.Poe2;

namespace Pulse.Ui;

/// <summary>
/// While Path of Exile 2 runs: follows its log (areas, level-ups, deaths), saves a clip when your character dies,
/// keeps this session's numbers for its recap card, and keeps the build guide over the game up to date. Reads the
/// game's log file only; never touches the game or presses anything in it.
/// </summary>
public static class Poe2Service
{
    static Poe2Settings S => TweakEngine.State.Poe2 ??= new Poe2Settings();

    static DispatcherTimer _timer;
    static PoeLog _log;
    static DateTime _lastLook;

    // This session.
    public static bool Running { get; private set; }
    public static string Area { get; private set; } = "";
    public static int AreaLevel { get; private set; }
    public static int Level { get; private set; }
    public static string Class { get; private set; } = "";
    public static int FirstLevel { get; private set; }
    public static int Deaths { get; private set; }
    static readonly HashSet<string> _areas = new(StringComparer.OrdinalIgnoreCase);
    static readonly Dictionary<string, int> _levelers = new();
    public static int Areas => _areas.Count;

    public static event Action Changed;

    static PobBuild _build;
    static List<BuildStage> _stages;
    static string _buildCode;

    /// <summary>The imported build (read once from the saved code).</summary>
    public static PobBuild Build
    {
        get
        {
            if (_buildCode != S.Code)
            {
                _buildCode = S.Code;
                _build = null; _stages = null;
                if (!string.IsNullOrWhiteSpace(S.Code))
                    try { _build = PobBuild.FromCode(S.Code); _stages = BuildGuide.Stages(_build); } catch { }
            }
            return _build;
        }
    }

    public static List<BuildStage> Stages { get { _ = Build; return _stages ?? new(); } }

    public static void Init()
    {
        if (_timer != null) return;
        _timer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromSeconds(1) };
        _timer.Tick += (_, _) => Tick();
        _timer.Start();
    }

    static bool GameRunning()
    {
        var name = GameDetector.RunningGame();
        return name != null && name.StartsWith("Path of Exile 2", StringComparison.OrdinalIgnoreCase);
    }

    static void Tick()
    {
        try
        {
            bool on = GameRunning();
            if (on && !Running) Begin();
            else if (!on && Running) End();
            if (!Running) return;
            if (_log == null && DateTime.Now - _lastLook > TimeSpan.FromSeconds(10))
            {
                _lastLook = DateTime.Now;
                string exe = null;
                try { if (GameDetector.GamePid != 0) exe = Process.GetProcessById(GameDetector.GamePid).MainModule?.FileName; } catch { }
                var path = PoeLog.Find(exe);
                if (path != null) _log = new PoeLog(path);
            }
            if (_log == null) return;
            var events = _log.Read();
            if (events.Count == 0) return;
            foreach (var e in events) On(e);
            Changed?.Invoke();
            Poe2Overlay.Update();
        }
        catch (Exception ex) { App.CrashLog("poe2 log", ex); }
    }

    static void Begin()
    {
        Running = true;
        Area = ""; AreaLevel = 0; Deaths = 0; FirstLevel = 0;
        Level = S.LastLevel; Class = S.LastClass;
        _areas.Clear(); _levelers.Clear();
        _log = null; _lastLook = DateTime.MinValue;
        Poe2Overlay.Update();
        Changed?.Invoke();
    }

    static void End()
    {
        Running = false;
        _log?.Dispose(); _log = null;
        Poe2Overlay.Hide();
        Changed?.Invoke();
    }

    /// <summary>Your character: the one Vanta saw level up before, else the one levelling most here.</summary>
    static bool IsMe(string name)
    {
        if (string.IsNullOrEmpty(name)) return false;
        if (!string.IsNullOrEmpty(S.Character)) return string.Equals(S.Character, name, StringComparison.Ordinal) || _levelers.Count > 0 && !_levelers.ContainsKey(S.Character) && Top() == name;
        return _levelers.Count == 0 || Top() == name; // nobody levelled yet: alone, most likely
    }

    static string Top() => _levelers.OrderByDescending(x => x.Value).Select(x => x.Key).FirstOrDefault();

    static void On(PoeEvent e)
    {
        switch (e.Kind)
        {
            case PoeEventKind.Area:
                Area = e.Name;
                _areas.Add(e.Name);
                break;
            case PoeEventKind.AreaLevel:
                AreaLevel = e.Level;
                break;
            case PoeEventKind.LevelUp:
                _levelers[e.Name] = _levelers.GetValueOrDefault(e.Name) + 1;
                if (!IsMe(e.Name)) break;
                if (S.Character != e.Name) S.Character = e.Name;
                if (FirstLevel == 0) FirstLevel = Math.Max(1, e.Level - 1);
                Level = e.Level; Class = e.Class;
                S.LastLevel = e.Level; S.LastClass = e.Class;
                TweakEngine.Save();
                break;
            case PoeEventKind.Died:
                if (!IsMe(e.Name)) break;
                Deaths++;
                if (S.DeathClips) SaveDeath(Area);
                break;
        }
    }

    /// <summary>A moment after the death (so it's in the replay), the last 30 seconds as a clip: "Died in The Grelwood".</summary>
    static void SaveDeath(string area)
    {
        if (ClipsService.State != ClipsState.Recording) return;
        var title = string.IsNullOrEmpty(area) ? Loc.T("Died") : Loc.F("Died in {0}", area);
        _ = Task.Run(async () =>
        {
            await Task.Delay(1500);
            await Application.Current.Dispatcher.InvokeAsync(async () =>
            {
                var path = await ClipsService.SaveAutoClip(30, title);
                if (path != null) TweakEngine.AddLog("clips", $"Death replay: {title}");
            }).Task.Unwrap();
        });
    }

    /// <summary>This session for its recap card: "Level 12 → 23", "3 deaths", "14 areas".</summary>
    public static List<string> SessionExtras()
    {
        var x = new List<string>();
        if (FirstLevel > 0 && Level > FirstLevel) x.Add(Loc.F("Level {0} → {1}", FirstLevel, Level));
        else if (Level > 0) x.Add(Loc.F("Level {0}", Level));
        x.Add(Deaths == 1 ? Loc.T("1 death") : Loc.F("{0} deaths", Deaths));
        if (Areas > 0) x.Add(Areas == 1 ? Loc.T("1 area") : Loc.F("{0} areas", Areas));
        return x;
    }

    /// <summary>For the screenshots: as if the game ran, at this level and area.</summary>
    internal static void Pretend(int level, string cls, string area, int areaLevel, int deaths)
    {
        Running = true; Level = level; FirstLevel = Math.Max(1, level - 9); Class = cls; Area = area; AreaLevel = areaLevel; Deaths = deaths;
        _areas.Clear(); foreach (var a in new[] { area, "Clearfell", "The Grelwood", "The Riverbank" }) _areas.Add(a);
    }

    /// <summary>The build stage for your level now.</summary>
    public static BuildStage CurrentStage => Stages.Count == 0 ? null : BuildGuide.StageFor(Stages, Level);
}
