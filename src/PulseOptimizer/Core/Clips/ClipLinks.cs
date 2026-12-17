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
        IProgress<double> progress = null, CancellationToken ct = default, Action<string> linkReady = null, string author = null, string source = null)
    {
        var facts = Facts(source, title);
        long size = new FileInfo(file).Length;
        if (size > MaxBytes) throw new InvalidOperationException("This clip is too long to share as a link. Trim it to a few minutes and try again.");

        var start = await Send<Started>(HttpMethod.Post, "/api/clips", null, Json(new { size, title, game, width, height, seconds, author = author ?? "", map = facts.Map, agent = facts.Agent, mode = facts.Mode, kills = facts.Kills }), ct);
        // The small copy Discord plays in the chat is made while the full one uploads (the GPU does it in seconds).
        using var embedStop = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var embed = Task.Run(() => EmbedCopy(file, size, seconds, author, title, game, embedStop.Token));
        // The card's picture, from the upload copy itself (1280 wide, the shape the clip plays at); the library
        // thumbnail is small and, for a stretched clip, still the recorded 4:3 shape.
        var picture = await EmbedPicture(file, seconds, ct);
        if (picture != null)
        {
            thumbnail = picture;
            // Branded like Medal's: name and Vanta logo in the corner, the play and the game on pills.
            try { await CardPicture.Brand(picture, author, title, game); } catch { }
        }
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
            // The embed copy goes up before the clip is marked done, so the first card Discord makes already uses it.
            var (small, sw, sh) = await embed;
            if (small != null)
                try
                {
                    await using var f = File.OpenRead(small);
                    await Send<JsonElement>(HttpMethod.Put, $"/api/clips/{start.id}/small?w={sw}&h={sh}", start.token, new StreamContent(f), ct);
                }
                catch (OperationCanceledException) { throw; }
                catch { } // Discord falls back to the full copy
            await Send<JsonElement>(HttpMethod.Post, $"/api/clips/{start.id}/complete", start.token, Json(new { parts = parts.ToList() }), ct);
        }
        catch
        {
            embedStop.Cancel();
            // Don't leave half an upload behind (it would count against the space).
            try { await Send<JsonElement>(HttpMethod.Delete, $"/api/clips/{start.id}", start.token, null, default); } catch { }
            throw;
        }

        finally
        {
            try { var (small, _, _) = await embed; if (small != null) File.Delete(small); } catch { }
            if (picture != null) try { File.Delete(picture); } catch { }
        }

        progress?.Report(1);
        return new SharedLink { Id = start.id, Url = start.url, Token = start.token, Expires = start.expires.ToUniversalTime() };
    }

    /// <summary>
    /// What the link page shows about the clip, like Medal's: the map, agent and mode of the match it was clipped in
    /// (from Vanta's match history, by when the clip was saved) and how many kills its title says ("3K", "Ace").
    /// </summary>
    internal static (string Map, string Agent, string Mode, int Kills) Facts(string clip, string title)
    {
        int kills = KillsIn(title);
        try
        {
            if (clip == null || !File.Exists(clip)) return ("", "", "", kills);
            var m = Pulse.Core.Games.MatchStore.ForTime(File.GetLastWriteTime(clip));
            if (m == null || (m.Game.Length > 0 && !ClipFile.GameOf(Path.GetFileNameWithoutExtension(clip)).Equals(m.Game, StringComparison.OrdinalIgnoreCase)))
                return ("", "", "", kills);
            return (m.Map ?? "", m.Character ?? "", m.Mode ?? "", kills);
        }
        catch { return ("", "", "", kills); }
    }

    /// <summary>"Ace" → 5, "3K" → 3, "1v3 clutch" → 0.</summary>
    internal static int KillsIn(string title)
    {
        if (string.IsNullOrEmpty(title)) return 0;
        if (System.Text.RegularExpressions.Regex.IsMatch(title, @"\bAce\b", System.Text.RegularExpressions.RegexOptions.IgnoreCase)) return 5;
        var k = System.Text.RegularExpressions.Regex.Match(title, @"\b([2-9])K\b");
        return k.Success ? int.Parse(k.Groups[1].Value) : 0;
    }

    /// <summary>The most an embed copy takes: Discord plays a video this size right in the chat.</summary>
    internal const long EmbedMaxBytes = 24L * 1024 * 1024;

    /// <summary>
    /// Video bitrate (Mb/s) for the embed copy of a clip this long, or 0 when it would look too rough (a long clip:
    /// Discord gets the full copy then). Made for short clips too: it carries the card design Discord shows.
    /// </summary>
    internal static int EmbedMbps(long uploadBytes, double seconds)
    {
        double fits = EmbedMaxBytes * 0.9 * 8 / Math.Max(seconds, 1) / 1e6 - 0.13;   // 128 kb/s of sound
        int mbps = (int)Math.Floor(Math.Min(fits, 12));
        return mbps >= 2 ? mbps : 0;
    }

    /// <summary>
    /// The video Discord plays in the chat: 1080p (1920 wide) at up to 12 Mb/s, up to 60 FPS. It was 1280 wide at
    /// 6 Mb/s on the fastest encoder setting, so every shared clip looked 720p in Discord. Long clips that only fit a
    /// low bitrate stay at 1280 wide so they're clean instead of blocky.
    /// </summary>
    static async Task<(string File, int Width, int Height)> EmbedCopy(string file, long size, double seconds, string author, string title, string game, CancellationToken ct)
    {
        string dest = null, full = null, mark = null;
        try
        {
            int mbps = EmbedMbps(size, seconds);
            if (mbps == 0) return default;
            var e = Encoders.Pick(await Encoders.Available(), "h264");
            if (e == null) return default;
            var stem = Path.Combine(Path.GetDirectoryName(file)!, Path.GetFileNameWithoutExtension(file));
            dest = stem + ".embed.mp4";
            // 1280 wide, the clip's shape, even sizes.
            var (sw, sh) = await ClipLibrary.VideoSize(file);
            int ow = mbps >= 6 && sw >= 1920 ? 1920 : Math.Min(1280, sw > 0 ? sw / 2 * 2 : 1280);
            int oh = sw > 0 && sh > 0 ? Math.Max(2, (int)Math.Round((double)ow * sh / sw / 2) * 2) : ow * 9 / 16;
            // Discord's card shows the video's first frame: the design is drawn over the first seconds, then only the
            // small mark stays (like Medal's).
            full = stem + ".full.png"; mark = stem + ".mark.png";
            bool branded = await CardPicture.Overlays(ow, oh, author, title, game, full, mark);
            string vf = $"[0:v]scale={ow}:{oh}:flags=bicubic,setsar=1[b]";
            string inputs = $"-i \"{file}\"";
            if (branded)
            {
                string t = CardPicture.FullSeconds.ToString(System.Globalization.CultureInfo.InvariantCulture);
                inputs += $" -loop 1 -i \"{full}\" -loop 1 -i \"{mark}\"";
                vf += $";[b][1:v]overlay=0:0:shortest=1:enable='lt(t,{t})'[c];[c][2:v]overlay=0:0:shortest=1:enable='gte(t,{t})',format=nv12[v]";
            }
            else vf += ";[b]format=nv12[v]";
            var (code, _) = await Ffmpeg.Run($"-hide_banner -loglevel error -y {inputs} -filter_complex \"{vf}\" -map [v] -map 0:a:0? -fpsmax 60 {Encoders.Options(e, mbps, 60, (long)ow * oh * 60)} -c:a aac -b:a 128k -movflags +faststart \"{dest}\"", ct, timeoutMs: 180_000, background: true);
            if (code != 0 || !File.Exists(dest) || new FileInfo(dest).Length > EmbedMaxBytes * 3 / 2) { try { File.Delete(dest); } catch { } return default; }
            var (w, h) = await ClipLibrary.VideoSize(dest);
            return (dest, w, h);
        }
        catch { if (dest != null) try { File.Delete(dest); } catch { } return default; }
        finally
        {
            foreach (var f in new[] { full, mark }) if (f != null) try { File.Delete(f); } catch { }
        }
    }

    /// <summary>The card's picture: a frame of the upload copy, 1280 wide.</summary>
    static async Task<string> EmbedPicture(string file, double seconds, CancellationToken ct)
    {
        var dest = Path.Combine(Path.GetDirectoryName(file)!, $"{Path.GetFileNameWithoutExtension(file)}.card.jpg");
        try
        {
            string ss = Math.Min(1, seconds / 2).ToString("0.###", System.Globalization.CultureInfo.InvariantCulture);
            var (code, _) = await Ffmpeg.Run($"-hide_banner -loglevel error -y -ss {ss} -i \"{file}\" -frames:v 1 -update 1 -vf scale=1280:-2 -q:v 4 \"{dest}\"", ct, timeoutMs: 20_000);
            if (code == 0 && File.Exists(dest) && new FileInfo(dest).Length is > 0 and < 1_500_000) return dest;
        }
        catch (OperationCanceledException) { throw; }
        catch { }
        try { File.Delete(dest); } catch { }
        return null;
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
        // Starting a link while signed in puts it on your profile.
        else if (method == HttpMethod.Post && path == "/api/clips") Account.Authorize(req);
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
