using System.Net.WebSockets;
using System.Text;
using System.Text.Json;

namespace Pulse.Core.Games.Live;

/// <summary>
/// Rocket League: Psyonix's official Stats API, which the game serves on this PC (a WebSocket on 127.0.0.1:49124)
/// once it's switched on in the game's TAStatsAPI.ini. Vanta switches it on (one setting, takes effect the next time
/// Rocket League starts), then clips your goals, assists, epic saves and demos, and makes a recap when the match
/// ends. Nothing leaves this PC.
/// </summary>
public sealed class RocketLeagueLive : IDisposable
{
    public const string Game = "Rocket League";
    const string Section = "[TAGame.MatchStatsExporter_TA]";
    const int WebPort = 49124;

    CancellationTokenSource _cts;
    DateTime _start;
    readonly Dictionary<string, int> _targets = new();   // who the camera follows while playing: that's you
    readonly List<string> _highlights = new();
    JsonElement _state;
    bool _ended;

    public static bool InGame() => Pulse.Core.Measurement.GameDetector.IsRunning("RocketLeague");

    /// <summary>The name the camera follows most while the match is live (not in replays): the player at this PC.</summary>
    internal string Me => _targets.Count == 0 ? null : _targets.MaxBy(kv => kv.Value).Key;

    /// <summary>
    /// Switches the Stats API on for every Rocket League install found (Steam and Epic). Returns true when a file was
    /// changed (it takes effect the next time the game starts).
    /// </summary>
    public static bool Enable()
    {
        bool changed = false;
        foreach (var (name, path) in PcDiagnostics.LauncherGames())
        {
            if (!name.Contains("Rocket League", StringComparison.OrdinalIgnoreCase)) continue;
            try
            {
                var dir = Path.Combine(path, "TAGame", "Config");
                if (!Directory.Exists(dir)) continue;
                var ini = Path.Combine(dir, "TAStatsAPI.ini");
                if (!File.Exists(ini)) ini = Path.Combine(dir, "DefaultStatsAPI.ini");
                var text = File.Exists(ini) ? File.ReadAllText(ini) : "";
                var next = WithStatsOn(text);
                if (next == text) continue;
                File.WriteAllText(ini, next);
                changed = true;
            }
            catch { }
        }
        return changed;
    }

    /// <summary>The .ini with the Stats API on (PacketSendRate 10, WebPort 49124), everything else kept.</summary>
    internal static string WithStatsOn(string ini)
    {
        var lines = (ini ?? "").Replace("\r\n", "\n").Split('\n').ToList();
        if (lines.Count == 1 && lines[0] == "") lines.Clear();
        int at = lines.FindIndex(l => l.Trim().Equals(Section, StringComparison.OrdinalIgnoreCase));
        if (at < 0) { if (lines.Count > 0 && lines[^1].Trim() != "") lines.Add(""); lines.Add(Section); at = lines.Count - 1; }
        int end = lines.FindIndex(at + 1, l => l.TrimStart().StartsWith('['));
        if (end < 0) end = lines.Count;
        void Set(string key, string value, Func<string, bool> good)
        {
            int i = lines.FindIndex(at + 1, end - at - 1, l => l.Split('=')[0].Trim().Equals(key, StringComparison.OrdinalIgnoreCase));
            if (i >= 0)
            {
                var cur = lines[i].Contains('=') ? lines[i][(lines[i].IndexOf('=') + 1)..].Trim() : "";
                if (!good(cur)) lines[i] = $"{key}={value}";
            }
            else { lines.Insert(end, $"{key}={value}"); end++; }
        }
        Set("PacketSendRate", "10", v => double.TryParse(v, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var d) && d > 0);
        Set("WebPort", WebPort.ToString(), v => v == WebPort.ToString());
        return string.Join("\r\n", lines).TrimEnd() + "\r\n";
    }

    public void Start()
    {
        if (_cts != null) return;
        _cts = new CancellationTokenSource();
        Reset();
        var token = _cts.Token;
        _ = Task.Run(async () =>
        {
            while (!token.IsCancellationRequested)
            {
                try { await Listen(token); } catch { }
                try { await Task.Delay(3000, token); } catch { break; }   // the game isn't serving yet (menus, loading)
            }
        });
    }

    void Reset()
    {
        _start = DateTime.Now;
        _targets.Clear();
        _highlights.Clear();
        _state = default;
        _ended = false;
    }

    public void Stop()
    {
        if (!_ended && _state.ValueKind == JsonValueKind.Object && _highlights.Count > 0) Finish(-1);
        _cts?.Cancel();
        _cts = null;
    }

    public void Dispose() => Stop();

    async Task Listen(CancellationToken ct)
    {
        using var ws = new ClientWebSocket();
        await ws.ConnectAsync(new Uri($"ws://127.0.0.1:{WebPort}"), ct);
        var buf = new byte[1 << 16];
        var msg = new MemoryStream();
        while (ws.State == WebSocketState.Open && !ct.IsCancellationRequested)
        {
            var r = await ws.ReceiveAsync(buf, ct);
            if (r.MessageType == WebSocketMessageType.Close) break;
            msg.Write(buf, 0, r.Count);
            if (!r.EndOfMessage) continue;
            try { Handle(Encoding.UTF8.GetString(msg.GetBuffer(), 0, (int)msg.Length)); } catch { }
            msg.SetLength(0);
        }
    }

    /// <summary>One message from the game: {"Event": "...", "Data": {...}} (Data can also arrive as a JSON string).</summary>
    internal void Handle(string json)
    {
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        var ev = root.Str("Event");
        if (root.Get("Data") is not { } data) return;
        JsonDocument inner = null;
        if (data.ValueKind == JsonValueKind.String) { inner = JsonDocument.Parse(data.GetString()!); data = inner.RootElement; }
        try
        {
            switch (ev)
            {
                case "MatchCreated":
                case "MatchInitialized":
                    if (_ended || _state.ValueKind != JsonValueKind.Object) Reset();
                    break;
                case "UpdateState":
                    _state = data.Clone();
                    // While playing (not a replay), the camera follows you.
                    if (data.Get("Game", "bReplay") is not { ValueKind: JsonValueKind.True }
                        && data.Get("Game", "bHasTarget") is { ValueKind: JsonValueKind.True }
                        && data.Str("Game", "Target", "Name") is { Length: > 0 } t)
                        _targets[t] = _targets.GetValueOrDefault(t) + 1;
                    break;
                case "GoalScored":
                    if (IsMe(data.Str("Scorer", "Name"))) Clip("Goal", 15);
                    else if (IsMe(data.Str("Assister", "Name"))) Clip("Assist", 15);
                    break;
                case "StatfeedEvent":
                    if (!IsMe(data.Str("MainTarget", "Name"))) break;
                    switch (data.Str("EventName"))
                    {
                        case "Demolish": Clip("Demo", 10); break;
                        case "EpicSave": Clip("Epic save", 12); break;
                    }
                    break;
                case "MatchEnded":
                    Finish(data.Get("WinnerTeamNum") is { ValueKind: JsonValueKind.Number } w ? w.GetInt32() : -1);
                    break;
            }
        }
        finally { inner?.Dispose(); }
    }

    bool IsMe(string name) => !string.IsNullOrEmpty(name) && Me is { } me && name.Equals(me, StringComparison.OrdinalIgnoreCase);

    void Clip(string label, int seconds)
    {
        _highlights.Add(label);
        MatchEvents.RaiseHighlight(Game, label, seconds);
    }

    /// <summary>"Stadium_P" → "DFH Stadium"-style names aren't in the data; this just tidies the arena's code name.</summary>
    internal static string PrettyArena(string arena)
    {
        if (string.IsNullOrEmpty(arena)) return "";
        var a = arena.Split('_')[0];
        return System.Text.RegularExpressions.Regex.Replace(a, "(?<=[a-z])(?=[A-Z])", " ");
    }

    void Finish(int winner)
    {
        if (_ended) return;
        _ended = true;
        var me = Me;
        var m = new MatchRecord { Game = Game, Start = _start, End = DateTime.Now, Highlights = _highlights.ToList() };
        if (_state.ValueKind == JsonValueKind.Object)
        {
            m.Map = PrettyArena(_state.Str("Game", "Arena"));
            int myTeam = -1;
            if (_state.Get("Players") is { ValueKind: JsonValueKind.Array } players)
                foreach (var p in players.EnumerateArray())
                    if (me != null && p.Str("Name").Equals(me, StringComparison.OrdinalIgnoreCase))
                    {
                        myTeam = p.Int("TeamNum");
                        m.Kills = p.Int("Goals"); m.Assists = p.Int("Assists");
                        m.Extras.Add($"{p.Int("Saves")} saves");
                        m.Extras.Add($"{p.Int("Shots")} shots");
                        if (p.Int("Demos") > 0) m.Extras.Add($"{p.Int("Demos")} demos");
                        m.Extras.Add($"Score {p.Int("Score")}");
                    }
            if (_state.Get("Game", "Teams") is { ValueKind: JsonValueKind.Array } teams && myTeam >= 0)
            {
                int mine = 0, theirs = 0;
                foreach (var t in teams.EnumerateArray()) if (t.Int("TeamNum") == myTeam) mine = t.Int("Score"); else theirs = t.Int("Score");
                m.Score = $"{mine} : {theirs}";
            }
            if (winner >= 0 && myTeam >= 0) m.Result = winner == myTeam ? "Win" : "Loss";
        }
        MatchEvents.RaiseFinished(m);
    }
}
