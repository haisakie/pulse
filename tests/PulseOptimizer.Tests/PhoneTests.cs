using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Pulse.Core.Clips;
using Pulse.Core.Phone;
using Xunit;

namespace PulseOptimizer.Tests;

/// <summary>The phone companion: the pairing code, who may connect, and the little web server end to end.</summary>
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
        Assert.Equal(4, QrCode.VersionFor("http://192.168.1.23:8787/#k=" + PhoneServer.NewKey()));
        Assert.Equal(0, QrCode.VersionFor(new string('x', 400)));
        Assert.Throws<ArgumentException>(() => QrCode.Encode(new string('x', 400)));
        // The three finder patterns are where a scanner looks for them.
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
    }

    [Fact]
    public void Keys()
    {
        var k = PhoneServer.NewKey();
        Assert.Equal(22, k.Length);
        Assert.Matches("^[A-Za-z0-9_-]+$", k);
        Assert.NotEqual(k, PhoneServer.NewKey());
        Assert.True(PhoneServer.KeyMatches(k, k));
        Assert.False(PhoneServer.KeyMatches(k + "x", k));
        Assert.False(PhoneServer.KeyMatches(null, k));
        Assert.False(PhoneServer.KeyMatches("", ""));        // no key set: nobody gets in
        Assert.Equal("http://192.168.1.5:8787/#k=abc", PhoneServer.PairUrl(IPAddress.Parse("192.168.1.5"), 8787, "abc"));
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

    // ───────── End to end ─────────

    sealed class FakeHost : IPhoneHost
    {
        public string Clip;
        public int Saves;
        public List<ClipFile> Clips() => new() { new ClipFile { Path = Clip, Created = new DateTime(2026, 12, 7, 20, 14, 32), Size = new FileInfo(Clip).Length, Seconds = 12.3 } };
        public string Thumbnail(ClipFile clip) => null;
        public object Status() => new { text = "Recording PlayStation 5", recording = true };
        public Task<string> SaveClip() { Saves++; return Task.FromResult(Clip); }
        public Task<string> SaveScreenshot() => Task.FromResult<string>(null);
        public Task<string> Link(string clip) => Task.FromResult("https://example.test/c/1");
        public byte[] Icon => new byte[] { 0x89, 0x50, 0x4E, 0x47 };
    }

    [Fact]
    public async Task Server_EndToEnd()
    {
        var dir = Path.Combine(Path.GetTempPath(), "vanta-phone-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        var clip = Path.Combine(dir, "PlayStation 5 2026-12-07 20-14-32.mp4");
        var bytes = Enumerable.Range(0, 1000).Select(i => (byte)i).ToArray();
        File.WriteAllBytes(clip, bytes);
        var host = new FakeHost { Clip = clip };
        var key = PhoneServer.NewKey();
        using var server = new PhoneServer(host, key);
        int port = server.Start(48787, loopbackOnly: true);
        using var http = new HttpClient { BaseAddress = new Uri($"http://127.0.0.1:{port}") };
        try
        {
            // The page itself needs no key (it reads it from the pairing link).
            var page = await http.GetAsync("/");
            Assert.Equal(HttpStatusCode.OK, page.StatusCode);
            Assert.Contains("Save clip", await page.Content.ReadAsStringAsync());
            Assert.Equal(HttpStatusCode.OK, (await http.GetAsync("/icon.png")).StatusCode);

            // Everything else needs it.
            Assert.Equal(HttpStatusCode.Unauthorized, (await http.GetAsync("/api/clips")).StatusCode);
            Assert.Equal(HttpStatusCode.Unauthorized, (await http.GetAsync("/api/clips?k=wrong")).StatusCode);

            var req = new HttpRequestMessage(HttpMethod.Get, "/api/clips");
            req.Headers.Add("X-Vanta-Key", key);
            var list = await http.SendAsync(req);
            Assert.Equal(HttpStatusCode.OK, list.StatusCode);
            using var doc = JsonDocument.Parse(await list.Content.ReadAsStringAsync());
            var first = doc.RootElement[0];
            Assert.Equal("PlayStation 5", first.GetProperty("game").GetString());
            Assert.Equal(12.3, first.GetProperty("seconds").GetDouble());
            var id = first.GetProperty("id").GetString();
            Assert.DoesNotContain("vanta-phone-", doc.RootElement.GetRawText());        // never the PC's folders

            // Video with a range (what phones ask for first).
            var vr = new HttpRequestMessage(HttpMethod.Get, $"/api/video?id={id}&k={key}");
            vr.Headers.Range = new System.Net.Http.Headers.RangeHeaderValue(10, 19);
            var part = await http.SendAsync(vr);
            Assert.Equal(HttpStatusCode.PartialContent, part.StatusCode);
            Assert.Equal(bytes[10..20], await part.Content.ReadAsByteArrayAsync());
            Assert.Equal("bytes 10-19/1000", part.Content.Headers.ContentRange!.ToString());
            var whole = await http.GetAsync($"/api/video?id={id}&k={key}&dl=1");
            Assert.Equal(bytes, await whole.Content.ReadAsByteArrayAsync());
            Assert.Equal("attachment", whole.Content.Headers.ContentDisposition!.DispositionType);
            Assert.Equal(HttpStatusCode.NotFound, (await http.GetAsync($"/api/video?id=nope&k={key}")).StatusCode);

            // Save from the phone.
            var save = new HttpRequestMessage(HttpMethod.Post, "/api/save");
            save.Headers.Add("X-Vanta-Key", key);
            var saved = await http.SendAsync(save);
            Assert.Equal(HttpStatusCode.OK, saved.StatusCode);
            Assert.Equal(1, host.Saves);

            var link = new HttpRequestMessage(HttpMethod.Post, $"/api/link?id={id}");
            link.Headers.Add("X-Vanta-Key", key);
            Assert.Contains("example.test", await (await http.SendAsync(link)).Content.ReadAsStringAsync());
        }
        finally
        {
            server.Dispose();
            try { Directory.Delete(dir, true); } catch { }
        }
    }
}
