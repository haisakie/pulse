using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Pulse.Core.Clips;
using Pulse.Core.Phone;
using Xunit;

namespace PulseOptimizer.Tests;

/// <summary>The phone companion: the pairing code, pairing, who may connect, the firewall rule, and the server end to end.</summary>
public class PhoneTests
{
    // ───────── QR code ─────────

    static string Sha(string s) => Convert.ToHexString(SHA256.HashData(Encoding.ASCII.GetBytes(s))).ToLowerInvariant();

    [Fact]
    public void QrCode_MatchesTheCheckedReference()
    {
        // The same text through an independent encoder whose output a real QR decoder (OpenCV) read back correctly.
        var link = QrCode.Encode("http://192.168.1.23:8787/#k=Ab3dEf9hIjKlMnOpQrSt12");
        Assert.Equal(33, link.GetLength(0));      // version 4
        Assert.Equal("c6ee992c1d0a450aba2ed1fb3e47ebbca91dd84f7cf91145d922260f2f97d5cd", Sha(QrCode.Bits(link)));
        var big = QrCode.Encode(new string('a', 150));
        Assert.Equal(49, big.GetLength(0));       // version 8: several blocks and the version information
        Assert.Equal("5e73da45c7806f7d6feff560c3852ce0a808d66e68c0717af0616cd57b126069", Sha(QrCode.Bits(big)));
    }

    [Fact]
    public void QrCode_Sizes()
    {
        Assert.Equal(1, QrCode.VersionFor("hello"));
        Assert.Equal(3, QrCode.VersionFor("http://192.168.100.200:8796/#p=K7QM2XPA"));   // a pairing link: small and easy to scan
        Assert.Equal(0, QrCode.VersionFor(new string('x', 400)));
        Assert.Throws<ArgumentException>(() => QrCode.Encode(new string('x', 400)));
        var m = QrCode.Encode("hello");
        foreach (var (x, y) in new[] { (0, 0), (14, 0), (0, 14) })
        {
            Assert.True(m[y, x]); Assert.True(m[y + 6, x + 6]); Assert.True(m[y + 3, x + 3]); Assert.False(m[y + 1, x + 1]);
        }
    }

    // ───────── Who may connect ─────────

    [Fact]
    public void OnlyThisNetwork()
    {
        foreach (var ok in new[] { "127.0.0.1", "192.168.1.40", "10.0.0.7", "172.20.3.4", "169.254.9.9", "::1", "fe80::1", "fd12::5", "::ffff:192.168.0.2" })
            Assert.True(PhoneServer.IsLocal(IPAddress.Parse(ok)), ok);
        foreach (var no in new[] { "8.8.8.8", "172.32.0.1", "100.64.1.1", "2606:4700::1111", "::ffff:1.1.1.1" })
            Assert.False(PhoneServer.IsLocal(IPAddress.Parse(no)), no);
        Assert.True(PhoneServer.Virtual("vEthernet (WSL)"));
        Assert.True(PhoneServer.Virtual("Hyper-V Virtual Ethernet Adapter"));
        Assert.True(PhoneServer.Virtual("Tailscale Tunnel"));
        Assert.False(PhoneServer.Virtual("Intel(R) Wi-Fi 6E AX211 160MHz"));
        Assert.False(PhoneServer.Virtual("Realtek PCIe 2.5GbE Family Controller"));
    }

    [Fact]
    public void ParsesRequestsAndRanges()
    {
        var r = PhoneServer.Parse("GET /api/thumb?id=ab12&k=x%2By HTTP/1.1\r\nHost: pc\r\nRange: bytes=0-1");
        Assert.Equal("GET", r.Method);
        Assert.Equal("/api/thumb", r.Path);
        Assert.Equal("ab12", r.Query["id"]);
        Assert.Equal("x+y", r.Query["k"]);
        Assert.Equal("bytes=0-1", r.Headers["range"]);
        Assert.Null(PhoneServer.Parse("hello there"));

        Assert.Equal((0L, 1L), PhoneServer.ParseRange("bytes=0-1", 100));
        Assert.Equal((50L, 99L), PhoneServer.ParseRange("bytes=50-", 100));
        Assert.Equal((90L, 99L), PhoneServer.ParseRange("bytes=-10", 100));
        Assert.Equal((10L, 99L), PhoneServer.ParseRange("bytes=10-5000", 100));
        Assert.Null(PhoneServer.ParseRange("bytes=100-", 100));
        Assert.Null(PhoneServer.ParseRange(null, 100));
        Assert.Null(PhoneServer.ParseRange("items=1-2", 100));
        Assert.Equal(PhoneServer.IdOf(@"C:\Clips\A.mp4"), PhoneServer.IdOf(@"c:\clips\a.mp4"));
        Assert.Equal(16, PhoneServer.IdOf("x").Length);
    }

    [Fact]
    public void PhoneNames()
    {
        Assert.Equal("iPhone", PhoneServer.NameFrom("Mozilla/5.0 (iPhone; CPU iPhone OS 18_1 like Mac OS X) AppleWebKit/605.1.15"));
        Assert.Equal("iPad", PhoneServer.NameFrom("Mozilla/5.0 (iPad; CPU OS 17_0 like Mac OS X)"));
        Assert.Equal("Pixel 8", PhoneServer.NameFrom("Mozilla/5.0 (Linux; Android 14; Pixel 8) AppleWebKit/537.36 Chrome/120 Mobile"));
        Assert.Equal("SM-S918B", PhoneServer.NameFrom("Mozilla/5.0 (Linux; Android 13; SM-S918B Build/TP1A.220624.014) AppleWebKit/537.36"));
        Assert.Equal("Android phone", PhoneServer.NameFrom("Mozilla/5.0 (Linux; Android 10; K) AppleWebKit/537.36 Chrome/131 Mobile"));
        Assert.Equal("Phone", PhoneServer.NameFrom(null));
    }

    [Fact]
    public void ReplayLengths()
    {
        Assert.Equal(new[] { 15, 30, 60 }, PhoneLengths.For(60));
        Assert.Equal(new[] { 30, 60, 120, 180 }, PhoneLengths.For(180));
        Assert.Equal(new[] { 60, 120, 300, 600 }, PhoneLengths.For(600));
        Assert.Equal(new[] { 15, 20 }, PhoneLengths.For(20));
    }

    // ───────── Firewall ─────────

    [Fact]
    public void FirewallRule_IsNarrow()
    {
        var a = PhoneFirewall.AddArgs(@"C:\Program Files\Vanta\Vanta.exe", 8787, 8796);
        Assert.Contains("dir=in action=allow protocol=TCP localport=8787-8796", a);
        Assert.Contains("remoteip=localsubnet", a);          // only the home network
        Assert.Contains("profile=private,domain", a);        // never on public Wi-Fi
        Assert.Contains("program=\"C:\\Program Files\\Vanta\\Vanta.exe\"", a);
        Assert.Contains("name=\"Vanta phone companion\"", a);
        Assert.Equal("advfirewall firewall delete rule name=\"Vanta phone companion\"", PhoneFirewall.DeleteArgs());
        Assert.True(PhoneFirewall.SameExe(@"C:\Program Files\Vanta\vanta.EXE", @"C:\Program Files\Vanta\Vanta.exe"));
        Assert.False(PhoneFirewall.SameExe(@"C:\Other\Vanta.exe", @"C:\Program Files\Vanta\Vanta.exe"));
        Assert.True(new PhoneFirewall.State(true, true, false, false, false).Open);
        Assert.False(new PhoneFirewall.State(true, true, true, false, false).Open);     // a block rule wins
        Assert.False(new PhoneFirewall.State(true, true, false, true, false).Open);     // public network
        Assert.True(new PhoneFirewall.State(true, false, false, false, true).Open);     // firewall off
    }

    /// <summary>On a real Windows PC with admin rights (the CI runner): add the rule, see it, remove it.</summary>
    [Fact]
    public void FirewallRule_OnARealPC()
    {
        if (Environment.GetEnvironmentVariable("PULSE_TASK_TEST") != "1" || !OperatingSystem.IsWindows()) return;
        var exe = Path.Combine(Path.GetTempPath(), "vanta-fw-test", "Vanta.exe");
        Assert.True(PhoneFirewall.Check(exe).Known);
        try
        {
            Assert.True(PhoneFirewall.AllowIn(exe, 48787, 48796));
            var st = PhoneFirewall.Check(exe);
            Assert.True(st.Allowed || st.FirewallOff || st.PublicNetwork, $"allowed {st.Allowed}, off {st.FirewallOff}, public {st.PublicNetwork}");
            Assert.Equal(0, PhoneFirewall.RemoveBlocks(exe));
        }
        finally { PhoneFirewall.Remove(); }
        Assert.False(PhoneFirewall.Check(exe).Allowed);
    }

    // ───────── Pairing ─────────

    sealed class FakeHost : IPhoneHost
    {
        public string Clip;
        public int Saves, LastSeconds = -1, Marks;
        public bool Session;
        public readonly List<PhoneDevice> Phones = new();
        public readonly Dictionary<string, string> Names = new();
        public readonly HashSet<string> Favs = new();
        public List<ClipFile> Clips() => new() { new ClipFile { Path = Clip, Created = new DateTime(2026, 12, 7, 20, 14, 32), Size = new FileInfo(Clip).Length, Seconds = 12.3, Favorite = Favs.Contains(Clip) } };
        public string Thumbnail(ClipFile clip) => null;
        public object Status() => new { text = "Recording VALORANT", recording = true, lengths = PhoneLengths.For(60), session = Session };
        public Task<string> SaveClip(int seconds) { Saves++; LastSeconds = seconds; return Task.FromResult(Clip); }
        public Task<string> SaveScreenshot() => Task.FromResult<string>(null);
        public bool Bookmark() { Marks++; return true; }
        public Task<bool?> ToggleRecording() { Session = !Session; return Task.FromResult<bool?>(Session); }
        public void SetFavorite(ClipFile clip, bool on) { if (on) Favs.Add(clip.Path); else Favs.Remove(clip.Path); }
        public void Rename(ClipFile clip, string name) => Names[clip.Path] = name;
        public Task<string> Link(string clip) => Task.FromResult("https://example.test/c/1");
        public byte[] Icon => new byte[] { 0x89, 0x50, 0x4E, 0x47 };
        public IReadOnlyList<PhoneDevice> Devices() => Phones.ToList();
        public void Paired(PhoneDevice device) => Phones.Add(device);
        public void Seen(PhoneDevice device) { }
        public void Forget(PhoneDevice device) => Phones.RemoveAll(p => p.Id == device.Id);
        public readonly List<(string Name, string Game, DateTime Created, byte[] Bytes)> Imports = new();
        public Task<string> Import(string file, string originalName, string game, DateTime created)
        {
            Imports.Add((originalName, game, created, File.ReadAllBytes(file)));
            return Task.FromResult(Path.Combine(Path.GetDirectoryName(Clip)!, game + " import.mp4"));
        }
    }

    [Fact]
    public void Pairing_OneCodeOnePhone()
    {
        var host = new FakeHost();
        var now = new DateTime(2026, 12, 9, 12, 0, 0, DateTimeKind.Utc);
        using var server = new PhoneServer(host) { Clock = () => now };
        var code = server.NewCode();
        Assert.Matches("^[A-HJ-NP-Z2-9]{4}-[A-HJ-NP-Z2-9]{4}$", code);

        Assert.Null(server.Pair("WRON-GCOD", "iPhone"));
        var key = server.Pair(code.ToLowerInvariant().Replace("-", " "), "iPhone");   // typed loosely still works
        Assert.NotNull(key);
        Assert.Equal(43, key.Length);
        var phone = Assert.Single(host.Phones);
        Assert.Equal("iPhone", phone.Name);
        Assert.NotEqual(key, phone.KeyHash);                    // only a hash is kept
        Assert.Same(phone, server.DeviceFor(key));
        Assert.Null(server.DeviceFor(key + "x"));
        Assert.Null(server.DeviceFor(null));

        // Each code pairs one phone; a new code shows after.
        Assert.Null(server.Pair(code, "Second"));
        Assert.NotEqual(code, server.Code);

        // Codes run out after 10 minutes.
        var fresh = server.Code;
        now = now.AddMinutes(11);
        Assert.Null(server.Pair(fresh, "Late"));
        Assert.NotEqual(fresh, server.CurrentCode());

        // Ten tries a minute from one address, then a wait.
        for (int i = 0; i < 10; i++) Assert.False(server.TooManyTries("192.168.1.9"));
        Assert.True(server.TooManyTries("192.168.1.9"));
        Assert.False(server.TooManyTries("192.168.1.10"));
        now = now.AddMinutes(2);
        Assert.False(server.TooManyTries("192.168.1.9"));
    }

    [Fact]
    public void ImportTypes()
    {
        Assert.Equal("video", PhoneServer.KindOf("clip.MOV"));
        Assert.Equal("video", PhoneServer.KindOf("PS5 clip.mp4"));
        Assert.Equal("image", PhoneServer.KindOf("IMG_0042.HEIC"));
        Assert.Equal("image", PhoneServer.KindOf("shot.jpeg"));
        Assert.Null(PhoneServer.KindOf("notes.txt"));
        Assert.Null(PhoneServer.KindOf("run.exe"));
        Assert.Null(PhoneServer.KindOf(null));
        var now = new DateTime(2026, 12, 9, 22, 0, 0);
        var t = new DateTimeOffset(2026, 12, 8, 18, 30, 0, TimeSpan.Zero);
        Assert.Equal(t.LocalDateTime, PhoneServer.CreatedFrom(t.ToUnixTimeMilliseconds().ToString(), now));
        Assert.Equal(now, PhoneServer.CreatedFrom("", now));
        Assert.Equal(now, PhoneServer.CreatedFrom("12", now));                 // 1970: nonsense
        Assert.Equal(now, PhoneServer.CreatedFrom("99999999999999", now));     // far future
    }

    [Fact]
    public void PairLinks()
    {
        Assert.Equal("http://192.168.1.5:8787/#p=K7QM2XPA", PhoneServer.PairUrl(IPAddress.Parse("192.168.1.5"), 8787, "K7QM-2XPA"));
        Assert.Equal("K7QM2XPA", PhoneServer.Normalize(" k7qm-2xpa "));
    }

    // ───────── End to end ─────────

    static HttpRequestMessage Req(HttpMethod m, string path, string key)
    {
        var r = new HttpRequestMessage(m, path);
        if (key != null) r.Headers.Add("X-Vanta-Key", key);
        return r;
    }

    [Fact]
    public async Task Server_EndToEnd()
    {
        var dir = Path.Combine(Path.GetTempPath(), "vanta-phone-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        var clip = Path.Combine(dir, "VALORANT 2026-12-07 20-14-32.mp4");
        var bytes = Enumerable.Range(0, 1000).Select(i => (byte)i).ToArray();
        File.WriteAllBytes(clip, bytes);
        var host = new FakeHost { Clip = clip };
        using var server = new PhoneServer(host);
        int port = server.Start(48787, loopbackOnly: true);
        using var http = new HttpClient { BaseAddress = new Uri($"http://127.0.0.1:{port}"), Timeout = TimeSpan.FromSeconds(20) };
        try
        {
            // The page itself needs no key.
            var page = await http.GetAsync("/");
            Assert.Equal(HttpStatusCode.OK, page.StatusCode);
            Assert.Contains("Pair this phone", await page.Content.ReadAsStringAsync());
            Assert.Equal(HttpStatusCode.OK, (await http.GetAsync("/icon.png")).StatusCode);

            // Nothing else without pairing.
            Assert.Equal(HttpStatusCode.Unauthorized, (await http.GetAsync("/api/clips")).StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden, (await http.SendAsync(Req(HttpMethod.Post, "/api/pair?code=AAAA-AAAA", null))).StatusCode);

            // Pair with the code (the phone's name comes from its browser).
            var pairReq = Req(HttpMethod.Post, "/api/pair?code=" + server.Code, null);
            pairReq.Headers.UserAgent.ParseAdd("Mozilla/5.0 (Linux; Android 14; Pixel 8) AppleWebKit/537.36");
            var paired = await http.SendAsync(pairReq);
            Assert.Equal(HttpStatusCode.OK, paired.StatusCode);
            using var pj = JsonDocument.Parse(await paired.Content.ReadAsStringAsync());
            var key = pj.RootElement.GetProperty("key").GetString();
            Assert.Equal("Pixel 8", Assert.Single(host.Phones).Name);

            var list = await http.SendAsync(Req(HttpMethod.Get, "/api/clips", key));
            Assert.Equal(HttpStatusCode.OK, list.StatusCode);
            using var doc = JsonDocument.Parse(await list.Content.ReadAsStringAsync());
            var first = doc.RootElement[0];
            Assert.Equal("VALORANT", first.GetProperty("game").GetString());
            var id = first.GetProperty("id").GetString();
            Assert.DoesNotContain("vanta-phone-", doc.RootElement.GetRawText());   // never the PC's folders

            // Video with a range (what phones ask for first), and the whole file as a download.
            var vr = new HttpRequestMessage(HttpMethod.Get, $"/api/video?id={id}&k={key}");
            vr.Headers.Range = new System.Net.Http.Headers.RangeHeaderValue(10, 19);
            var part = await http.SendAsync(vr);
            Assert.Equal(HttpStatusCode.PartialContent, part.StatusCode);
            Assert.Equal(bytes[10..20], await part.Content.ReadAsByteArrayAsync());
            Assert.Equal("bytes 10-19/1000", part.Content.Headers.ContentRange!.ToString());
            var whole = await http.GetAsync($"/api/video?id={id}&k={key}&dl=1");
            Assert.Equal(bytes, await whole.Content.ReadAsByteArrayAsync());
            Assert.Equal("attachment", whole.Content.Headers.ContentDisposition!.DispositionType);

            // The remote.
            Assert.Equal(HttpStatusCode.OK, (await http.SendAsync(Req(HttpMethod.Post, "/api/save?s=30", key))).StatusCode);
            Assert.Equal((1, 30), (host.Saves, host.LastSeconds));
            await http.SendAsync(Req(HttpMethod.Post, "/api/save", key));
            Assert.Equal(0, host.LastSeconds);                      // the usual length
            await http.SendAsync(Req(HttpMethod.Post, "/api/mark", key));
            Assert.Equal(1, host.Marks);
            Assert.Contains("\"recording\":true", await (await http.SendAsync(Req(HttpMethod.Post, "/api/record", key))).Content.ReadAsStringAsync());

            // Star and rename.
            await http.SendAsync(Req(HttpMethod.Post, $"/api/fav?id={id}&on=1", key));
            Assert.Contains(clip, host.Favs);
            await http.SendAsync(Req(HttpMethod.Post, $"/api/rename?id={id}&name=Clutch%20on%20B", key));
            Assert.Equal("Clutch on B", host.Names[clip]);
            Assert.Contains("example.test", await (await http.SendAsync(Req(HttpMethod.Post, $"/api/link?id={id}", key))).Content.ReadAsStringAsync());

            // Live events: the first one is the status; a saved clip is pushed the moment it happens.
            var events = await http.GetAsync($"/api/events?k={key}", HttpCompletionOption.ResponseHeadersRead);
            Assert.Equal("text/event-stream", events.Content.Headers.ContentType!.MediaType);
            using var reader = new StreamReader(await events.Content.ReadAsStreamAsync());
            Assert.Equal("retry: 3000", await reader.ReadLineAsync());
            Assert.Equal("event: status", await reader.ReadLineAsync());
            Assert.Contains("Recording VALORANT", await reader.ReadLineAsync());
            for (int i = 0; i < 50 && server.Connected == 0; i++) await Task.Delay(20);
            Assert.Equal(1, server.Connected);
            server.Notify("clips");
            await reader.ReadLineAsync();                            // the blank line after the first event
            Assert.Equal("event: clips", await reader.ReadLineAsync());

            // A console capture sent from the phone: the whole body arrives, with its name, console and date.
            var video = Enumerable.Range(0, 3_000_000).Select(i => (byte)(i * 7)).ToArray();
            var made = new DateTimeOffset(2026, 12, 8, 18, 30, 0, TimeSpan.Zero);
            var up = Req(HttpMethod.Post, $"/api/import?name=IMG_0042.MOV&game=PlayStation%205&t={made.ToUnixTimeMilliseconds()}", key);
            up.Content = new ByteArrayContent(video);
            var upr = await http.SendAsync(up);
            Assert.Equal(HttpStatusCode.OK, upr.StatusCode);
            Assert.Contains("\"kind\":\"video\"", await upr.Content.ReadAsStringAsync());
            var imp = Assert.Single(host.Imports);
            Assert.Equal(("IMG_0042.MOV", "PlayStation 5", made.LocalDateTime), (imp.Name, imp.Game, imp.Created));
            Assert.Equal(video, imp.Bytes);
            var bad = Req(HttpMethod.Post, "/api/import?name=setup.exe", key);
            bad.Content = new ByteArrayContent(new byte[] { 1, 2, 3 });
            Assert.Equal(HttpStatusCode.UnsupportedMediaType, (await http.SendAsync(bad)).StatusCode);
            var anon = Req(HttpMethod.Post, "/api/import?name=a.mp4", null);
            anon.Content = new ByteArrayContent(new byte[] { 1, 2, 3 });
            Assert.Equal(HttpStatusCode.Unauthorized, (await http.SendAsync(anon)).StatusCode);
            Assert.Single(host.Imports);

            // The phone signs itself out.
            await http.SendAsync(Req(HttpMethod.Post, "/api/forget", key));
            Assert.Empty(host.Phones);
            Assert.Equal(HttpStatusCode.Unauthorized, (await http.SendAsync(Req(HttpMethod.Get, "/api/status", key))).StatusCode);
        }
        finally
        {
            server.Dispose();
            try { Directory.Delete(dir, true); } catch { }
        }
    }
}
