using System.Globalization;
using System.Text.RegularExpressions;

namespace Pulse.Core.Clips;

/// <summary>One saved clip.</summary>
public class ClipFile
{
    public string Path { get; init; }
    public string Name => System.IO.Path.GetFileNameWithoutExtension(Path);
    public DateTime Created { get; init; }
    public long Size { get; init; }
    public double Seconds { get; set; }
    public string Thumbnail { get; set; }
    public bool Favorite { get; set; }
    /// <summary>"3K", "Penta kill"… for clips Pulse saved on its own; null otherwise.</summary>
    public string Title { get; set; }
    public bool Auto => !string.IsNullOrEmpty(Title);
    /// <summary>The name you gave the clip (null until you name it).</summary>
    public string CustomName { get; set; }
    /// <summary>What the library card shows in bold: your name for it, else the play ("3K"), else when it was saved (the game is shown under it).</summary>
    public string Heading => !string.IsNullOrWhiteSpace(CustomName) ? CustomName
        : !string.IsNullOrEmpty(Title) ? Title
        : Pulse.Ui.Loc.F("Clip from {0}", Created.ToString("h:mm tt", System.Globalization.CultureInfo.CurrentCulture));
    /// <summary>The game part of the name ("VALORANT 2026-11-04 01-30-22" → "VALORANT").</summary>
    public string Game => GameOf(Name);
    /// <summary>In your clips folder (pressed Save, or from before); false while it only lives in Vanta.</summary>
    public bool Saved { get; init; } = true;

    /// <summary>
    /// "NBA 2K26 2026-11-04 02-38-47 (trimmed)" → "NBA 2K26": drops the date, and the "(trimmed)" or "(Discord)" a
    /// copy gets, so copies are grouped with their game.
    /// </summary>
    internal static string GameOf(string name)
    {
        var n = Regex.Replace(name, @"(\s\((trimmed|Discord)\)(\s\d+)?)+$", "", RegexOptions.IgnoreCase);
        n = Regex.Replace(n, @"\s(session\s)?\d{4}-\d{2}-\d{2} \d{2}-\d{2}-\d{2}( \(\d+\))?$", "").Trim();
        return Regex.Replace(n, @"\s+session$", "", RegexOptions.IgnoreCase).Trim();
    }
}

/// <summary>Pictures of the input overlay prepared for one export (deleted afterwards).</summary>
public sealed record InputBurn(string Dir, string ListFile, string Corner = "TopRight")
{
    public void Clean()
    {
        try { if (Directory.Exists(Dir)) Directory.Delete(Dir, true); } catch { }
    }
}

/// <summary>The clips folder: listing, thumbnails, the storage limit, trimming and the Discord-sized export.</summary>
public static class ClipLibrary
{
    /// <summary>Discord's upload limit without Nitro is 10 MB; aim a little under so the file always fits.</summary>
    public const long DiscordLimitBytes = 10L * 1024 * 1024;
    const long DiscordTargetBytes = DiscordLimitBytes * 92 / 100;

    static string ThumbDir(string folder) => System.IO.Path.Combine(folder, ".thumbnails");

    /// <summary>
    /// Where a clip's own small files live (when it ends, its keys and clicks, its bookmarks): a hidden ".vanta"
    /// folder next to the clips, so the clips folder shows only clips. Files from before, next to the clip, are moved
    /// in the first time they're used.
    /// </summary>
    public static string SideFile(string clip, string ext)
    {
        var folder = System.IO.Path.GetDirectoryName(clip)!;
        var dir = System.IO.Path.Combine(folder, ".vanta");
        var path = System.IO.Path.Combine(dir, System.IO.Path.GetFileNameWithoutExtension(clip) + ext);
        try
        {
            if (!Directory.Exists(dir)) HiddenDir(dir);
            var old = System.IO.Path.ChangeExtension(clip, ext);
            if (!File.Exists(path) && File.Exists(old)) File.Move(old, path);
        }
        catch { }
        return path;
    }

    static void HiddenDir(string dir)
    {
        var d = Directory.CreateDirectory(dir);
        try { d.Attributes |= FileAttributes.Hidden; } catch { }
    }

    /// <summary>Moves every clip's small files (".end", ".input.json", ".marks.json") out of sight into ".vanta".</summary>
    public static void TidyFolder(string folder)
    {
        try
        {
            if (!Directory.Exists(folder)) return;
            foreach (var pattern in new[] { "*.end", "*.input.json", "*.marks.json" })
                foreach (var f in Directory.EnumerateFiles(folder, pattern))
                {
                    var name = System.IO.Path.GetFileName(f);
                    var ext = pattern[1..];
                    var clip = System.IO.Path.Combine(folder, name[..^ext.Length] + ".mp4");
                    SideFile(clip, ext);
                }
            if (Directory.Exists(ThumbDir(folder))) try { new DirectoryInfo(ThumbDir(folder)).Attributes |= FileAttributes.Hidden; } catch { }
        }
        catch { }
    }
    /// <summary>
    /// The clip's picture. ".t2" since pictures are taken at the clip's big moment instead of its first second: the
    /// older ones (".jpg") are simply remade, a few at a time, as the library opens.
    /// </summary>
    public static string ThumbFor(string clip) => System.IO.Path.Combine(ThumbDir(System.IO.Path.GetDirectoryName(clip)!), System.IO.Path.GetFileNameWithoutExtension(clip) + ".t2.jpg");
    /// <summary>A picture file with real content (an interrupted or failed one is empty or a few bytes).</summary>
    internal static bool GoodPicture(string path)
    {
        try { return new FileInfo(path) is { Exists: true, Length: > 1500 }; } catch { return false; }
    }

    static string OldThumbFor(string clip) => System.IO.Path.Combine(ThumbDir(System.IO.Path.GetDirectoryName(clip)!), System.IO.Path.GetFileNameWithoutExtension(clip) + ".jpg");

    static readonly HashSet<string> Tidied = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Every clip: the ones waiting in Vanta (not saved yet), and the saved ones in your clips folder and its game
    /// folders.
    /// </summary>
    public static List<ClipFile> List(ClipSettings s)
    {
        var all = new List<ClipFile>();
        var saved = s.ClipsFolder;
        foreach (var dir in SavedFolders(saved)) all.AddRange(ListIn(s, dir, true));
        var waiting = ClipSettings.UnsavedFolder;
        if (!SameFolder(waiting, saved)) all.AddRange(ListIn(s, waiting, false));
        return all.OrderByDescending(c => c.Created).ToList();
    }

    static bool SameFolder(string a, string b)
    {
        try { return string.Equals(System.IO.Path.GetFullPath(a).TrimEnd('\\'), System.IO.Path.GetFullPath(b).TrimEnd('\\'), StringComparison.OrdinalIgnoreCase); }
        catch { return false; }
    }

    /// <summary>Your clips folder and the game folders in it (not Screenshots or Vanta's hidden ones).</summary>
    static IEnumerable<string> SavedFolders(string root)
    {
        if (!Directory.Exists(root)) yield break;
        yield return root;
        string[] subs;
        try { subs = Directory.GetDirectories(root); } catch { yield break; }
        foreach (var d in subs)
        {
            var name = System.IO.Path.GetFileName(d);
            if (name.StartsWith('.') || name.Equals("Screenshots", StringComparison.OrdinalIgnoreCase)) continue;
            try { if ((File.GetAttributes(d) & FileAttributes.Hidden) != 0) continue; } catch { continue; }
            yield return d;
        }
    }

    static List<ClipFile> ListIn(ClipSettings s, string folder, bool saved)
    {
        if (!Directory.Exists(folder)) return new();
        // Once per folder per run: the small files from before go into the hidden ".vanta" folder.
        lock (Tidied) if (Tidied.Add(folder)) System.Threading.Tasks.Task.Run(() => TidyFolder(folder));
        return new DirectoryInfo(folder).GetFiles("*.mp4")
            .Where(f => !f.Name.EndsWith(".embed.mp4", StringComparison.OrdinalIgnoreCase) && !f.Name.EndsWith(".saving.mp4", StringComparison.OrdinalIgnoreCase))
            .Select(f => new ClipFile
            {
                Path = f.FullName, Created = f.CreationTime, Size = f.Length, Saved = saved,
                // The new picture, else the older one (until it's remade at the play), never an empty file.
                Thumbnail = GoodPicture(ThumbFor(f.FullName)) ? ThumbFor(f.FullName) : GoodPicture(OldThumbFor(f.FullName)) ? OldThumbFor(f.FullName) : null,
                Favorite = s.Favorites.Contains(f.Name, StringComparer.OrdinalIgnoreCase),
                // Auto clips' titles are kept by name without ".mp4" (older ones with it): either finds it.
                Title = s.Titles.TryGetValue(System.IO.Path.GetFileNameWithoutExtension(f.Name), out var t) || s.Titles.TryGetValue(f.Name, out t) ? t : null,
                CustomName = s.Names.TryGetValue(System.IO.Path.GetFileNameWithoutExtension(f.Name), out var nm) ? nm : null,
                Seconds = Mp4Seconds(f),
            })
            .ToList();
    }

    static readonly Dictionary<string, (long Size, DateTime Write, double Seconds)> _lengths = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// A clip's length from its MP4 header (the 'mvhd' box), without starting FFmpeg: a few small reads, remembered
    /// until the file changes. 0 when it can't be read (still being written, or not an MP4).
    /// </summary>
    public static double Mp4Seconds(FileInfo f)
    {
        lock (_lengths)
            if (_lengths.TryGetValue(f.FullName, out var c) && c.Size == f.Length && c.Write == f.LastWriteTimeUtc) return c.Seconds;
        double secs = 0;
        try
        {
            using var fs = new FileStream(f.FullName, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 4096);
            secs = FindMvhd(fs, 0, fs.Length, 0);
        }
        catch { }
        lock (_lengths) _lengths[f.FullName] = (f.Length, f.LastWriteTimeUtc, secs);
        return secs;
    }

    static double FindMvhd(Stream fs, long start, long end, int depth)
    {
        var head = new byte[16];
        long pos = start;
        while (pos + 8 <= end)
        {
            fs.Position = pos;
            if (fs.Read(head, 0, 8) < 8) return 0;
            long size = (uint)(head[0] << 24 | head[1] << 16 | head[2] << 8 | head[3]);
            string type = System.Text.Encoding.ASCII.GetString(head, 4, 4);
            int hdr = 8;
            if (size == 1)
            {
                if (fs.Read(head, 8, 8) < 8) return 0;
                size = 0;
                for (int i = 8; i < 16; i++) size = size << 8 | head[i];
                hdr = 16;
            }
            else if (size == 0) size = end - pos;
            if (size < hdr) return 0;
            if (type == "moov" && depth == 0) return FindMvhd(fs, pos + hdr, Math.Min(end, pos + size), 1);
            if (type == "mvhd" && depth == 1)
            {
                var b = new byte[32];
                if (fs.Read(b, 0, 32) < 20) return 0;
                static ulong U32(byte[] a, int o) => (ulong)(a[o] << 24 | a[o + 1] << 16 | a[o + 2] << 8 | a[o + 3]) & 0xFFFFFFFF;
                ulong scale, dur;
                if (b[0] == 1) { scale = U32(b, 20); dur = U32(b, 24) << 32 | U32(b, 28); }
                else { scale = U32(b, 12); dur = U32(b, 16); }
                return scale > 0 ? dur / (double)scale : 0;
            }
            pos += size;
        }
        return 0;
    }

    /// <summary>Makes a small picture from 1 second into the clip (hidden .thumbnails folder next to the clips).</summary>
    /// <summary>
    /// The clip's picture, taken where the play is (not its first second, which is usually walking around): at
    /// <paramref name="at"/> seconds when given (the editor passes the kept part's moment), else at the last kill in
    /// the clip, else about three quarters in (you press the key right after the play, so it's near the end).
    /// </summary>
    public static async Task<string> MakeThumbnail(string clip, double at = -1)
    {
        var thumb = ThumbFor(clip);
        Directory.CreateDirectory(System.IO.Path.GetDirectoryName(thumb)!);
        try { File.SetAttributes(System.IO.Path.GetDirectoryName(thumb)!, FileAttributes.Hidden | FileAttributes.Directory); } catch { }
        double seconds = 0;
        try { seconds = Mp4Seconds(new FileInfo(clip)); } catch { }
        if (at < 0) at = ThumbMoment(seconds, LoadEnd(clip) is DateTime end ? Pulse.Core.Games.MomentLog.ForClip(end, seconds) : null);
        // The moment first; if that gives no picture (a length read wrong, a seek past the end, a frame that won't
        // decode), earlier and earlier until one does. A picture only counts when it has real content: an empty
        // file left by a failed try used to stay as the card's picture, so cards showed black.
        foreach (var t in new[] { at, at * 0.5, 1.0, 0.0 }.Where(x => x >= 0).Distinct())
        {
            try { File.Delete(thumb); } catch { }
            var ss = t.ToString("0.###", CultureInfo.InvariantCulture);
            var (code, _) = await Ffmpeg.Run($"-hide_banner -loglevel error -y -ss {ss} -i \"{clip}\" -frames:v 1 -update 1 -vf {SquarePixels},scale=480:-2 -q:v 3 \"{thumb}\"", timeoutMs: 30_000);
            if (code == 0 && GoodPicture(thumb)) { try { File.Delete(OldThumbFor(clip)); } catch { } return thumb; }
        }
        try { File.Delete(thumb); } catch { }
        return null;
    }

    /// <summary>Where in a clip its picture is taken (seconds): the last kill, else three quarters in.</summary>
    internal static double ThumbMoment(double seconds, IReadOnlyList<(double T, string Kind)> moments)
    {
        if (seconds <= 0) return 1;
        var kill = moments?.Where(m => m.Kind == Pulse.Core.Games.Moment.Kill && m.T >= 0 && m.T <= seconds).Select(m => m.T).DefaultIfEmpty(-1).Max() ?? -1;
        // Just after the kill registers, so the kill feed and hit marker are on screen.
        double at = kill >= 0 ? kill + 0.4 : seconds * 0.75;
        return Math.Clamp(at, 0, Math.Max(0, seconds - 0.4));
    }

    public static string StripFor(string clip) => System.IO.Path.Combine(ThumbDir(System.IO.Path.GetDirectoryName(clip)!), System.IO.Path.GetFileNameWithoutExtension(clip) + ".strip.jpg");

    /// <summary>A row of small frames across the whole clip, for the trimmer's timeline (cached next to the thumbnails).</summary>
    public static async Task<string> Filmstrip(string clip, double seconds, int frames = 16)
    {
        var strip = StripFor(clip);
        if (File.Exists(strip) && File.GetLastWriteTimeUtc(strip) >= File.GetLastWriteTimeUtc(clip)) return strip;
        Directory.CreateDirectory(System.IO.Path.GetDirectoryName(strip)!);
        // Slightly fewer frames per second than needed so the tile always fills before the clip ends.
        var rate = (frames / Math.Max(seconds, 1) * 0.98).ToString("0.#####", CultureInfo.InvariantCulture);
        var (code, _) = await Ffmpeg.Run($"-hide_banner -loglevel error -y -i \"{clip}\" -an -vf fps={rate},{SquarePixels},scale=320:-2,tile={frames}x1 -frames:v 1 -q:v 5 \"{strip}\"", timeoutMs: 60_000);
        return code == 0 && File.Exists(strip) ? strip : null;
    }

    /// <summary>How many audio tracks a clip has: 1 (game + mic mixed) or 3 (mix, game only, mic only).</summary>
    public static async Task<int> AudioTracks(string clip)
    {
        var (_, err) = await Ffmpeg.Run($"-hide_banner -i \"{clip}\"", timeoutMs: 15_000);
        return CountAudio(err);
    }

    internal static int CountAudio(string ffmpegOutput) => Regex.Matches(ffmpegOutput ?? "", @"Stream #\d+:\d+[^:]*: Audio:").Count;

    // ───────── When the clip ends (for kills and deaths on its timeline) ─────────

    static string EndFor(string clip) => SideFile(clip, ".end");

    /// <summary>Notes the moment the clip's last frame was recorded (when its key was pressed).</summary>
    public static void SaveEnd(string clip, DateTime end)
    {
        try { File.WriteAllText(EndFor(clip), end.ToUniversalTime().Ticks.ToString(System.Globalization.CultureInfo.InvariantCulture)); } catch { }
    }

    /// <summary>When the clip's last frame was recorded, or null (trimmed copies, older clips).</summary>
    public static DateTime? LoadEnd(string clip)
    {
        try
        {
            return File.Exists(EndFor(clip)) && long.TryParse(File.ReadAllText(EndFor(clip)).Trim(), out var t)
                ? new DateTime(t, DateTimeKind.Utc).ToLocalTime() : null;
        }
        catch { return null; }
    }

    // ───────── Bookmarks (a small file next to the clip) ─────────

    static string MarksFor(string clip) => SideFile(clip, ".marks.json");

    public static void SaveMarks(string clip, List<double> marks)
    {
        if (marks == null || marks.Count == 0) return;
        try { File.WriteAllText(MarksFor(clip), System.Text.Json.JsonSerializer.Serialize(marks)); } catch { }
    }

    /// <summary>Bookmarked moments in a clip, in seconds from its start.</summary>
    public static List<double> LoadMarks(string clip)
    {
        try { return File.Exists(MarksFor(clip)) ? System.Text.Json.JsonSerializer.Deserialize<List<double>>(File.ReadAllText(MarksFor(clip))) ?? new() : new(); }
        catch { return new(); }
    }

    /// <summary>
    /// Writes each part track (Game, Discord, Microphone...) of a clip to its own WAV in a temporary folder, so the
    /// player can mute them one by one. Returns the folder and the files in track order.
    /// </summary>
    public static async Task<(string Dir, List<string> Files)> ExtractParts(string clip, int parts)
    {
        var dir = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "pulse-parts-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        var files = Enumerable.Range(1, parts).Select(i => System.IO.Path.Combine(dir, $"{i}.wav")).ToList();
        var outs = string.Join(" ", files.Select((f, i) => $"-map 0:a:{i + 1} -c:a pcm_s16le \"{f}\""));
        var (code, _) = await Ffmpeg.Run($"-hide_banner -loglevel error -y -i \"{clip}\" {outs}", timeoutMs: 60_000);
        if (code != 0 || !files.All(File.Exists)) { CleanParts(dir); return (null, new()); }
        return (dir, files);
    }

    /// <summary>
    /// Every sound track of a clip (0 = everything as recorded, then each source) as raw 16-bit stereo at 48 kHz,
    /// for the editor's mixer. Returns the temp folder and one file per track, or nothing if it didn't work.
    /// </summary>
    public static async Task<(string Dir, List<string> Files)> ExtractTracks(string clip, int tracks)
    {
        var dir = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "pulse-parts-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        var files = Enumerable.Range(0, tracks).Select(i => System.IO.Path.Combine(dir, $"{i}.raw")).ToList();
        var outs = string.Join(" ", files.Select((f, i) => $"-map 0:a:{i} -f s16le -acodec pcm_s16le -ar {ClipMixer.Rate} -ac 2 \"{f}\""));
        var (code, _) = await Ffmpeg.Run($"-hide_banner -loglevel error -y -i \"{clip}\" {outs}", timeoutMs: 120_000);
        if (code != 0 || !files.All(File.Exists)) { CleanParts(dir); return (null, new()); }
        return (dir, files);
    }

    public static void CleanParts(string dir)
    {
        try { if (dir != null && Directory.Exists(dir)) Directory.Delete(dir, true); } catch { }
    }

    /// <summary>Renames a clip (and its picture and bookmarks). Returns the new path.</summary>
    public static string Rename(string clip, string newName)
    {
        foreach (var c in System.IO.Path.GetInvalidFileNameChars()) newName = newName.Replace(c, ' ');
        newName = newName.Trim();
        if (newName.Length == 0) throw new InvalidOperationException("Type a name.");
        var dest = System.IO.Path.Combine(System.IO.Path.GetDirectoryName(clip)!, newName + System.IO.Path.GetExtension(clip));
        if (dest.Equals(clip, StringComparison.OrdinalIgnoreCase)) return clip;
        if (File.Exists(dest)) throw new InvalidOperationException("A clip with that name already exists.");
        File.Move(clip, dest);
        try { if (File.Exists(ThumbFor(clip))) File.Move(ThumbFor(clip), ThumbFor(dest), true); } catch { }
        try { if (File.Exists(MarksFor(clip))) File.Move(MarksFor(clip), MarksFor(dest), true); } catch { }
        try { if (File.Exists(EndFor(clip))) File.Move(EndFor(clip), EndFor(dest), true); } catch { }
        try { if (File.Exists(SideFile(clip, ".aspect"))) File.Move(SideFile(clip, ".aspect"), SideFile(dest, ".aspect"), true); } catch { }
        try { if (File.Exists(StripFor(clip))) File.Move(StripFor(clip), StripFor(dest), true); } catch { }
        try { if (File.Exists(InputTimeline.FileFor(clip))) File.Move(InputTimeline.FileFor(clip), InputTimeline.FileFor(dest), true); } catch { }
        return dest;
    }

    /// <summary>Moves a clip and all its small files (picture, bookmarks, keys and clicks…) to <paramref name="dest"/>.</summary>
    static void MoveWithSides(string clip, string dest, bool video = true)
    {
        if (video) MoveFile(clip, dest);
        void Side(string from, string to) { try { if (File.Exists(from)) MoveFile(from, to); } catch { } }
        Directory.CreateDirectory(ThumbDir(System.IO.Path.GetDirectoryName(dest)!));
        Side(ThumbFor(clip), ThumbFor(dest));
        Side(StripFor(clip), StripFor(dest));
        Side(MarksFor(clip), MarksFor(dest));
        Side(EndFor(clip), EndFor(dest));
        Side(SideFile(clip, ".aspect"), SideFile(dest, ".aspect"));
        Side(InputTimeline.FileFor(clip), InputTimeline.FileFor(dest));
    }

    /// <summary>A move that also works from one drive to another (copy, then delete).</summary>
    static void MoveFile(string from, string to)
    {
        try { File.Move(from, to, true); }
        catch (IOException) when (!string.Equals(System.IO.Path.GetPathRoot(from), System.IO.Path.GetPathRoot(to), StringComparison.OrdinalIgnoreCase))
        {
            File.Copy(from, to, true);
            File.Delete(from);
        }
    }

    /// <summary>The game folder a saved clip goes in ("VALORANT", "Fortnite"…), safe as a folder name.</summary>
    internal static string GameFolderName(string game)
    {
        var name = string.IsNullOrWhiteSpace(game) ? "Other" : game.Trim();
        foreach (var c in System.IO.Path.GetInvalidFileNameChars()) name = name.Replace(c, ' ');
        name = Regex.Replace(name, " {2,}", " ").Trim().TrimEnd('.').Trim();
        return name.Length == 0 ? "Other" : name;
    }

    /// <summary>
    /// Whether a clip's picture is stored at a different shape than it's shown at (a stretched-resolution clip:
    /// 1440×1080 marked to show 16:9). Players that ignore that mark (Discord, browsers, some apps) show such a file as
    /// a 4:3 box, so saving it makes a real 16:9 picture.
    /// </summary>
    internal static bool NeedsSquaring(int width, int height, double shownAspect) =>
        width > 0 && height > 0 && shownAspect > 0.2 && Math.Abs(shownAspect - width / (double)height) > shownAspect * 0.03;

    /// <summary>
    /// Saves a clip that's waiting in Vanta into your clips folder, in a folder for its game. A clip recorded at a
    /// stretched resolution is made into a real 16:9 picture on the way (on the graphics card, at a higher bitrate than
    /// it was recorded, so nothing is lost), so it plays stretched in every player and app. Every sound track is
    /// kept as it is. Returns the saved file's path.
    /// </summary>
    public static async Task<string> SaveToFolder(string clip, ClipSettings s, Encoder e, Action<double> progress = null, CancellationToken ct = default)
    {
        var name = System.IO.Path.GetFileName(clip);
        var folder = System.IO.Path.Combine(s.ClipsFolder, GameFolderName(ClipFile.GameOf(System.IO.Path.GetFileNameWithoutExtension(clip))));
        Directory.CreateDirectory(folder);
        var dest = System.IO.Path.Combine(folder, name);
        for (int i = 2; File.Exists(dest); i++)
            dest = System.IO.Path.Combine(folder, $"{System.IO.Path.GetFileNameWithoutExtension(clip)} ({i}){System.IO.Path.GetExtension(clip)}");

        double shown = await ShowAspect(clip);
        var (w, h) = await VideoSize(clip);
        if (e != null && NeedsSquaring(w, h, shown))
        {
            double seconds = await Duration(clip);
            double srcMbps = seconds > 0 ? new FileInfo(clip).Length * 8 / seconds / 1e6 : 40;
            // The picture gets wider (1440 → 1920 across), so it gets more bits than it was recorded with.
            int mbps = (int)Math.Clamp(Math.Ceiling(srcMbps * 1.4), 20, 160);
            var tmp = dest + ".saving.mp4";
            var (code, err) = await Ffmpeg.Run(
                $"-hide_banner -loglevel error -y -hwaccel auto -i \"{clip}\" -map 0:v:0 -vf {SquareFilter(shown)} {Encoders.Options(e, mbps, 60)} -map 0:a? -c:a copy -map_metadata 0 -movflags +faststart \"{tmp}\"",
                seconds, progress, ct, background: true);
            if (code != 0 || !File.Exists(tmp))
            {
                try { File.Delete(tmp); } catch { }
                throw new InvalidOperationException("Saving didn't work: " + err.Trim());
            }
            File.Move(tmp, dest);
            try { File.SetCreationTime(dest, File.GetCreationTime(clip)); } catch { }
            MoveWithSides(clip, dest, video: false);
            try { File.Delete(SideFile(dest, ".aspect")); } catch { }   // the picture is the right shape now
            File.Delete(clip);
        }
        else
        {
            var created = File.GetCreationTime(clip);
            MoveWithSides(clip, dest);
            try { File.SetCreationTime(dest, created); } catch { }
        }
        // Favorites, titles and names are kept by file name: a clip saved under a new name keeps them too.
        var oldKey = System.IO.Path.GetFileNameWithoutExtension(clip);
        var newKey = System.IO.Path.GetFileNameWithoutExtension(dest);
        if (oldKey != newKey)
        {
            if (s.Titles.Remove(oldKey, out var t)) s.Titles[newKey] = t;
            if (s.Names.Remove(oldKey, out var n)) s.Names[newKey] = n;
            if (s.Links.Remove(name, out var l)) s.Links[System.IO.Path.GetFileName(dest)] = l;
            if (s.Favorites.RemoveAll(f => f.Equals(name, StringComparison.OrdinalIgnoreCase)) > 0) s.Favorites.Add(System.IO.Path.GetFileName(dest));
        }
        return dest;
    }

    /// <summary>The name of each sound track, in order. Clips from before tracks had names get "All sound", "Game", "Microphone".</summary>
    public static async Task<List<string>> AudioTrackNames(string clip)
    {
        var (_, err) = await Ffmpeg.Run($"-hide_banner -i \"{clip}\"", timeoutMs: 15_000);
        return TrackNames(err);
    }

    internal static List<string> TrackNames(string ffmpegOutput)
    {
        var names = new List<string>();
        var lines = (ffmpegOutput ?? "").Split('\n');
        for (int i = 0; i < lines.Length; i++)
        {
            if (!Regex.IsMatch(lines[i], @"Stream #\d+:\d+[^:]*: Audio:")) continue;
            string name = null;
            // The stream's own Metadata block follows: indented "title" or "handler_name" lines.
            for (int j = i + 1; j < lines.Length && !lines[j].TrimStart().StartsWith("Stream #"); j++)
            {
                var m = Regex.Match(lines[j], @"^\s+(title|handler_name)\s*:\s*(.+?)\s*$");
                if (m.Success && (name == null || m.Groups[1].Value == "title")) name = m.Groups[2].Value;
            }
            // FFmpeg's own default handler name isn't a real track name.
            if (name is "SoundHandler" or "Sound Handler" or "") name = null;
            names.Add(name);
        }
        // Clips from before tracks had names: Pulse always wrote all sound, then game, then microphone.
        string[] old = { "All sound", "Game", "Microphone" };
        bool anyNamed = names.Any(n => n != null);
        for (int i = 0; i < names.Count; i++) names[i] ??= !anyNamed && i < old.Length ? old[i] : i == 0 ? "All sound" : $"Track {i + 1}";
        return names;
    }

    /// <summary>Which tracks a copy keeps, from the per-part toggles (track 1 is the mix of all parts).</summary>
    /// <summary>
    /// The track with everything you heard except the microphone (recorded next to the app tracks). Not shown as a
    /// switch of its own: it's what's kept when the microphone is the only thing muted.
    /// </summary>
    public const string WithoutMicTrack = "Without microphone";

    /// <summary>The switches the clip editor shows: every track after the full mix, except the one above.</summary>
    public static List<int> SwitchTracks(IReadOnlyList<string> names) =>
        Enumerable.Range(1, Math.Max(0, names.Count - 1)).Where(i => names[i] != WithoutMicTrack).ToList();

    /// <summary>
    /// Which tracks to keep for the switches that are on (<paramref name="on"/> follows <see cref="SwitchTracks"/>).
    /// Everything on: the full mix. Only the microphone off: everything you heard without it, when the clip has that
    /// track. Otherwise the tracks left on, mixed.
    /// </summary>
    public static List<int> ChooseTracks(IReadOnlyList<string> names, IReadOnlyList<bool> on)
    {
        var parts = SwitchTracks(names);
        if (names.Count == 0 || on.Count == 0 || on.All(x => !x)) return new List<int>();
        if (names.Count == 1 || on.All(x => x)) return new List<int> { 0 };
        int mic = parts.FindIndex(i => names[i] == "Microphone");
        int without = names.ToList().IndexOf(WithoutMicTrack);
        if (mic >= 0 && without > 0 && !on[mic] && on.Where((_, k) => k != mic).All(x => x)) return new List<int> { without };
        return parts.Where((_, k) => k < on.Count && on[k]).ToList();
    }

    public static List<int> ChooseTracks(int trackCount, IReadOnlyList<bool> on)
    {
        if (trackCount == 0 || on.Count == 0 || on.All(x => !x)) return new List<int>();
        if (trackCount == 1 || on.All(x => x)) return new List<int> { 0 }; // everything: the original mix (includes other apps' sound)
        return on.Select((x, i) => (x, i)).Where(p => p.x).Select(p => p.i + 1).ToList();
    }

    /// <summary>
    /// A track with its own volume (per clip, from the editor's mixer), kept in the same list of track numbers every
    /// export already takes: 100% is the plain track number, anything else adds 1000 × percent.
    /// </summary>
    public static int WithGain(int track, double gain)
    {
        int pct = (int)Math.Round(Math.Clamp(gain, 0.01, 2.0) * 100);
        return pct == 100 ? track : track + 1000 * pct;
    }

    public static (int Track, double Gain) SplitGain(int v) => v < 1000 ? (v, 1.0) : (v % 1000, v / 1000 / 100.0);

    /// <summary>FFmpeg options for the sound to keep: a track number, or -1 for none.</summary>
    internal static string AudioArgs(int track) => track < 0 ? "-an" : $"-map 0:a:{track}? -c:a aac -b:a 256k";

    /// <summary>
    /// FFmpeg options for the sound to keep from several tracks: none, one, or several mixed together
    /// (for example game + microphone, leaving Discord out).
    /// </summary>
    internal static string AudioArgs(IReadOnlyList<int> tracks, int inputIndex = 0)
    {
        if (tracks == null || tracks.Count == 0) return "-an";
        var split = tracks.Select(SplitGain).ToList();
        bool plain = split.All(x => Math.Abs(x.Gain - 1) < 0.001);
        if (tracks.Count == 1 && plain) return AudioArgs(split[0].Track);
        if (plain)
        {
            var plainIns = string.Concat(split.Select(x => $"[{inputIndex}:a:{x.Track}]"));
            return $"-filter_complex \"{plainIns}amix=inputs={tracks.Count}:duration=longest:dropout_transition=0:normalize=0,alimiter=limit=0.97:level=0[aout]\" -map \"[aout]\" -c:a aac -b:a 256k";
        }
        // Each source at its own volume, then mixed (a limiter keeps loud parts from crackling).
        var g = CultureInfo.InvariantCulture;
        var pre = string.Concat(split.Select((x, k) => $"[{inputIndex}:a:{x.Track}]volume={x.Gain.ToString("0.##", g)}[a{k}];"));
        var ins = string.Concat(split.Select((_, k) => $"[a{k}]"));
        var mix = tracks.Count == 1 ? "[a0]alimiter=limit=0.97:level=0[aout]" : $"{ins}amix=inputs={tracks.Count}:duration=longest:dropout_transition=0:normalize=0,alimiter=limit=0.97:level=0[aout]";
        return $"-filter_complex \"{pre}{mix}\" -map \"[aout]\" -c:a aac -b:a 256k";
    }

    /// <summary>Clip length in seconds, read from FFmpeg's own report.</summary>
    public static async Task<double> Duration(string clip)
    {
        var (_, err) = await Ffmpeg.Run($"-hide_banner -i \"{clip}\"", timeoutMs: 15_000);
        return ParseDuration(err);
    }

    internal static double ParseDuration(string ffmpegOutput)
    {
        var m = Regex.Match(ffmpegOutput ?? "", @"Duration:\s*(\d+):(\d{2}):(\d{2}(?:\.\d+)?)");
        if (!m.Success) return 0;
        return int.Parse(m.Groups[1].Value) * 3600 + int.Parse(m.Groups[2].Value) * 60 + double.Parse(m.Groups[3].Value, CultureInfo.InvariantCulture);
    }

    /// <summary>Deletes the oldest clips that aren't favorites until the folder is under the storage limit.</summary>
    public static int EnforceLimit(ClipSettings s)
    {
        if (s.StorageLimitGb <= 0) return 0;
        long limit = s.StorageLimitGb * 1024L * 1024 * 1024;
        // Clips brought in from other apps don't count and are never removed for space (most take none: hard links).
        var imported = new HashSet<string>(s.ImportedNames ?? new(), StringComparer.OrdinalIgnoreCase);
        // Clips you saved are yours: only the ones still waiting in Vanta are removed for space (with Save
        // automatically on, every clip waits in your folder, so all of them count, as before).
        var clips = List(s).Where(c => !imported.Contains(System.IO.Path.GetFileName(c.Path)) && (!c.Saved || s.SaveAutomatically)).ToList();
        long total = clips.Sum(c => c.Size);
        int removed = 0;
        foreach (var c in clips.Where(c => !c.Favorite).OrderBy(c => c.Created))
        {
            if (total <= limit) break;
            try { Delete(c.Path); total -= c.Size; removed++; } catch { }
        }
        return removed;
    }

    public static void Delete(string clip)
    {
        File.Delete(clip);
        try { File.Delete(ThumbFor(clip)); } catch { }
        try { File.Delete(StripFor(clip)); } catch { }
        try { File.Delete(MarksFor(clip)); } catch { }
        try { File.Delete(EndFor(clip)); } catch { }
        try { File.Delete(SideFile(clip, ".aspect")); } catch { }
        try { File.Delete(InputTimeline.FileFor(clip)); } catch { }
    }

    /// <summary>
    /// Saves the part between <paramref name="from"/> and <paramref name="to"/> as a new clip. It's re-encoded with the
    /// graphics card so the cut is exact to the frame (a plain copy could only cut on keyframes).
    /// </summary>
    public static async Task<string> Trim(string clip, double from, double to, Encoder e, int mbps, IReadOnlyList<int> audio = null, InputBurn burn = null,
        CancellationToken ct = default, bool audioAsRecorded = false, Action<double> progress = null)
    {
        try
        {
            if (to - from < 0.5) throw new InvalidOperationException("Pick at least half a second to keep.");
            var dest = Sibling(clip, "trimmed");
            var f = from.ToString("0.###", CultureInfo.InvariantCulture);
            var d = (to - from).ToString("0.###", CultureInfo.InvariantCulture);
            string args;
            // A stretched clip's copy gets a real 16:9 picture, so it plays right everywhere (that needs an encode).
            double shown = await ShowAspect(clip);
            var (sw, sh) = await VideoSize(clip);
            bool square = NeedsSquaring(sw, sh, shown);
            if (burn == null && !square)
            {
                // Nothing drawn on the picture: the video is copied as it is, not encoded again. It takes seconds
                // instead of minutes, and it's exactly the recorded quality. (Clips have a keyframe every second; the
                // copy is marked to start playing exactly where you trimmed.)
                string sound = audioAsRecorded ? "-map 0:a? -c:a copy" : AudioArgs(audio ?? new[] { 0 });
                args = $"-hide_banner -loglevel error -y -ss {f} -i \"{clip}\" -t {d} -map 0:v:0 -c:v copy {sound} -map_metadata 0 -movflags +faststart \"{dest}\"";
            }
            else
                // The keys and clicks are drawn into the picture, so it's encoded again: decoded on the graphics card.
                args = $"-hide_banner -loglevel error -y -hwaccel auto -ss {f} -i \"{clip}\" {OverlayInput(burn)} -t {d} {VideoArgs(burn, 0, shown)} {Encoders.Options(e, square ? Math.Max(mbps, 40) : mbps, 60)} {AudioArgs(audio ?? new[] { 0 })} -movflags +faststart \"{dest}\"";
            var (code, err) = await Ffmpeg.Run(args, to - from, progress, ct, background: true);
            if (code != 0) throw new InvalidOperationException("Trimming didn't work: " + err.Trim());
            return dest;
        }
        finally { burn?.Clean(); }
    }

    /// <summary>The overlay pictures as a second input (FFmpeg's concat list), when an input overlay is burned in.</summary>
    internal static string OverlayInput(InputBurn burn) => burn == null ? "" : $"-f concat -safe 0 -i \"{burn.ListFile}\"";

    /// <summary>
    /// The picture to encode: the clip's video, with the input overlay in its corner (top right unless chosen) when there is one,
    /// scaled to <paramref name="height"/> (0 = unchanged).
    /// </summary>
    internal static string VideoArgs(InputBurn burn, int height, double aspect = 0, int fps = 0)
    {
        string scale = height > 0 ? $"scale=-2:{height}" : "";
        // Frames are dropped first (a 240 FPS recording made into 60 or 30), so resizing and the overlay only work on
        // the frames that are kept: four to eight times less work.
        string rate = fps > 0 ? $"fps={fps}," : "";
        // The shape is set outright when it's known (a stretched clip: 1920×1440 becomes a real 16:9 picture). Reading
        // it from the frames alone wasn't reliable: a Discord copy of a stretched clip came out as a 4:3 box.
        string square = SquareFilter(aspect);
        if (burn == null) return $"-map 0:v:0 -vf {rate}{square}" + (height > 0 ? "," + scale : "");
        string x = burn.Corner.EndsWith("Left") ? "main_h*0.025" : "main_w-overlay_w-main_h*0.025";
        string y = burn.Corner.StartsWith("Bottom") ? "main_h-overlay_h-main_h*0.025" : "main_h*0.025";
        var chain = $"overlay=x={x}:y={y}" + (height > 0 ? "," + scale : "") + ",format=yuv420p";
        return $"-filter_complex \"[0:v:0]{rate}{square}[base];[base][1:v]{chain}[vout]\" -map \"[vout]\"";
    }

    /// <summary>Square pixels at <paramref name="aspect"/> (width ÷ height), or at the clip's own display shape when 0.</summary>
    internal static string SquareFilter(double aspect) => aspect > 0.2
        ? $"scale=trunc(ih*{aspect.ToString("0.#####", CultureInfo.InvariantCulture)}/2)*2:ih,setsar=1"
        : SquarePixels;

    /// <summary>
    /// Re-encoded copies get square pixels at the clip's display shape: a stretched-resolution clip (4:3 marked to
    /// show 16:9) becomes a real 16:9 picture, so every player and site shows it stretched like in game.
    /// </summary>
    internal const string SquarePixels = "scale=trunc(ih*dar/2)*2:ih,setsar=1";

    /// <summary>
    /// The sample aspect ratio that makes a <paramref name="width"/>×<paramref name="height"/> picture show at the
    /// screen's shape (stretched resolution), as "num/den", or null when it already matches (within 3%).
    /// </summary>
    internal static string StretchSar(int width, int height, double screenAspect)
    {
        if (width <= 0 || height <= 0 || screenAspect <= 0) return null;
        double own = width / (double)height;
        if (Math.Abs(own - screenAspect) <= screenAspect * 0.03) return null;
        // SAR = screen aspect / picture aspect = (screenW × height) / (screenH × width), kept as small whole numbers.
        long num = (long)Math.Round(screenAspect * 1000 * height), den = 1000L * width;
        long g = Gcd(num, den);
        return $"{num / g}/{den / g}";
    }

    static long Gcd(long a, long b) { while (b != 0) (a, b) = (b, a % b); return Math.Abs(a); }

    /// <summary>FFmpeg options that mark a stream-copied clip to show stretched (no re-encode), or "".</summary>
    internal static string StretchCopyArgs(string codec, string sar)
    {
        if (sar == null) return "";
        return codec switch
        {
            "h264" => $" -bsf:v h264_metadata=sample_aspect_ratio={sar}",
            "hevc" => $" -bsf:v hevc_metadata=sample_aspect_ratio={sar}",
            _ => "", // AV1 has no aspect field to rewrite; its re-encoded copies are still stretched
        };
    }

    /// <summary>Width and height of a clip's video (0, 0 if unknown).</summary>
    /// <summary>
    /// The file to upload for a clip link: one H.264 video with one sound track (what browsers and Discord play), under
    /// <paramref name="maxBytes"/>. A whole H.264 clip that already fits is only repackaged (seconds, untouched quality).
    /// Otherwise it's encoded once at the highest bitrate that fits, keeping the clip's own size while that's at least
    /// 14 Mb/s (looks the same in motion), else 1080p, else 720p for long clips. Returns a temporary file.
    /// </summary>
    public static async Task<string> ForLink(string clip, double from, double to, double seconds, Encoder h264, int mbps, long maxBytes,
        IReadOnlyList<int> audio = null, InputBurn burn = null, CancellationToken ct = default, bool background = false)
    {
        var dir = Path.Combine(Path.GetTempPath(), "Pulse", "links");
        Directory.CreateDirectory(dir);
        foreach (var old in Directory.EnumerateFiles(dir, "*.mp4")) try { if (File.GetLastWriteTimeUtc(old) < DateTime.UtcNow.AddHours(-6)) File.Delete(old); } catch { }
        var dest = Path.Combine(dir, $"{Guid.NewGuid():N}.mp4");
        try
        {
            var (_, info) = await Ffmpeg.Run($"-hide_banner -i \"{clip}\"", timeoutMs: 15_000);
            bool isH264 = Regex.IsMatch(info ?? "", @"Video: h264\b");
            var hm = Regex.Match(info ?? "", @"Video:.*?\d{3,5}x(\d{3,5})");
            int srcHeight = hm.Success ? int.Parse(hm.Groups[1].Value) : 1080;
            // The clip's own frame rate is kept (up to 240): a link should be as smooth as the recording.
            var fm = Regex.Match(info ?? "", @"Video:.*?(\d+(?:\.\d+)?) fps");
            double srcFps = fm.Success ? double.Parse(fm.Groups[1].Value, CultureInfo.InvariantCulture) : 60;
            int linkFps = (int)Math.Round(Math.Clamp(srcFps, 24, 240));
            bool whole = to <= 0;
            int code = 0; string err = "";
            // One sound track (or none) can be copied as it is; several chosen tracks have to be mixed.
            string a = audio == null ? "-map 0:a:0?" : audio.Count == 0 ? "" : audio.Count == 1 && audio[0] < 1000 ? $"-map 0:a:{audio[0]}?" : null;
            // A stretched-resolution clip only marked to show wide (non-square pixels) is re-encoded with square
            // pixels, so Discord, phones and every site show it stretched like in game, not squeezed to 4:3.
            double shape = await ShowAspect(clip);
            var wm = Regex.Match(info ?? "", @"Video:.*?(\d{3,5})x(\d{3,5})");
            bool ownShape = shape <= 0 || !wm.Success || Math.Abs(shape - int.Parse(wm.Groups[1].Value) / (double)int.Parse(wm.Groups[2].Value)) < 0.03;
            if (whole && burn == null && isH264 && a != null && HasSquarePixels(info) && ownShape)
            {
                (code, err) = await Ffmpeg.Run($"-hide_banner -loglevel error -y -i \"{clip}\" -map 0:v:0 {a} -c copy -movflags +faststart \"{dest}\"", ct, background: background);
                // Kept as it is only when it's already about the size a link copy would be (a light clip): a 70 Mb/s
                // clip is twice as slow to upload as it needs to be.
                long light = (long)Math.Min(maxBytes, seconds * ((srcFps > 61 ? LinkMaxMbpsHighFps : LinkMaxMbps) + 0.3) * 1e6 / 8 * 1.1);
                if (code == 0 && File.Exists(dest) && new FileInfo(dest).Length <= light) return dest;
            }
            string ss = whole ? "" : $"-ss {from.ToString("0.###", CultureInfo.InvariantCulture)} ";
            string t = whole ? "" : $"-t {(to - from).ToString("0.###", CultureInfo.InvariantCulture)} ";
            foreach (double margin in new[] { 0.88, 0.7, 0.5 })
            {
                var (rate, height) = LinkQuality(maxBytes * margin, seconds, mbps, srcHeight, srcFps);
                (code, err) = await Ffmpeg.Run($"-hide_banner -loglevel error -y {ss}-i \"{clip}\" {OverlayInput(burn)} {t}{VideoArgs(burn, height, shape, srcFps > 240.5 ? 240 : 0)} {Encoders.Options(h264, rate, linkFps, fast: !background)} {AudioArgs(audio ?? new[] { 0 })} -movflags +faststart \"{dest}\"", ct, background: background);
                if (code != 0 || !File.Exists(dest)) break;
                if (new FileInfo(dest).Length <= maxBytes) return dest;
            }
            if (code == 0) throw new InvalidOperationException("This clip is too long to share as a link. Trim it to a few minutes and try again.");
            throw new InvalidOperationException("Preparing the clip didn't work: " + err.Trim());
        }
        catch { try { File.Delete(dest); } catch { } throw; }
        finally { burn?.Clean(); }
    }

    /// <summary>True unless FFmpeg's description of the clip shows a sample aspect ratio other than 1:1.</summary>
    internal static bool HasSquarePixels(string ffmpegInfo)
    {
        var m = Regex.Match(ffmpegInfo ?? "", @"Video:.*?SAR (\d+):(\d+)");
        return !m.Success || m.Groups[1].Value == m.Groups[2].Value || m.Groups[1].Value == "0";
    }

    /// <summary>
    /// The most a link copy uses: 28 Mb/s at the clip's own size (up to 1440p), 60 FPS. Visually lossless: in Discord's
    /// player and the clip page it looks the same as the recording (about 100 MB for 30 seconds, a third of a 75 Mb/s
    /// recording). A clip already at or under this is uploaded as it is, untouched.
    /// </summary>
    internal const int LinkMaxMbps = 28;
    /// <summary>For recordings over 60 FPS (kept at their own frame rate, up to 240): more frames get a little more room.</summary>
    internal const int LinkMaxMbpsHighFps = 40;

    /// <summary>Video bitrate (Mb/s) and height (0 = the clip's own) for a link file of at most <paramref name="bytes"/>.</summary>
    internal static (int Mbps, int Height) LinkQuality(double bytes, double seconds, int clipMbps, int srcHeight, double srcFps = 60)
    {
        int cap = srcFps > 61 ? LinkMaxMbpsHighFps : LinkMaxMbps;
        seconds = Math.Max(seconds, 1);
        double total = bytes * 8 / seconds / 1e6;          // Mb/s the whole file may use
        int video = (int)Math.Floor(Math.Min(Math.Min(total - 0.3, Math.Max(clipMbps, 6)), cap));   // 256 kb/s of sound, a little to spare
        video = Math.Max(video, 1);
        // Full size while there's room for it to look full size (20 Mb/s and up, at most 1440p); long clips that only
        // fit a lower bitrate step down to 1080p, then 720p, so they stay clean instead of blocky.
        int height = srcHeight <= 720 ? 0 : video >= 20 ? Math.Min(1440, srcHeight) : video >= 6 ? Math.Min(1080, srcHeight) : 720;
        return (video, height == srcHeight ? 0 : height);
    }

    /// <summary>Deletes a temporary upload file <see cref="ForLink"/> made (only files in its own temporary folder).</summary>
    public static void DropLinkFile(string file)
    {
        if (string.IsNullOrEmpty(file)) return;
        var dir = Path.Combine(Path.GetTempPath(), "Pulse", "links");
        if (!string.Equals(Path.GetDirectoryName(Path.GetFullPath(file)), Path.GetFullPath(dir), StringComparison.OrdinalIgnoreCase)) return;
        try { File.Delete(file); } catch { }
    }

    public static async Task<(int Width, int Height)> VideoSize(string clip)
    {
        var (_, err) = await Ffmpeg.Run($"-hide_banner -i \"{clip}\"", timeoutMs: 15_000);
        var m = Regex.Match(err ?? "", @"Video:.*?(\d{3,5})x(\d{3,5})");
        return m.Success ? (int.Parse(m.Groups[1].Value), int.Parse(m.Groups[2].Value)) : (0, 0);
    }

    /// <summary>How wide the clip is meant to be shown (its display aspect, which a stretched-resolution clip sets), or 0.</summary>
    public static async Task<double> DisplayAspect(string clip)
    {
        var (_, err) = await Ffmpeg.Run($"-hide_banner -i \"{clip}\"", timeoutMs: 15_000);
        return ParseDisplayAspect(err);
    }

    /// <summary>
    /// Notes the shape a clip is shown at when it was played at a stretched resolution (1920×1440 shown 16:9), so
    /// every copy made from it (Discord, links, trims) comes out stretched too, whatever its codec could store.
    /// </summary>
    public static void SaveAspect(string clip, double aspect)
    {
        if (aspect <= 0) return;
        try { File.WriteAllText(SideFile(clip, ".aspect"), aspect.ToString("0.#####", CultureInfo.InvariantCulture)); } catch { }
    }

    /// <summary>
    /// The shape to show (and make copies of) a clip at: the stretched shape noted when it was saved, else its own
    /// display shape, else 0 (as recorded).
    /// </summary>
    public static async Task<double> ShowAspect(string clip)
    {
        try
        {
            var f = SideFile(clip, ".aspect");
            // Only a real screen shape counts: a note of 4:3 came from a screen shape that was misread (a custom
            // stretched-res mode taken for the monitor) and squeezed 16:9 games into a box.
            if (File.Exists(f) && double.TryParse(File.ReadAllText(f).Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var a) && IsScreenShape(a)) return a;
        }
        catch { }
        return Fill(await DisplayAspect(clip), FillAspect);
    }

    /// <summary>
    /// The screen shape every clip is shown and shared at (the monitor's own shape; 16:9 until it's been read), so no
    /// clip is ever a box with black bars: a 4:3 game (native or stretched res, windowed, or a clip from before the
    /// shape was noted) fills the screen the way it was played. 0 = each clip keeps its own shape (the "stretch to
    /// the screen" setting is off). Set by the clips service.
    /// </summary>
    public static double FillAspect { get; set; } = 16 / 9.0;

    /// <summary>
    /// The shape to show a clip of shape <paramref name="own"/> at: the screen's shape when it's a landscape picture
    /// of a different shape; else its own (vertical copies stay vertical; unknown stays unknown).
    /// </summary>
    internal static double Fill(double own, double fill) =>
        Fill2(own, IsScreenShape(fill) ? fill : 16 / 9.0);

    /// <summary>
    /// A monitor's real shape: 16:10 (1.6) up to 32:9. Gaming monitors and laptops are all in that range; a 4:3 or 5:4
    /// "screen" is a custom stretched-res mode (like 1920×1440) or a guess from Windows' mode list, not the panel.
    /// </summary>
    public static bool IsScreenShape(double aspect) => aspect >= 1.55 && aspect <= 3.7;

    /// <summary>
    /// The screen shape to make clips for, from what was read of the monitor (its EDID; 0 when unknown): 16:9 when
    /// unknown or not a real screen shape.
    /// </summary>
    public static double ScreenShape(double measured) => IsScreenShape(measured) ? measured : 16 / 9.0;

    static double Fill2(double own, double fill) =>
        own >= 1.0 && fill >= 1.0 && Math.Abs(own - fill) > fill * 0.03 ? fill : own;

    internal static double ParseDisplayAspect(string ffmpegOutput)
    {
        var m = Regex.Match(ffmpegOutput ?? "", @"Video:.*?DAR (\d+):(\d+)");
        return m.Success && int.Parse(m.Groups[2].Value) > 0 ? int.Parse(m.Groups[1].Value) / (double)int.Parse(m.Groups[2].Value) : 0;
    }

    /// <summary>The video bitrate (kbit/s) that makes a clip of this length fit Discord's limit with 160 kbit/s audio.</summary>
    internal static int DiscordVideoKbps(double seconds, long targetBytes = DiscordTargetBytes)
    {
        double totalKbps = targetBytes * 8 / 1000.0 / Math.Max(seconds, 1);
        return (int)Math.Max(totalKbps - 128 - 32 /*audio and container*/, 150);
    }

    /// <summary>Re-encodes a copy that fits in a free Discord upload (under 10 MB), lowering the resolution for long clips.</summary>
    public static async Task<string> ForDiscord(string clip, Encoder e, double from = 0, double to = 0, IReadOnlyList<int> audioTracks = null, InputBurn burn = null,
        CancellationToken ct = default, Action<double> progress = null)
    {
        try { return await ForDiscordCore(clip, e, from, to, audioTracks, burn, ct, progress); }
        finally { burn?.Clean(); }
    }

    static async Task<string> ForDiscordCore(string clip, Encoder e, double from, double to, IReadOnlyList<int> audioTracks, InputBurn burn, CancellationToken ct, Action<double> progress)
    {
        double total = await Duration(clip);
        if (total <= 0) throw new InvalidOperationException("Couldn't read the clip's length.");
        if (to <= from) { from = 0; to = total; }
        double secs = to - from;
        // One Discord copy per clip: the same request again hands back the copy already made, and a different part
        // of the clip replaces it instead of piling up "(Discord) 2", "(Discord) 3"...
        var info = new FileInfo(clip);
        LastDiscordReused = false;
        // Already a Discord copy that fits, asked for whole: hand it back as it is. Shrinking it again only loses more
        // quality each time ("Clip (Discord) (Discord) (Discord)").
        if (burn == null && from <= 0.01 && to >= total - 0.05 && info.Length is > 0 and <= DiscordLimitBytes
            && Path.GetFileNameWithoutExtension(clip).EndsWith("(Discord)", StringComparison.OrdinalIgnoreCase)
            && await DisplayAspect(clip) is var own && Math.Abs(Fill(own, FillAspect) - own) < 0.01)   // and already fills the screen
        {
            LastDiscordReused = true;
            return clip;
        }
        string key = string.Join("|", "gpu-1080-fill-" + FillAspect.ToString("0.###", CultureInfo.InvariantCulture), Secs(from), Secs(to), string.Join(",", audioTracks ?? new[] { 0 }), burn != null ? "1" : "0", info.Length, info.LastWriteTimeUtc.Ticks);
        var cache = DiscordCopies();
        LastDiscordReused = false;
        if (cache.TryGetValue(clip, out var made) && made.Length == 2 && made[0] == key && File.Exists(made[1]) && new FileInfo(made[1]).Length is > 0 and <= DiscordLimitBytes)
        {
            LastDiscordReused = true;
            return made[1];
        }
        var dest = made is { Length: 2 } && File.Exists(made[1]) ? made[1] : DiscordName(clip);
        int kbps = DiscordVideoKbps(secs);
        var cut = $"-ss {from.ToString("0.###", CultureInfo.InvariantCulture)} -t {secs.ToString("0.###", CultureInfo.InvariantCulture)}";
        double aspect = await ShowAspect(clip);
        // As close to the full-quality clip as 10 MB allows:
        //  • x264 (its "medium" preset, quick enough to take well under a minute) in two passes: the first looks at the whole clip, the second spends the bits
        //    where the action is. At these small sizes it looks far cleaner than the graphics card's real-time
        //    encoder (the card's encoder is built for speed, not for squeezing).
        //  • at most 60 frames a second: Discord's player shows 60, and a 144 or 240 FPS recording would spend most of
        //    the bits on frames nobody sees.
        //  • the size that suits the bitrate (1080p when there's room, else a clean 720p rather than a blocky 1080p).
        //  • 128 kb/s sound (sounds the same in Discord), leaving more for the picture.
        var audio = AudioArgs(audioTracks ?? new[] { 0 }).Replace("-b:a 256k", "-b:a 128k");
        var clock = System.Diagnostics.Stopwatch.StartNew();
        string used = null;
        // On the graphics card's video encoder when there is one: its slowest, best-quality settings with a full
        // look at the clip first (NVIDIA's multipass), many times faster than the processor and leaving it free.
        // A 1440p 240 FPS clip took over 20 minutes on the processor.
        var gpu = e?.Hardware == true ? DiscordGpu(e) : null;
        if (gpu != null)
        {
            try
            {
                for (int attempt = 0; attempt < 3; attempt++)
                {
                    var (h, fps) = DiscordPlan(kbps);
                    string input = $"-hide_banner -loglevel error -y -hwaccel auto {cut} -i \"{clip}\" {OverlayInput(burn)} {VideoArgs(burn, h, aspect, fps)}";
                    var (code, err) = await Ffmpeg.Run($"{input} {string.Format(CultureInfo.InvariantCulture, gpu, kbps, kbps * 3 / 2, kbps * 2)} -pix_fmt yuv420p {audio} -movflags +faststart \"{dest}\"", secs, f => progress?.Invoke(f), ct);
                    if (code != 0) throw new InvalidOperationException(err.Trim());
                    used = H264Of(e);
                    if (new FileInfo(dest).Length <= DiscordLimitBytes) break;
                    kbps = kbps * 85 / 100;
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                // That card's encoder refused these settings (an older card): the processor does it instead.
                TweakEngine.AddLog("clips", "Discord copy on the graphics card didn't work, using the processor: " + ex.Message);
                used = null;
                kbps = DiscordVideoKbps(secs);
            }
        }
        if (used == null)
        {
            // The processor: x264 in two passes, at low priority on all but two cores so the PC stays usable.
            var log = Path.Combine(Path.GetTempPath(), "Pulse", "discord-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(Path.GetDirectoryName(log)!);
            try
            {
                for (int attempt = 0; attempt < 3; attempt++)
                {
                    var (h, fps) = DiscordPlan(kbps);
                    string x264 = $"-c:v libx264 -preset faster -threads {EncodeThreads} -b:v {kbps}k -maxrate {kbps * 3 / 2}k -bufsize {kbps * 2}k -pix_fmt yuv420p -x264-params aq-mode=3 -passlogfile \"{log}\"";
                    string input = $"-hide_banner -loglevel error -y -hwaccel auto {cut} -i \"{clip}\" {OverlayInput(burn)} {VideoArgs(burn, h, aspect, fps)}";
                    var (c1, e1) = await Ffmpeg.Run($"{input} {x264} -pass 1 -an -f null NUL", secs, f => progress?.Invoke(f * 0.4), ct, background: true);
                    if (c1 != 0) throw new InvalidOperationException("Making the Discord copy didn't work: " + e1.Trim());
                    var (code, err) = await Ffmpeg.Run($"{input} {x264} -pass 2 {audio} -movflags +faststart \"{dest}\"", secs, f => progress?.Invoke(0.4 + f * 0.6), ct, background: true);
                    if (code != 0) throw new InvalidOperationException("Making the Discord copy didn't work: " + err.Trim());
                    used = "x264";
                    if (new FileInfo(dest).Length <= DiscordLimitBytes) break;
                    kbps = kbps * 85 / 100;
                }
            }
            finally
            {
                foreach (var f in Directory.EnumerateFiles(Path.GetDirectoryName(log)!, Path.GetFileName(log) + "*")) try { File.Delete(f); } catch { }
            }
        }
        // How long it took and how fast it ran, so a slow copy can be looked into.
        TweakEngine.AddLog("clips", $"Discord copy: {secs:0.#} s of clip in {clock.Elapsed.TotalSeconds:0.#} s with {used} ({Ffmpeg.LastSpeed ?? "?"} speed), {new FileInfo(dest).Length / 1048576.0:0.0} MB");
        cache[clip] = new[] { key, dest };
        SaveDiscordCopies(cache);
        return dest;
    }

    /// <summary>
    /// Size and frame rate for a Discord copy at this video bitrate. It stays 1080p as long as it can look sharp:
    /// when there isn't room for 60 sharp frames a second (a 30-second clip has about 2.4 Mb/s), it keeps 1080p at
    /// 30 FPS, so every frame gets twice the detail, instead of dropping to a soft 720p. Only very long clips go smaller.
    /// </summary>
    /// <summary>
    /// The graphics card's H.264 encoder at its best quality for a small file, as an FFmpeg option string with {0}
    /// the bitrate, {1} the peak and {2} the buffer (kb/s); null for a card it doesn't know.
    /// </summary>
    internal static string DiscordGpu(Encoder e) => e.Vendor switch
    {
        "NVIDIA" => $"-c:v {H264Of(e)} -preset p7 -tune hq -rc vbr -multipass fullres -b:v {{0}}k -maxrate {{1}}k -bufsize {{2}}k -spatial-aq 1 -aq-strength 8 -rc-lookahead 32 -bf 2",
        "AMD" => $"-c:v {H264Of(e)} -usage transcoding -quality quality -rc vbr_peak -b:v {{0}}k -maxrate {{1}}k -bufsize {{2}}k",
        "Intel" => $"-c:v {H264Of(e)} -preset veryslow -look_ahead 1 -b:v {{0}}k -maxrate {{1}}k -bufsize {{2}}k",
        _ => null,
    };

    /// <summary>Encoder threads for copies made on the processor: all but two cores, so the PC keeps some for you.</summary>
    internal static int EncodeThreads => Math.Max(2, Environment.ProcessorCount - 2);

    internal static (int Height, int Fps) DiscordPlan(int kbps) =>
        kbps >= 3500 ? (1080, 60) : kbps >= 1500 ? (1080, 30) : kbps >= 800 ? (720, 30) : (480, 30);

    /// <summary>True when the last <see cref="ForDiscord"/> handed back a copy made earlier instead of making one.</summary>
    public static bool LastDiscordReused { get; private set; }

    static string DiscordCopiesFile => System.IO.Path.Combine(TweakEngine.DataDir, "clips", "discord-copies.json");
    static readonly object DiscordGate = new();

    /// <summary>Clip path → [what was asked for, the copy's path].</summary>
    static Dictionary<string, string[]> DiscordCopies()
    {
        lock (DiscordGate)
        {
            try
            {
                if (File.Exists(DiscordCopiesFile))
                    return System.Text.Json.JsonSerializer.Deserialize<Dictionary<string, string[]>>(File.ReadAllText(DiscordCopiesFile)) is { } d
                        ? new Dictionary<string, string[]>(d.Where(kv => File.Exists(kv.Key)), StringComparer.OrdinalIgnoreCase) : new(StringComparer.OrdinalIgnoreCase);
            }
            catch { }
            return new(StringComparer.OrdinalIgnoreCase);
        }
    }

    static void SaveDiscordCopies(Dictionary<string, string[]> d)
    {
        lock (DiscordGate)
        {
            try
            {
                Directory.CreateDirectory(System.IO.Path.GetDirectoryName(DiscordCopiesFile)!);
                File.WriteAllText(DiscordCopiesFile, System.Text.Json.JsonSerializer.Serialize(d));
            }
            catch { }
        }
    }

    /// <summary>"Clip (Discord).mp4", or the next free name when a file of that name isn't one Pulse made.</summary>
    static string DiscordName(string clip)
    {
        var dir = System.IO.Path.GetDirectoryName(clip)!;
        var path = System.IO.Path.Combine(dir, System.IO.Path.GetFileNameWithoutExtension(clip) + " (Discord).mp4");
        return File.Exists(path) ? Sibling(clip, "Discord") : path;
    }

    internal static string H264Of(Encoder e) => e.Codec == "h264" ? e.Name : "h264_" + e.Name[(e.Name.IndexOf('_') + 1)..];

    static string Sibling(string clip, string tag, string ext = ".mp4")
    {
        var dir = System.IO.Path.GetDirectoryName(clip)!;
        // Made from a clip that's still waiting in Vanta: what you make is something you're saving, so it goes in your
        // clips folder (in the game's folder) like a saved clip.
        var s = TweakEngine.State?.Clips;
        if (s != null && SameFolder(dir, ClipSettings.UnsavedFolder) && !SameFolder(dir, s.ClipsFolder))
        {
            dir = System.IO.Path.Combine(s.ClipsFolder, GameFolderName(ClipFile.GameOf(System.IO.Path.GetFileNameWithoutExtension(clip))));
            Directory.CreateDirectory(dir);
        }
        var name = System.IO.Path.GetFileNameWithoutExtension(clip) + $" ({tag})";
        var path = System.IO.Path.Combine(dir, name + ext);
        for (int i = 2; File.Exists(path); i++) path = System.IO.Path.Combine(dir, $"{name} {i}{ext}");
        return path;
    }

    static string Secs(double v) => v.ToString("0.###", CultureInfo.InvariantCulture);

    /// <summary>FFmpeg filter that crops the middle of the picture to 9:16 and sizes it 1080×1920 (TikTok, Shorts, Reels).</summary>
    internal const string VerticalFilter = SquarePixels + ",crop=trunc(ih*9/16/2)*2:ih,scale=1080:1920:flags=lanczos,setsar=1";

    /// <summary>A vertical 9:16 copy of the selection for TikTok, YouTube Shorts and Reels (the middle of the screen).</summary>
    public static async Task<string> Vertical(string clip, double from, double to, Encoder e, CancellationToken ct = default)
    {
        if (to - from < 0.5) throw new InvalidOperationException("Pick at least half a second to keep.");
        var dest = Sibling(clip, "vertical");
        var codec = e.Hardware ? $"-c:v {H264Of(e)} -b:v 12M -maxrate 16M -bufsize 24M" : "-c:v libx264 -preset veryfast -crf 20";
        var (code, err) = await Ffmpeg.Run($"-hide_banner -loglevel error -y -ss {Secs(from)} -i \"{clip}\" -t {Secs(to - from)} -map 0:v:0 -vf \"{VerticalFilter}\" {codec} -pix_fmt yuv420p {AudioArgs(0)} -movflags +faststart \"{dest}\"", ct);
        if (code != 0) throw new InvalidOperationException("Making the vertical copy didn't work: " + err.Trim());
        return dest;
    }

    /// <summary>FFmpeg audio filter for a speed (atempo takes 0.5–2 per step, so slower speeds chain two).</summary>
    internal static string Tempo(double speed) => speed >= 0.5 ? $"atempo={speed.ToString("0.###", CultureInfo.InvariantCulture)}"
        : $"atempo=0.5,atempo={(speed / 0.5).ToString("0.###", CultureInfo.InvariantCulture)}";

    /// <summary>A slow-motion copy of the selection (0.25–0.75×), sound slowed to match without changing its pitch.</summary>
    public static async Task<string> SlowMotion(string clip, double from, double to, Encoder e, double speed = 0.5, CancellationToken ct = default)
    {
        if (to - from < 0.3) throw new InvalidOperationException("Pick at least half a second to keep.");
        speed = Math.Clamp(speed, 0.25, 0.75);
        var dest = Sibling(clip, "slow motion");
        var pts = (1 / speed).ToString("0.###", CultureInfo.InvariantCulture);
        var codec = e.Hardware ? $"-c:v {H264Of(e)} -b:v 20M -maxrate 30M -bufsize 40M" : "-c:v libx264 -preset veryfast -crf 19";
        var (code, err) = await Ffmpeg.Run($"-hide_banner -loglevel error -y -ss {Secs(from)} -i \"{clip}\" -t {Secs(to - from)} -map 0:v:0 -map 0:a:0? -vf \"{SquarePixels},setpts={pts}*PTS\" -af \"{Tempo(speed)}\" {codec} -pix_fmt yuv420p -c:a aac -b:a 192k -movflags +faststart \"{dest}\"", ct);
        if (code != 0) throw new InvalidOperationException("Making the slow-motion copy didn't work: " + err.Trim());
        return dest;
    }

    /// <summary>A GIF of the selection (up to 15 seconds, 480 wide, 15 fps, with its own color palette so it looks clean).</summary>
    public static async Task<string> Gif(string clip, double from, double to, CancellationToken ct = default)
    {
        to = Math.Min(to, from + 15);
        if (to - from < 0.3) throw new InvalidOperationException("Pick at least half a second to keep.");
        var dest = Sibling(clip, "GIF", ".gif");
        var vf = $"{SquarePixels},fps=15,scale=480:-2:flags=lanczos,split[a][b];[a]palettegen=stats_mode=diff[p];[b][p]paletteuse=dither=bayer:bayer_scale=4";
        var (code, err) = await Ffmpeg.Run($"-hide_banner -loglevel error -y -ss {Secs(from)} -t {Secs(to - from)} -i \"{clip}\" -filter_complex \"{vf}\" -loop 0 \"{dest}\"", ct);
        if (code != 0) throw new InvalidOperationException("Making the GIF didn't work: " + err.Trim());
        return dest;
    }

    /// <summary>Saves the frame at <paramref name="at"/> seconds as a full-size PNG next to the clip.</summary>
    public static async Task<string> Frame(string clip, double at, CancellationToken ct = default)
    {
        var dest = Sibling(clip, "frame " + TimeSpan.FromSeconds(at).ToString(@"m\.ss"), ".png");
        var (code, err) = await Ffmpeg.Run($"-hide_banner -loglevel error -y -ss {Secs(Math.Max(0, at))} -i \"{clip}\" -frames:v 1 -vf \"{SquarePixels}\" \"{dest}\"", ct);
        if (code != 0 || !File.Exists(dest)) throw new InvalidOperationException("Saving the picture didn't work: " + err.Trim());
        return dest;
    }
}
