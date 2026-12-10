using System.Collections.Concurrent;
using System.Globalization;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading.Channels;
using Pulse.Core.Clips;

namespace Pulse.Core.Phone;

/// <summary>A phone that was paired. Only a hash of its key is kept, so the settings file can't sign anyone in.</summary>
public sealed class PhoneDevice
{
    public string Id { get; set; } = "";
    /// <summary>"iPhone", "Pixel 8"… (what the phone says it is).</summary>
    public string Name { get; set; } = "Phone";
    public string KeyHash { get; set; } = "";
    public DateTime Added { get; set; }
    public DateTime LastSeen { get; set; }
}

/// <summary>What the phone companion needs from the rest of Vanta.</summary>
public interface IPhoneHost
{
    /// <summary>Your clips, newest first.</summary>
    List<ClipFile> Clips();
    /// <summary>A clip's picture (a JPEG path), or null.</summary>
    string Thumbnail(ClipFile clip);
    /// <summary>What Clips is doing, for the phone's top bar and remote.</summary>
    object Status();
    /// <summary>Saves the last <paramref name="seconds"/> of the replay (0 = the usual length). Returns the clip's path, or null.</summary>
    Task<string> SaveClip(int seconds);
    /// <summary>Saves a screenshot. Returns its path, or null.</summary>
    Task<string> SaveScreenshot();
    /// <summary>Marks this moment in the replay. False when nothing is recording.</summary>
    bool Bookmark();
    /// <summary>Starts or stops a long recording. Returns whether one is running afterwards, or null when nothing can record.</summary>
    Task<bool?> ToggleRecording();
    void SetFavorite(ClipFile clip, bool on);
    void Rename(ClipFile clip, string name);
    /// <summary>A share link for a clip (uploads it if needed).</summary>
    Task<string> Link(string clip);
    /// <summary>Vanta's icon (PNG), for the phone's home screen.</summary>
    byte[] Icon { get; }
    /// <summary>
    /// A video or screenshot sent from the phone (a console's capture, usually): file it in the library under
    /// <paramref name="game"/>. <paramref name="file"/> is a temporary file Vanta may move. Returns where it went.
    /// </summary>
    Task<string> Import(string file, string originalName, string game, DateTime created);

    IReadOnlyList<PhoneDevice> Devices();
    /// <summary>A phone just paired: keep it.</summary>
    void Paired(PhoneDevice device);
    /// <summary>A paired phone asked for something (called at most once a minute per phone).</summary>
    void Seen(PhoneDevice device);
    /// <summary>A phone signed itself out.</summary>
    void Forget(PhoneDevice device);
}

/// <summary>
/// The phone companion: a small web server on your own network. A phone pairs once by scanning the code in Vanta (or
/// typing it), then gets its own key. It sees your clips, plays and downloads them, renames and stars them, makes share
/// links, and works as a remote for the replay (save the last 15 s to 2 min, screenshot, bookmark, long recording),
/// with what Clips is doing pushed to it live. It answers only devices on your own network, never the internet, and
/// only phones that paired. A plain TCP listener (not HttpListener), so it needs no URL reservation.
/// </summary>
public sealed class PhoneServer : IDisposable
{
    readonly IPhoneHost _host;
    TcpListener _listener;
    readonly CancellationTokenSource _stop = new();
    readonly ConcurrentDictionary<Channel<string>, string> _streams = new();
    readonly ConcurrentDictionary<string, (int Count, DateTime Since)> _tries = new();

    public int Port { get; private set; }
    public bool Running => _listener != null && !_stop.IsCancellationRequested;

    /// <summary>How long a pairing code works.</summary>
    public static readonly TimeSpan CodeLife = TimeSpan.FromMinutes(10);
    /// <summary>The pairing code shown in Vanta right now ("K7QM-2XPA"), and when it stops working.</summary>
    public string Code { get; private set; }
    public DateTime CodeExpires { get; private set; }
    /// <summary>Phones with Vanta's page open right now (each keeps a live connection).</summary>
    public int Connected => _streams.Count;
    /// <summary>A phone paired, a phone opened or closed the page.</summary>
    public event Action Activity;

    /// <summary>For tests: what counts as "now".</summary>
    internal Func<DateTime> Clock = () => DateTime.UtcNow;

    public PhoneServer(IPhoneHost host)
    {
        _host = host;
        NewCode();
    }

    // ───────── Codes and keys ─────────

    /// <summary>Letters that can't be mistaken for each other (no 0/O, 1/I/L).</summary>
    const string Alphabet = "ABCDEFGHJKMNPQRSTUVWXYZ23456789";

    /// <summary>A fresh pairing code; the old one stops working.</summary>
    public string NewCode()
    {
        var b = RandomNumberGenerator.GetBytes(8);
        var sb = new StringBuilder(9);
        for (int i = 0; i < 8; i++)
        {
            if (i == 4) sb.Append('-');
            sb.Append(Alphabet[b[i] % Alphabet.Length]);
        }
        Code = sb.ToString();
        CodeExpires = Clock().Add(CodeLife);
        return Code;
    }

    /// <summary>The code, renewed first if it ran out.</summary>
    public string CurrentCode() => Clock() >= CodeExpires ? NewCode() : Code;

    /// <summary>"k7qm 2xpa", "K7QM2XPA" and "K7QM-2XPA" are the same code.</summary>
    internal static string Normalize(string code) =>
        new string((code ?? "").ToUpperInvariant().Where(char.IsLetterOrDigit).ToArray());

    /// <summary>A phone's key: 32 random bytes as URL-safe letters.</summary>
    internal static string NewKey() => Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    internal static string Hash(string key) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(key ?? ""))).ToLowerInvariant();

    /// <summary>The paired phone a key belongs to, or null.</summary>
    internal PhoneDevice DeviceFor(string key)
    {
        if (string.IsNullOrEmpty(key)) return null;
        var h = Encoding.ASCII.GetBytes(Hash(key));
        PhoneDevice found = null;
        foreach (var d in _host.Devices())
            if (CryptographicOperations.FixedTimeEquals(h, Encoding.ASCII.GetBytes(d.KeyHash ?? ""))) found = d;
        return found;
    }

    /// <summary>A short name for the phone from its browser's description.</summary>
    internal static string NameFrom(string userAgent)
    {
        var ua = userAgent ?? "";
        if (ua.Contains("iPad", StringComparison.Ordinal)) return "iPad";
        if (ua.Contains("iPhone", StringComparison.Ordinal)) return "iPhone";
        var m = System.Text.RegularExpressions.Regex.Match(ua, @"Android [\d.]+; (?:[a-z]{2}-[a-z]{2}; )?([^;)]+?)(?: Build/[^;)]*)?\)");
        if (m.Success)
        {
            var model = m.Groups[1].Value.Trim();
            return model is "K" or "" ? "Android phone" : model;   // newer Chrome hides the model as "K"
        }
        if (ua.Contains("Android", StringComparison.Ordinal)) return "Android phone";
        if (ua.Contains("Windows", StringComparison.Ordinal)) return "Windows PC";
        if (ua.Contains("Macintosh", StringComparison.Ordinal)) return "Mac";
        return "Phone";
    }

    /// <summary>At most 10 pairing tries a minute from one address: a code can't be guessed.</summary>
    internal bool TooManyTries(string from)
    {
        var now = Clock();
        var t = _tries.AddOrUpdate(from, _ => (1, now), (_, o) => now - o.Since > TimeSpan.FromMinutes(1) ? (1, now) : (o.Count + 1, o.Since));
        return t.Count > 10;
    }

    /// <summary>Pairs a phone with the code. Returns its key, or null for a wrong or expired code.</summary>
    internal string Pair(string code, string name)
    {
        if (Clock() >= CodeExpires || Normalize(code) != Normalize(Code)) return null;
        var key = NewKey();
        var now = Clock();
        name = string.IsNullOrWhiteSpace(name) ? "Phone" : name.Trim();
        var d = new PhoneDevice { Id = Guid.NewGuid().ToString("N")[..12], Name = name[..Math.Min(name.Length, 40)], KeyHash = Hash(key), Added = now, LastSeen = now };
        _host.Paired(d);
        NewCode();   // each code pairs one phone
        Activity?.Invoke();
        return key;
    }

    // ───────── Listening ─────────

    /// <summary>Starts listening on the port, or the next free one of the ten after it. Returns the port.</summary>
    public int Start(int port, bool loopbackOnly = false)
    {
        Exception last = null;
        for (int p = port; p < port + 10; p++)
        {
            try
            {
                var l = new TcpListener(loopbackOnly ? IPAddress.Loopback : IPAddress.Any, p);
                l.Start();
                _listener = l;
                Port = p;
                _ = Task.Run(AcceptLoop);
                _ = Task.Run(Heartbeat);
                return p;
            }
            catch (SocketException ex) { last = ex; }
        }
        throw new InvalidOperationException("Every port from " + port + " to " + (port + 9) + " is taken on this PC.", last);
    }

    public void Dispose()
    {
        _stop.Cancel();
        try { _listener?.Stop(); } catch { }
        _listener = null;
        foreach (var c in _streams.Keys) c.Writer.TryComplete();
    }

    async Task AcceptLoop()
    {
        while (!_stop.IsCancellationRequested)
        {
            TcpClient c;
            try { c = await _listener.AcceptTcpClientAsync(_stop.Token); }
            catch { break; }
            _ = Task.Run(() => Serve(c));
        }
    }

    /// <summary>Tells every open phone page something changed: "status" (what Clips is doing) or "clips" (the library).</summary>
    public void Notify(string kind)
    {
        if (_streams.IsEmpty) return;
        string data = kind == "status" ? JsonSerializer.Serialize(_host.Status(), Json) : "{}";
        var msg = $"event: {kind}\ndata: {data}\n\n";
        foreach (var c in _streams.Keys) c.Writer.TryWrite(msg);
    }

    /// <summary>A comment every 20 s keeps phones' connections (and the Wi-Fi's) from timing out.</summary>
    async Task Heartbeat()
    {
        while (!_stop.IsCancellationRequested)
        {
            try { await Task.Delay(20_000, _stop.Token); } catch { return; }
            foreach (var c in _streams.Keys) c.Writer.TryWrite(": ping\n\n");
        }
    }

    // ───────── Who may connect ─────────

    /// <summary>Only this PC and devices on the same home network: never a request that came from the internet.</summary>
    internal static bool IsLocal(IPAddress a)
    {
        if (a == null) return false;
        if (a.IsIPv4MappedToIPv6) a = a.MapToIPv4();
        if (IPAddress.IsLoopback(a)) return true;
        if (a.AddressFamily == AddressFamily.InterNetworkV6)
        {
            var b6 = a.GetAddressBytes();
            return a.IsIPv6LinkLocal || a.IsIPv6SiteLocal || (b6[0] & 0xFE) == 0xFC;   // fe80::/10, fec0::/10, fc00::/7
        }
        var b = a.GetAddressBytes();
        return b[0] == 10
            || (b[0] == 172 && b[1] >= 16 && b[1] <= 31)
            || (b[0] == 192 && b[1] == 168)
            || (b[0] == 169 && b[1] == 254);
    }

    /// <summary>A network this PC is on: the adapter's name and this PC's address on it.</summary>
    public sealed record Lan(string Adapter, IPAddress Address, bool Wired);

    /// <summary>
    /// This PC's addresses on home networks, best first: adapters with a router, wired before Wi-Fi, never VPNs or
    /// virtual switches (Hyper-V, WSL, VirtualBox).
    /// </summary>
    public static List<Lan> LanAddresses()
    {
        try
        {
            return NetworkInterface.GetAllNetworkInterfaces()
                .Where(n => n.OperationalStatus == OperationalStatus.Up && n.NetworkInterfaceType is not (NetworkInterfaceType.Loopback or NetworkInterfaceType.Tunnel or NetworkInterfaceType.Ppp))
                .Where(n => !Virtual(n.Description) && !Virtual(n.Name))
                .Select(n => (n, p: n.GetIPProperties()))
                .Where(x => x.p.GatewayAddresses.Any(g => g.Address.AddressFamily == AddressFamily.InterNetwork && !g.Address.Equals(IPAddress.Any)))
                .SelectMany(x => x.p.UnicastAddresses
                    .Where(u => u.Address.AddressFamily == AddressFamily.InterNetwork && IsLocal(u.Address) && !IPAddress.IsLoopback(u.Address) && u.Address.GetAddressBytes()[0] != 169)
                    .Select(u => new Lan(x.n.Name, u.Address, x.n.NetworkInterfaceType is NetworkInterfaceType.Ethernet or NetworkInterfaceType.GigabitEthernet)))
                .OrderBy(l => l.Wired ? 0 : 1)
                .ToList();
        }
        catch { return new(); }
    }

    internal static bool Virtual(string s) =>
        System.Text.RegularExpressions.Regex.IsMatch(s ?? "", @"virtual|vpn|vEthernet|hyper-v|wsl|vmware|virtualbox|tap-|wireguard|tailscale|zerotier|hamachi|loopback|bluetooth",
            System.Text.RegularExpressions.RegexOptions.IgnoreCase);

    /// <summary>The link the pairing code holds. The code is after the # so it never travels in a request line.</summary>
    public static string PairUrl(IPAddress ip, int port, string code) => $"http://{ip}:{port}/#p={Normalize(code)}";

    // ───────── HTTP ─────────

    internal sealed record Request(string Method, string Path, Dictionary<string, string> Query, Dictionary<string, string> Headers);

    /// <summary>Reads the request line and headers ("GET /api/clips?x=1 HTTP/1.1"), or null when it isn't one.</summary>
    internal static Request Parse(string head)
    {
        var lines = head.Split("\r\n");
        var first = lines[0].Split(' ');
        if (first.Length < 3 || !first[2].StartsWith("HTTP/", StringComparison.Ordinal)) return null;
        var target = first[1];
        int q = target.IndexOf('?');
        string path = q >= 0 ? target[..q] : target;
        var query = new Dictionary<string, string>(StringComparer.Ordinal);
        if (q >= 0)
            foreach (var pair in target[(q + 1)..].Split('&', StringSplitOptions.RemoveEmptyEntries))
            {
                int e = pair.IndexOf('=');
                var k = Uri.UnescapeDataString(e >= 0 ? pair[..e] : pair);
                query[k] = e >= 0 ? Uri.UnescapeDataString(pair[(e + 1)..].Replace('+', ' ')) : "";
            }
        var headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var l in lines.Skip(1))
        {
            int c = l.IndexOf(':');
            if (c > 0) headers[l[..c].Trim()] = l[(c + 1)..].Trim();
        }
        return new Request(first[0].ToUpperInvariant(), Uri.UnescapeDataString(path), query, headers);
    }

    /// <summary>"bytes=100-" or "bytes=100-199" against a file's length: the part to send, or null for all of it.</summary>
    internal static (long From, long To)? ParseRange(string header, long length)
    {
        if (string.IsNullOrEmpty(header) || !header.StartsWith("bytes=", StringComparison.OrdinalIgnoreCase) || length <= 0) return null;
        var spec = header[6..].Split(',')[0].Trim();
        int dash = spec.IndexOf('-');
        if (dash < 0) return null;
        var a = spec[..dash].Trim();
        var b = spec[(dash + 1)..].Trim();
        long from, to;
        if (a.Length == 0)
        {
            // "bytes=-500": the last 500 bytes
            if (!long.TryParse(b, NumberStyles.None, CultureInfo.InvariantCulture, out var tail) || tail <= 0) return null;
            from = Math.Max(0, length - tail); to = length - 1;
        }
        else
        {
            if (!long.TryParse(a, NumberStyles.None, CultureInfo.InvariantCulture, out from)) return null;
            to = b.Length == 0 ? length - 1 : long.TryParse(b, NumberStyles.None, CultureInfo.InvariantCulture, out var t) ? Math.Min(t, length - 1) : -1;
            if (to < from || from >= length) return null;
        }
        return (from, to);
    }

    /// <summary>A short, stable id for a clip (from its path), so links never carry the PC's folders.</summary>
    internal static string IdOf(string path) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(path.ToLowerInvariant())))[..16].ToLowerInvariant();

    async Task Serve(TcpClient client)
    {
        using (client)
        {
            try
            {
                client.NoDelay = true;
                if (client.Client.RemoteEndPoint is not IPEndPoint remote || !IsLocal(remote.Address)) return;
                var stream = client.GetStream();
                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(_stop.Token);
                timeout.CancelAfter(TimeSpan.FromSeconds(15));
                var (head, extra) = await ReadHead(stream, timeout.Token);
                if (head == null) return;
                var req = Parse(head);
                if (req == null) { await Send(stream, 400, "text/plain", "Bad request"u8.ToArray()); return; }
                await Route(stream, req, remote.Address, extra);
                await stream.FlushAsync();
                client.Client.Shutdown(SocketShutdown.Send);   // the whole answer goes out before the connection closes
            }
            catch { }
        }
    }

    /// <summary>The request's head, and whatever of its body already arrived with it.</summary>
    static async Task<(string Head, byte[] Extra)> ReadHead(NetworkStream s, CancellationToken ct)
    {
        var buf = new byte[16384];
        int n = 0;
        while (n < buf.Length)
        {
            int r = await s.ReadAsync(buf.AsMemory(n), ct);
            if (r <= 0) return (null, null);
            n += r;
            int end = buf.AsSpan(0, n).IndexOf("\r\n\r\n"u8);
            if (end >= 0) return (Encoding.ASCII.GetString(buf, 0, end), buf[(end + 4)..n]);
        }
        return (null, null);
    }

    static readonly string[] VideoTypes = { ".mp4", ".mov", ".m4v", ".webm", ".mkv", ".3gp" };
    static readonly string[] ImageTypes = { ".jpg", ".jpeg", ".png", ".heic", ".heif", ".webp" };
    /// <summary>The biggest file a phone may send (a long 4K video is a few GB).</summary>
    public const long MaxImport = 8L << 30;

    /// <summary>"video", "image", or null for a file that can't be imported.</summary>
    internal static string KindOf(string name)
    {
        var ext = Path.GetExtension(name ?? "").ToLowerInvariant();
        return VideoTypes.Contains(ext) ? "video" : ImageTypes.Contains(ext) ? "image" : null;
    }

    /// <summary>When the file was made, from the phone's milliseconds; now when missing or nonsense.</summary>
    internal static DateTime CreatedFrom(string ms, DateTime now)
    {
        if (!long.TryParse(ms, NumberStyles.None, CultureInfo.InvariantCulture, out var v)) return now;
        try
        {
            var t = DateTimeOffset.FromUnixTimeMilliseconds(v).LocalDateTime;
            return t.Year < 2010 || t > now.AddDays(1) ? now : t;
        }
        catch { return now; }
    }

    /// <summary>
    /// Takes a file from the phone: the body is written to a temporary file as it arrives (never all in memory),
    /// then handed to Vanta to file in the library. Stops if the phone goes quiet for a minute.
    /// </summary>
    async Task Import(NetworkStream s, Request r, byte[] extra)
    {
        var name = r.Query.TryGetValue("name", out var n) ? Path.GetFileName(n) : "";
        var kind = KindOf(name);
        if (kind == null) { await SendJson(s, 415, new { error = "Vanta takes videos (MP4, MOV) and pictures (JPG, PNG)." }); return; }
        if (!r.Headers.TryGetValue("Content-Length", out var cl) || !long.TryParse(cl, NumberStyles.None, CultureInfo.InvariantCulture, out var length) || length <= 0)
        { await SendJson(s, 411, new { error = "No file came with the request." }); return; }
        if (length > MaxImport) { await SendJson(s, 413, new { error = "That file is over 8 GB." }); return; }
        var dir = Path.Combine(Path.GetTempPath(), "Vanta", "phone-import");
        Directory.CreateDirectory(dir);
        var tmp = Path.Combine(dir, Guid.NewGuid().ToString("N") + Path.GetExtension(name).ToLowerInvariant());
        try
        {
            using (var f = new FileStream(tmp, FileMode.CreateNew, FileAccess.Write, FileShare.None, 1 << 20, useAsync: true))
            {
                long got = Math.Min(extra.Length, length);
                await f.WriteAsync(extra.AsMemory(0, (int)got));
                var buf = new byte[1 << 20];
                while (got < length)
                {
                    using var idle = CancellationTokenSource.CreateLinkedTokenSource(_stop.Token);
                    idle.CancelAfter(TimeSpan.FromSeconds(60));
                    int k = await s.ReadAsync(buf.AsMemory(0, (int)Math.Min(buf.Length, length - got)), idle.Token);
                    if (k <= 0) throw new IOException("The phone stopped sending.");
                    await f.WriteAsync(buf.AsMemory(0, k));
                    got += k;
                }
            }
            var game = r.Query.TryGetValue("game", out var g) && g.Trim().Length > 0 ? g.Trim() : "Console";
            var saved = await _host.Import(tmp, name, game, CreatedFrom(r.Query.TryGetValue("t", out var t) ? t : null, DateTime.Now));
            await SendJson(s, 200, new { ok = true, kind, id = kind == "video" ? IdOf(saved) : null, name = Path.GetFileName(saved) });
        }
        catch (Exception ex) { await SendJson(s, 500, new { error = ex.Message }); }
        finally { try { if (File.Exists(tmp)) File.Delete(tmp); } catch { } }
    }

    internal static readonly JsonSerializerOptions Json = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase };

    async Task Route(NetworkStream s, Request r, IPAddress from, byte[] extra)
    {
        switch (r.Path)
        {
            case "/" or "/index.html": await Send(s, 200, "text/html; charset=utf-8", Encoding.UTF8.GetBytes(PhonePage.Html)); return;
            case "/manifest.json": await Send(s, 200, "application/manifest+json", Encoding.UTF8.GetBytes(PhonePage.Manifest)); return;
            case "/icon.png": await Send(s, _host.Icon != null ? 200 : 404, "image/png", _host.Icon ?? Array.Empty<byte>(), cache: true); return;
        }

        if (r.Method == "POST" && r.Path == "/api/pair")
        {
            if (TooManyTries(from.ToString())) { await SendJson(s, 429, new { error = "wait" }); return; }
            var name = r.Query.TryGetValue("name", out var n) && n.Length > 0 ? n : NameFrom(r.Headers.TryGetValue("User-Agent", out var ua) ? ua : null);
            var key = Pair(r.Query.TryGetValue("code", out var c) ? c : null, name);
            if (key == null) { await SendJson(s, 403, new { error = "code" }); return; }
            await SendJson(s, 200, new { key, name });
            return;
        }

        string given = r.Headers.TryGetValue("X-Vanta-Key", out var hk) ? hk : r.Query.TryGetValue("k", out var qk) ? qk : null;
        var device = DeviceFor(given);
        if (device == null) { await SendJson(s, 401, new { error = "pair" }); return; }
        if (Clock() - device.LastSeen > TimeSpan.FromMinutes(1)) { device.LastSeen = Clock(); _host.Seen(device); }

        switch (r.Method, r.Path)
        {
            case ("GET", "/api/status"):
                await SendJson(s, 200, _host.Status());
                return;
            case ("GET", "/api/events"):
                await Events(s);
                return;
            case ("GET", "/api/clips"):
            {
                var list = _host.Clips().Take(400).Select(c => new
                {
                    id = IdOf(c.Path), title = c.Heading, game = c.Game, seconds = Math.Round(c.Seconds, 1), size = c.Size,
                    made = c.Created.ToUniversalTime().ToString("o", CultureInfo.InvariantCulture), fav = c.Favorite, saved = c.Saved, auto = c.Auto,
                });
                await SendJson(s, 200, list);
                return;
            }
            case ("GET", "/api/thumb"):
            {
                var clip = Find(r);
                var t = clip != null ? _host.Thumbnail(clip) : null;
                if (t == null || !File.Exists(t)) { await Send(s, 404, "text/plain", Array.Empty<byte>()); return; }
                await SendFile(s, t, "image/jpeg", null, null, cache: true);
                return;
            }
            case ("GET" or "HEAD", "/api/video"):
            {
                var clip = Find(r);
                if (clip == null || !File.Exists(clip.Path)) { await Send(s, 404, "text/plain", Array.Empty<byte>()); return; }
                string disposition = r.Query.ContainsKey("dl") ? $"attachment; filename=\"{SafeName(clip)}\"" : null;
                await SendFile(s, clip.Path, "video/mp4", r.Headers.TryGetValue("Range", out var range) ? range : null, disposition, head: r.Method == "HEAD");
                return;
            }
            case ("POST", "/api/save"):
            {
                int sec = r.Query.TryGetValue("s", out var sv) && int.TryParse(sv, NumberStyles.None, CultureInfo.InvariantCulture, out var x) ? Math.Clamp(x, 5, 1200) : 0;
                var path = await _host.SaveClip(sec);
                await SendJson(s, 200, new { ok = path != null, id = path != null ? IdOf(path) : null });
                return;
            }
            case ("POST", "/api/shot"):
                await SendJson(s, 200, new { ok = await _host.SaveScreenshot() != null });
                return;
            case ("POST", "/api/mark"):
                await SendJson(s, 200, new { ok = _host.Bookmark() });
                return;
            case ("POST", "/api/record"):
            {
                var on = await _host.ToggleRecording();
                await SendJson(s, 200, new { ok = on != null, recording = on == true });
                return;
            }
            case ("POST", "/api/fav"):
            {
                var clip = Find(r);
                if (clip == null) { await SendJson(s, 404, new { error = "gone" }); return; }
                _host.SetFavorite(clip, r.Query.TryGetValue("on", out var on) && on == "1");
                await SendJson(s, 200, new { ok = true });
                return;
            }
            case ("POST", "/api/rename"):
            {
                var clip = Find(r);
                if (clip == null) { await SendJson(s, 404, new { error = "gone" }); return; }
                var name = (r.Query.TryGetValue("name", out var nm) ? nm : "").Trim();
                _host.Rename(clip, name.Length > 80 ? name[..80] : name);
                await SendJson(s, 200, new { ok = true });
                return;
            }
            case ("POST", "/api/link"):
            {
                var clip = Find(r);
                if (clip == null) { await SendJson(s, 404, new { error = "gone" }); return; }
                try { await SendJson(s, 200, new { url = await _host.Link(clip.Path) }); }
                catch (Exception ex) { await SendJson(s, 500, new { error = ex.Message }); }
                return;
            }
            case ("POST", "/api/import"):
                await Import(s, r, extra);
                return;
            case ("POST", "/api/forget"):
                _host.Forget(device);
                Activity?.Invoke();
                await SendJson(s, 200, new { ok = true });
                return;
        }
        await Send(s, 404, "text/plain", "Not found"u8.ToArray());
    }

    /// <summary>
    /// Server-sent events: the page stays connected and is told the moment something changes (a clip saved, the
    /// replay starting or stopping), instead of asking every few seconds. Ends when the phone goes away.
    /// </summary>
    async Task Events(NetworkStream s)
    {
        var head = "HTTP/1.1 200 OK\r\nContent-Type: text/event-stream\r\nCache-Control: no-store\r\nConnection: keep-alive\r\n\r\n";
        await s.WriteAsync(Encoding.ASCII.GetBytes(head));
        var ch = Channel.CreateBounded<string>(new BoundedChannelOptions(64) { FullMode = BoundedChannelFullMode.DropOldest });
        _streams[ch] = "";
        Activity?.Invoke();
        try
        {
            var first = $"retry: 3000\nevent: status\ndata: {JsonSerializer.Serialize(_host.Status(), Json)}\n\n";
            await s.WriteAsync(Encoding.UTF8.GetBytes(first), _stop.Token);
            await foreach (var msg in ch.Reader.ReadAllAsync(_stop.Token))
            {
                await s.WriteAsync(Encoding.UTF8.GetBytes(msg), _stop.Token);
                await s.FlushAsync(_stop.Token);
            }
        }
        catch { }
        finally
        {
            _streams.TryRemove(ch, out _);
            Activity?.Invoke();
        }
    }

    ClipFile Find(Request r) =>
        r.Query.TryGetValue("id", out var id) ? _host.Clips().FirstOrDefault(c => IdOf(c.Path) == id) : null;

    static string SafeName(ClipFile c)
    {
        var n = new string(Path.GetFileName(c.Path).Select(ch => ch < 32 || ch > 126 || ch is '"' or '\\' ? '_' : ch).ToArray());
        return n.Length > 0 ? n : "clip.mp4";
    }

    static Task SendJson(NetworkStream s, int code, object body) => Send(s, code, "application/json", JsonSerializer.SerializeToUtf8Bytes(body, Json));

    static string Reason(int code) => code switch
    {
        200 => "OK", 206 => "Partial Content", 400 => "Bad Request", 401 => "Unauthorized", 403 => "Forbidden", 404 => "Not Found",
        411 => "Length Required", 413 => "Content Too Large", 415 => "Unsupported Media Type", 416 => "Range Not Satisfiable", 429 => "Too Many Requests", 500 => "Internal Server Error", _ => "OK",
    };

    static async Task Send(NetworkStream s, int code, string type, byte[] body, bool cache = false)
    {
        var head = $"HTTP/1.1 {code} {Reason(code)}\r\nContent-Type: {type}\r\nContent-Length: {body.Length}\r\n" +
                   (cache ? "Cache-Control: max-age=86400\r\n" : "Cache-Control: no-store\r\n") +
                   "X-Content-Type-Options: nosniff\r\nReferrer-Policy: no-referrer\r\nConnection: close\r\n\r\n";
        await s.WriteAsync(Encoding.ASCII.GetBytes(head));
        if (body.Length > 0) await s.WriteAsync(body);
    }

    static async Task SendFile(NetworkStream s, string path, string type, string range, string disposition, bool cache = false, bool head = false)
    {
        using var f = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 1 << 16, useAsync: true);
        long len = f.Length;
        var part = ParseRange(range, len);
        if (range != null && part == null && range.StartsWith("bytes=", StringComparison.OrdinalIgnoreCase))
        {
            await s.WriteAsync(Encoding.ASCII.GetBytes($"HTTP/1.1 416 {Reason(416)}\r\nContent-Range: bytes */{len}\r\nContent-Length: 0\r\nConnection: close\r\n\r\n"));
            return;
        }
        long from = part?.From ?? 0, to = part?.To ?? len - 1, count = Math.Max(0, to - from + 1);
        var sb = new StringBuilder();
        sb.Append($"HTTP/1.1 {(part != null ? 206 : 200)} {Reason(part != null ? 206 : 200)}\r\n");
        sb.Append($"Content-Type: {type}\r\nContent-Length: {count}\r\nAccept-Ranges: bytes\r\n");
        if (part != null) sb.Append($"Content-Range: bytes {from}-{to}/{len}\r\n");
        if (disposition != null) sb.Append($"Content-Disposition: {disposition}\r\n");
        sb.Append(cache ? "Cache-Control: max-age=86400\r\n" : "Cache-Control: no-store\r\n");
        sb.Append("X-Content-Type-Options: nosniff\r\nConnection: close\r\n\r\n");
        await s.WriteAsync(Encoding.ASCII.GetBytes(sb.ToString()));
        if (head || count == 0) return;
        f.Seek(from, SeekOrigin.Begin);
        var buf = new byte[1 << 16];
        long left = count;
        while (left > 0)
        {
            int n = await f.ReadAsync(buf.AsMemory(0, (int)Math.Min(buf.Length, left)));
            if (n <= 0) break;
            await s.WriteAsync(buf.AsMemory(0, n));
            left -= n;
        }
    }
}
