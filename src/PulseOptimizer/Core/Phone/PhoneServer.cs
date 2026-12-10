using System.Globalization;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Pulse.Core.Clips;

namespace Pulse.Core.Phone;

/// <summary>What the phone companion needs from the rest of Vanta.</summary>
public interface IPhoneHost
{
    /// <summary>Your clips, newest first.</summary>
    List<ClipFile> Clips();
    /// <summary>A clip's picture (a JPEG path), or null.</summary>
    string Thumbnail(ClipFile clip);
    /// <summary>What Clips is doing, for the phone's top bar.</summary>
    object Status();
    /// <summary>Saves the instant replay. Returns the clip's path, or null.</summary>
    Task<string> SaveClip();
    /// <summary>Saves a screenshot. Returns its path, or null.</summary>
    Task<string> SaveScreenshot();
    /// <summary>A share link for a clip (uploads it if needed).</summary>
    Task<string> Link(string clip);
    /// <summary>Vanta's icon (PNG), for the phone's home screen.</summary>
    byte[] Icon { get; }
}

/// <summary>
/// The phone companion: a tiny web server on your own network. Your phone opens Vanta's page (by scanning the
/// pairing code), sees your clips, plays and downloads them, makes share links, and has a big Save button for the
/// instant replay (handy with a controller in your hands). Nothing goes through the internet: it answers only devices
/// on your own network, and only ones that have the pairing key. A plain TCP listener (not HttpListener), so it needs
/// no administrator rights.
/// </summary>
public sealed class PhoneServer : IDisposable
{
    readonly IPhoneHost _host;
    readonly string _key;
    TcpListener _listener;
    readonly CancellationTokenSource _stop = new();

    public int Port { get; private set; }
    public bool Running => _listener != null && !_stop.IsCancellationRequested;

    public PhoneServer(IPhoneHost host, string key)
    {
        _host = host;
        _key = key ?? "";
    }

    /// <summary>A new pairing key: 16 random bytes, as 22 URL-safe letters.</summary>
    public static string NewKey() => Convert.ToBase64String(RandomNumberGenerator.GetBytes(16)).TrimEnd('=').Replace('+', '-').Replace('/', '_');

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

    internal static bool KeyMatches(string given, string key) =>
        !string.IsNullOrEmpty(key) && given != null
        && CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(given), Encoding.UTF8.GetBytes(key));

    /// <summary>This PC's address on the home network (the one with a gateway, wired first), or null.</summary>
    public static IPAddress LanAddress()
    {
        try
        {
            return NetworkInterface.GetAllNetworkInterfaces()
                .Where(n => n.OperationalStatus == OperationalStatus.Up && n.NetworkInterfaceType is not (NetworkInterfaceType.Loopback or NetworkInterfaceType.Tunnel))
                .Where(n => !n.Description.Contains("virtual", StringComparison.OrdinalIgnoreCase) && !n.Description.Contains("vpn", StringComparison.OrdinalIgnoreCase)
                            && !n.Name.Contains("vEthernet", StringComparison.OrdinalIgnoreCase))
                .Select(n => (n, p: n.GetIPProperties()))
                .Where(x => x.p.GatewayAddresses.Any(g => g.Address.AddressFamily == AddressFamily.InterNetwork && !g.Address.Equals(IPAddress.Any)))
                .OrderBy(x => x.n.NetworkInterfaceType == NetworkInterfaceType.Ethernet ? 0 : 1)
                .SelectMany(x => x.p.UnicastAddresses.Select(u => u.Address))
                .FirstOrDefault(a => a.AddressFamily == AddressFamily.InterNetwork && IsLocal(a) && !IPAddress.IsLoopback(a));
        }
        catch { return null; }
    }

    /// <summary>The link the pairing code holds. The key is after the # so it never travels in a request line.</summary>
    public static string PairUrl(IPAddress ip, int port, string key) => $"http://{ip}:{port}/#k={key}";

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
                var head = await ReadHead(stream, timeout.Token);
                if (head == null) return;
                var req = Parse(head);
                if (req == null) { await Send(stream, 400, "text/plain", "Bad request"u8.ToArray()); return; }
                await Route(stream, req);
                await stream.FlushAsync();
                client.Client.Shutdown(SocketShutdown.Send);   // the whole answer goes out before the connection closes
            }
            catch { }
        }
    }

    static async Task<string> ReadHead(NetworkStream s, CancellationToken ct)
    {
        var buf = new byte[16384];
        int n = 0;
        while (n < buf.Length)
        {
            int r = await s.ReadAsync(buf.AsMemory(n), ct);
            if (r <= 0) return null;
            n += r;
            int end = IndexOf(buf, n, "\r\n\r\n"u8);
            if (end >= 0) return Encoding.ASCII.GetString(buf, 0, end);   // bodies aren't used: every POST here carries none
        }
        return null;
    }

    static int IndexOf(byte[] buf, int n, ReadOnlySpan<byte> pat) => buf.AsSpan(0, n).IndexOf(pat);

    static readonly JsonSerializerOptions Json = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase };

    async Task Route(NetworkStream s, Request r)
    {
        if (r.Path is "/" or "/index.html") { await Send(s, 200, "text/html; charset=utf-8", Encoding.UTF8.GetBytes(PhonePage.Html)); return; }
        if (r.Path == "/manifest.json") { await Send(s, 200, "application/manifest+json", Encoding.UTF8.GetBytes(PhonePage.Manifest)); return; }
        if (r.Path == "/icon.png") { await Send(s, _host.Icon != null ? 200 : 404, "image/png", _host.Icon ?? Array.Empty<byte>(), cache: true); return; }

        string given = r.Headers.TryGetValue("X-Vanta-Key", out var hk) ? hk : r.Query.TryGetValue("k", out var qk) ? qk : null;
        if (!KeyMatches(given, _key)) { await SendJson(s, 401, new { error = "pair" }); return; }

        switch (r.Method, r.Path)
        {
            case ("GET", "/api/status"):
                await SendJson(s, 200, _host.Status());
                return;
            case ("GET", "/api/clips"):
            {
                var list = _host.Clips().Take(300).Select(c => new
                {
                    id = IdOf(c.Path), title = c.Heading, game = c.Game, seconds = Math.Round(c.Seconds, 1), size = c.Size,
                    made = c.Created.ToUniversalTime().ToString("o", CultureInfo.InvariantCulture), fav = c.Favorite, saved = c.Saved,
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
                var path = await _host.SaveClip();
                await SendJson(s, path != null ? 200 : 409, new { ok = path != null, id = path != null ? IdOf(path) : null });
                return;
            }
            case ("POST", "/api/shot"):
            {
                var path = await _host.SaveScreenshot();
                await SendJson(s, path != null ? 200 : 409, new { ok = path != null });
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
        }
        await Send(s, 404, "text/plain", "Not found"u8.ToArray());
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
        200 => "OK", 206 => "Partial Content", 400 => "Bad Request", 401 => "Unauthorized", 404 => "Not Found",
        409 => "Conflict", 416 => "Range Not Satisfiable", 500 => "Internal Server Error", _ => "OK",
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
