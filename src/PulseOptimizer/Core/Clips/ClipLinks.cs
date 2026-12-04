using System.Net.Http;
using System.Net.Http.Headers;
using System.Text.Json;

namespace Pulse.Core.Clips;

/// <summary>A clip shared as a link.</summary>
public sealed class SharedLink
{
    public string Id { get; set; } = "";
    /// <summary>The link that was copied: the clip's page, which Discord shows as a player.</summary>
    public string Url { get; set; } = "";
    /// <summary>Lets this PC take the clip down before it expires.</summary>
    public string Token { get; set; } = "";
    public DateTime Expires { get; set; } = DateTime.MaxValue;
    /// <summary>Which part of the clip was shared (seconds; 0/0 = all of it), so sharing it again reuses the link.</summary>
    public double From { get; set; }
    public double To { get; set; }
    public bool Expired => DateTime.UtcNow >= Expires;
    /// <summary>Uploaded ahead by "Have links ready" and not copied yet: taken down if it isn't shared within 3 hours.</summary>
    public bool Unshared { get; set; }
    public DateTime MadeUtc { get; set; }
}

/// <summary>
/// Share a clip as a link anyone can watch, right inside Discord, through Pulse's clip server (server/clip-links: a
/// Cloudflare Worker on the free plan, each clip stored in its own Durable Object). The clip is uploaded in parts with progress, each part sent again if the
/// connection drops. Links last 7 days. The server runs on Cloudflare's free plan, which can't be billed: when its 4 GB of space is
/// full it says so, and sharing works again as older clips expire.
/// (Before this, links went to Catbox, a free public host, which kept only part of large clips for some connections.)
/// </summary>
public static class ClipLinks
{
    /// <summary>Pulse's clip server.</summary>
    public static string Server => (TestServer ?? AppInfo.ClipLinks).TrimEnd('/');
    /// <summary>Tests point this at a local stand-in for the clip server.</summary>
    internal static string TestServer;
    /// <summary>The server takes clips up to 200 MB; link copies are made to fit a little under that.</summary>
    public const long MaxBytes = 190_000_000;
    /// <summary>Parts uploaded at the same time.</summary>
    const int Parallel = 4;

    static readonly HttpClient Http = new() { Timeout = TimeSpan.FromMinutes(15) };
    static ClipLinks() => Http.DefaultRequestHeaders.UserAgent.ParseAdd($"Pulse/{Ffmpeg.AppVersion}");

    record Started(string id, string token, long partSize, string url, DateTime expires);
    record Part(int partNumber, string etag);

    /// <summary>Uploads <paramref name="file"/> (an H.264 MP4) and returns its link. <paramref name="progress"/> goes 0 → 1.</summary>
    public static async Task<SharedLink> Share(string file, string thumbnail, string title, string game, int width, int height, double seconds,
        IProgress<double> progress = null, CancellationToken ct = default, Action<string> linkReady = null, string author = null)
    {
        long size = new FileInfo(file).Length;
        if (size > MaxBytes) throw new InvalidOperationException("This clip is too long to share as a link. Trim it to a few minutes and try again.");

        var start = await Send<Started>(HttpMethod.Post, "/api/clips", null, Json(new { size, title, game, width, height, seconds, author = author ?? "" }), ct);
        // The picture goes first (it's small), so a link pasted while the video uploads already shows it.
        if (thumbnail != null && File.Exists(thumbnail) && new FileInfo(thumbnail).Length < 1_500_000)
            try { await Send<JsonElement>(HttpMethod.Put, $"/api/clips/{start.id}/thumb", start.token, new ByteArrayContent(await File.ReadAllBytesAsync(thumbnail, ct)), ct); } catch (OperationCanceledException) { throw; } catch { }
        // The link works from now on (its page shows the upload, then the player), like Medal's: hand it out right away.
        try { linkReady?.Invoke(start.url); } catch { }
        // Three parts go up at once: one connection rarely fills an upload line (each part waits for the server's answer
        // before the next starts), and the server stores parts in any order.
        int count = (int)((size + start.partSize - 1) / start.partSize);
        var parts = new Part[count];
        var sentBy = new long[count];
        void Report() { long total = 0; foreach (var x in sentBy) total += x; progress?.Report(total / (double)size * 0.97); }
        try
        {
            using var gate = new SemaphoreSlim(Parallel);
            // One part failing for good (or Cancel) stops the others straight away.
            using var stop = CancellationTokenSource.CreateLinkedTokenSource(ct);
            var token = stop.Token;
            var tasks = Enumerable.Range(1, count).Select(async n =>
            {
                await gate.WaitAsync(token);
                try
                {
                    long offset = (n - 1) * start.partSize;
                    int len = (int)Math.Min(start.partSize, size - offset);
                    var buf = new byte[len];
                    await using (var f = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 20, FileOptions.Asynchronous))
                    {
                        f.Position = offset;
                        await f.ReadExactlyAsync(buf, token);
                    }
                    for (int attempt = 1; ; attempt++)
                    {
                        try
                        {
                            var content = new PartContent(buf, len, done => { Interlocked.Exchange(ref sentBy[n - 1], done); Report(); });
                            parts[n - 1] = await Send<Part>(HttpMethod.Put, $"/api/clips/{start.id}/parts/{n}", start.token, content, token);
                            return;
                        }
                        catch (Exception) when (attempt < 4 && !token.IsCancellationRequested)
                        {
                            Interlocked.Exchange(ref sentBy[n - 1], 0);
                            await Task.Delay(TimeSpan.FromSeconds(2 * attempt), token); // a dropped connection: send this part again
                        }
                    }
                }
                catch { stop.Cancel(); throw; }
                finally { gate.Release(); }
            }).ToList();
            try { await Task.WhenAll(tasks); }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested)
            {
                // Cancelled because a part failed: report that part's error, not the cancel.
                throw tasks.Select(t => t.Exception?.InnerException).FirstOrDefault(x => x is not null and not OperationCanceledException) ?? new InvalidOperationException("The upload didn't finish. Check your connection and try again.");
            }
            await Send<JsonElement>(HttpMethod.Post, $"/api/clips/{start.id}/complete", start.token, Json(new { parts = parts.ToList() }), ct);
        }
        catch
        {
            // Don't leave half an upload behind (it would count against the space).
            try { await Send<JsonElement>(HttpMethod.Delete, $"/api/clips/{start.id}", start.token, null, default); } catch { }
            throw;
        }

        progress?.Report(1);
        return new SharedLink { Id = start.id, Url = start.url, Token = start.token, Expires = start.expires.ToUniversalTime() };
    }

    /// <summary>Takes a shared clip down now (instead of waiting for it to expire).</summary>
    public static async Task Delete(SharedLink link)
    {
        if (link == null || string.IsNullOrEmpty(link.Token)) return;
        await Send<JsonElement>(HttpMethod.Delete, $"/api/clips/{link.Id}", link.Token, null, default);
    }

    static StringContent Json(object o) => new(JsonSerializer.Serialize(o), System.Text.Encoding.UTF8, "application/json");

    static async Task<T> Send<T>(HttpMethod method, string path, string token, HttpContent content, CancellationToken ct)
    {
        using var req = new HttpRequestMessage(method, Server + path) { Content = content };
        if (token != null) req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        using var res = await Http.SendAsync(req, ct);
        var body = await res.Content.ReadAsStringAsync(ct);
        if (!res.IsSuccessStatusCode)
        {
            string why = null;
            try { why = JsonDocument.Parse(body).RootElement.GetProperty("error").GetString(); } catch { }
            throw new InvalidOperationException(why ?? "The clip server didn't accept the upload. Try again in a minute.");
        }
        return JsonSerializer.Deserialize<T>(body, new JsonSerializerOptions { PropertyNameCaseInsensitive = true })!;
    }

    /// <summary>A part of the file, sent in small pieces so the progress bar moves smoothly.</summary>
    sealed class PartContent : HttpContent
    {
        readonly byte[] _buf;
        readonly int _len;
        readonly Action<long> _report;
        public PartContent(byte[] buf, int len, Action<long> report)
        {
            _buf = buf; _len = len; _report = report;
            Headers.ContentType = new MediaTypeHeaderValue("application/octet-stream");
            Headers.ContentLength = len;
        }
        protected override async Task SerializeToStreamAsync(Stream stream, System.Net.TransportContext context)
        {
            const int chunk = 256 * 1024;
            for (int i = 0; i < _len; i += chunk)
            {
                int n = Math.Min(chunk, _len - i);
                await stream.WriteAsync(_buf.AsMemory(i, n));
                _report(i + n);
            }
        }
        protected override bool TryComputeLength(out long length) { length = _len; return true; }
    }
}
