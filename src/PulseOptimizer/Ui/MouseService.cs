using System.Text.Json;
using Pulse.Core;
using Pulse.Core.Mouse;

namespace Pulse.Ui;

/// <summary>
/// Mouse profiles (like G HUB's) and battery alerts. The active profile's button jobs run in Vanta; its DPI, polling
/// rate and sensor switches go onto the mouse picked on the Mouse page. A profile linked to a game switches on when the
/// game starts, and the default one comes back when it closes. The script engine only runs for the few seconds a
/// switch takes, then stops, so nothing stays in memory between games.
/// </summary>
public static class MouseService
{
    static MouseSettings S => (TweakEngine.State.Mouse ??= new MouseSettings());
    static readonly SemaphoreSlim Busy = new(1, 1);
    static Timer _battery;

    /// <summary>The profile that's on changed (any thread).</summary>
    public static event Action<MouseProfile> ProfileChanged;

    public static void Init()
    {
        S.Normalize();
        // Button jobs start with Vanta (only when the profile has any).
        try { Core.Input.ButtonRemap.Apply(S.Active.Remaps); } catch { }
        Core.Input.ButtonRemap.Command += cmd =>
        {
            var next = cmd switch { "profile-next" => S.Next(1), "profile-prev" => S.Next(-1), _ => null };
            if (next != null) _ = Activate(next, manual: true, toast: true);
        };
        GameSessionService.GameChanged += running =>
        {
            if (!S.AutoSwitch) return;
            var p = S.For(running ? GameSessionService.CurrentGame : null);
            if (p != null && p.Id != S.ActiveProfile) _ = Activate(p, manual: false, toast: true);
        };
        // The battery is checked now and then while a mouse is set up (a few seconds of work every 20 minutes).
        _battery = new Timer(_ => { if (S.Device != null && S.BatteryAlert) _ = OnDevice(null); }, null, TimeSpan.FromMinutes(3), TimeSpan.FromMinutes(20));
    }

    public static void Shutdown() { _battery?.Dispose(); Core.Input.ButtonRemap.Shutdown(); }

    /// <summary>
    /// Switches to a profile: its button jobs at once, then its mouse settings onto the mouse. Picked by hand, it also
    /// becomes the default (the one used when no linked game runs). Returns what was put on the mouse, or why not.
    /// </summary>
    public static async Task<string> Activate(MouseProfile p, bool manual, bool toast = false)
    {
        if (p == null) return null;
        S.Normalize();
        if (manual) S.DefaultProfile = p.Id;
        S.ActiveProfile = p.Id;
        TweakEngine.Save();
        try { Core.Input.ButtonRemap.Apply(p.Remaps); } catch { }
        try { ProfileChanged?.Invoke(p); } catch { }
        TweakEngine.AddLog("mouse", $"Profile: {p.Name}");
        var done = p.TouchesDevice && S.Device != null ? await OnDevice(p) : null;
        if (toast) ClipToast.Show(Loc.F("Mouse profile: {0}", p.Name), done ?? Loc.T(p.Summary()), true);
        return done;
    }

    /// <summary>Puts the profile for a game (or the default one) on: what the game-start code calls.</summary>
    public static Task<string> Apply(string game) => Activate(S.Normalize().For(game), manual: false);

    /// <summary>
    /// Opens the mouse, puts <paramref name="profile"/>'s settings on it (when given) and checks the battery. Returns
    /// what was done, or why not.
    /// </summary>
    static async Task<string> OnDevice(MouseProfile profile)
    {
        if (S.Device == null) return null;
        if (!await Busy.WaitAsync(profile == null ? 0 : 15000)) return null;   // one at a time
        MouseHost.Hold();
        int id = 0;
        var host = MouseHost.Instance;
        try
        {
            if (host == null) return null;
            var found = JsonSerializer.Deserialize<List<JsonElement>>(await host.Run("scan"))!
                .Where(e => MouseSettings.DeviceId(e.GetProperty("vendorId").GetInt32(), e.GetProperty("productId").GetInt32()) == S.Device)
                .OrderByDescending(e => e.GetProperty("score").GetDouble()).FirstOrDefault();
            if (found.ValueKind != JsonValueKind.Object) return Loc.T("Your mouse isn't connected.");
            var opened = JsonSerializer.Deserialize<JsonElement>(await host.Run("open", found.GetProperty("key").GetString()));
            id = opened.GetProperty("id").GetInt32();
            var methods = opened.GetProperty("methods").EnumerateArray().Select(m => m.GetString()).ToHashSet();
            var status = JsonSerializer.Deserialize<JsonElement>(await host.Run("status", id));
            string done = null;
            if (profile != null)
            {
                var steps = await PutOn(profile, methods, status, (name, args) => host.Run("call", id, name, JsonSerializer.Serialize(args)));
                if (steps.Count > 0)
                {
                    done = string.Join(" · ", steps);
                    TweakEngine.AddLog("mouse", $"{profile.Name}: {done}");
                }
                status = JsonSerializer.Deserialize<JsonElement>(await host.Run("status", id));
            }
            CheckBattery(status);
            return done;
        }
        catch (Exception ex)
        {
            TweakEngine.AddLog("mouse", "Couldn't apply the mouse profile: " + ex.Message);
            return ex.Message;
        }
        finally
        {
            if (id != 0) try { await host!.Run("close", id); } catch { }
            MouseHost.Release();
            Busy.Release();
        }
    }

    /// <summary>
    /// Writes a profile's mouse settings with the driver's methods, skipping what's already set and what the driver
    /// can't do. Returns what changed ("1600 DPI", "1K Hz"…). Shared with the Mouse page.
    /// </summary>
    public static async Task<List<string>> PutOn(MouseProfile p, HashSet<string> methods, JsonElement status, Func<string, object[], Task<string>> call)
    {
        var done = new List<string>();
        bool Has(string n, out JsonElement v) => status.TryGetProperty(n, out v) && v.ValueKind is not (JsonValueKind.Null or JsonValueKind.Undefined);
        int Int(string n) => Has(n, out var v) && v.ValueKind == JsonValueKind.Number ? (int)v.GetDouble() : -1;
        bool? Bool(string n) => Has(n, out var v) && v.ValueKind is JsonValueKind.True or JsonValueKind.False ? v.GetBoolean() : null;
        var stages = Has("dpiStages", out var st) && st.ValueKind == JsonValueKind.Array ? st.EnumerateArray().Where(x => x.ValueKind == JsonValueKind.Number).Select(x => (int)x.GetDouble()).ToList() : new List<int>();

        // DPI: the whole stage table when the mouse has stages, else the one value.
        if (p.DpiStages.Count > 0 && methods.Contains("setDpiStageValue") && stages.Count > 0)
        {
            if (stages.Count != p.DpiStages.Count && methods.Contains("setDpiStageCount"))
            {
                try { await call("setDpiStageCount", new object[] { p.DpiStages.Count }); stages = p.DpiStages.Select((_, i) => i < stages.Count ? stages[i] : -1).ToList(); } catch { }
            }
            bool changed = false;
            for (int i = 0; i < Math.Min(stages.Count, p.DpiStages.Count); i++)
                if (p.DpiStages[i] > 0 && stages[i] != p.DpiStages[i]) { await call("setDpiStageValue", new object[] { i, p.DpiStages[i] }); changed = true; }
            if (p.ActiveStage >= 0 && p.ActiveStage < p.DpiStages.Count && Int("activeDpiStage") != p.ActiveStage && methods.Contains("setActiveDpiStage"))
            { await call("setActiveDpiStage", new object[] { p.ActiveStage }); changed = true; }
            if (changed) done.Add(string.Join("/", p.DpiStages) + " DPI");
        }
        else
        {
            int dpi = p.Dpi > 0 ? p.Dpi : p.ActiveStage >= 0 && p.ActiveStage < p.DpiStages.Count ? p.DpiStages[p.ActiveStage] : 0;
            if (dpi > 0 && Int("dpi") != dpi)
            {
                if (methods.Contains("setDpi")) { await call("setDpi", new object[] { dpi }); done.Add($"{dpi} DPI"); }
                else if (methods.Contains("setDpiStageValue") && Int("activeDpiStage") is var a and >= 0) { await call("setDpiStageValue", new object[] { a, dpi }); done.Add($"{dpi} DPI"); }
            }
        }
        if (p.PollingHz > 0 && Int("pollingRateHz") != p.PollingHz && methods.Contains("setPollingRate"))
        {
            await call("setPollingRate", new object[] { p.PollingHz });
            done.Add(p.PollingHz >= 1000 ? $"{p.PollingHz / 1000}K Hz" : $"{p.PollingHz} Hz");
        }
        if (p.LiftOff != null && methods.Contains("setLiftOffDistance") && Has("liftOffDistance", out var lod) && lod.ToString() != p.LiftOff)
        { await call("setLiftOffDistance", new object[] { p.LiftOff }); done.Add($"lift-off {p.LiftOff.ToLowerInvariant()}"); }
        if (p.DebounceMs is { } ms && methods.Contains("setDebounceTime") && Int("debounceMs") is var now and >= 0 && now != ms)
        { await call("setDebounceTime", new object[] { ms }); done.Add($"{ms} ms debounce"); }
        async Task Switch(bool? want, string field, string setter, string label)
        {
            if (want is not { } on || !methods.Contains(setter) || Bool(field) is not { } cur || cur == on) return;
            await call(setter, new object[] { on });
            done.Add($"{label} {(on ? "on" : "off")}");
        }
        await Switch(p.MotionSync, "motionSync", "setMotionSync", "motion sync");
        await Switch(p.AngleSnapping, "angleSnapping", "setAngleSnapping", "angle snapping");
        await Switch(p.RippleControl, "rippleControl", "setRippleControl", "ripple control");
        return done;
    }

    /// <summary>A popup once when the battery drops below the alert level (again only after it's been charged).</summary>
    static void CheckBattery(JsonElement status)
    {
        if (!status.TryGetProperty("batteryPercent", out var b) || b.ValueKind != JsonValueKind.Number) return;
        int pct = (int)b.GetDouble();
        bool charging = status.TryGetProperty("batteryState", out var bs) && bs.GetString() is "Charging" or "Charging slowly";
        int last = S.LastBattery;
        S.LastBattery = pct;
        if (!S.BatteryAlert || charging) return;
        if (pct <= S.BatteryAlertPercent && (last < 0 || last > S.BatteryAlertPercent))
        {
            var name = status.TryGetProperty("name", out var n) ? n.GetString() : Loc.T("Your mouse");
            ClipToast.Show(Loc.F("{0}: battery {1}%", name, pct), Loc.T("Charge it soon."), false);
        }
        TweakEngine.Save();
    }
}
