using System.IO;
using System.Runtime.InteropServices;
using Pulse.Ui;

namespace Pulse.Core.Declutter;

/// <summary>One file or folder at the top of Desktop, Documents, Downloads, Pictures, Videos or Music.</summary>
public class PersonalItem : Observable
{
    public string Path { get; init; }
    public string Name => System.IO.Path.GetFileName(Path);
    public string Folder { get; init; }
    public bool IsFolder { get; init; }
    public long Size { get; set; }
    public DateTime Modified { get; init; }
    /// <summary>Never removed here (Vanta's clips, or a kept app's own folder), with why.</summary>
    public string KeptBecause { get; set; } = "";
    bool _remove;
    public bool Remove { get => _remove; set => Set(ref _remove, value); }
}

/// <summary>
/// Clean slate's "Your files": the top level of your Desktop, Documents, Downloads, Pictures, Videos and Music, so a
/// clean start can include them. Nothing is picked by default; picked items go to the Recycle Bin (never a permanent
/// delete, and Windows warns first if something is too big for the Recycle Bin). Vanta's clips folder always stays.
/// </summary>
public static class PersonalFiles
{
    public static readonly (string Name, Environment.SpecialFolder Folder)[] Places =
    {
        ("Desktop", Environment.SpecialFolder.DesktopDirectory),
        ("Documents", Environment.SpecialFolder.MyDocuments),
        ("Downloads", (Environment.SpecialFolder)(-1)),
        ("Pictures", Environment.SpecialFolder.MyPictures),
        ("Videos", Environment.SpecialFolder.MyVideos),
        ("Music", Environment.SpecialFolder.MyMusic),
    };

    public static string PathOf(string name, Environment.SpecialFolder f) =>
        name == "Downloads" ? DeclutterEngine.DownloadsFolder : Environment.GetFolderPath(f);

    /// <summary>True when the folder is synced by OneDrive (removing there removes it from the cloud too).</summary>
    public static bool InOneDrive(string path) => (path ?? "").Contains(@"\OneDrive", StringComparison.OrdinalIgnoreCase);

    /// <summary>Everything at the top of each place, biggest first. Folder sizes are measured: call off the UI thread.</summary>
    public static List<PersonalItem> List(IEnumerable<string> keptApps)
    {
        var kept = keptApps.Where(k => !string.IsNullOrWhiteSpace(k) && k.Length >= 3).ToList();
        var clips = (TweakEngine.State.Clips ??= new Clips.ClipSettings()).ClipsFolder.TrimEnd('\\');
        var list = new List<PersonalItem>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (name, f) in Places)
        {
            string root;
            try { root = PathOf(name, f); } catch { continue; }
            if (string.IsNullOrEmpty(root) || !Directory.Exists(root) || !seen.Add(root)) continue;
            IEnumerable<string> entries;
            try { entries = Directory.EnumerateFileSystemEntries(root).ToList(); } catch { continue; }
            foreach (var e in entries)
            {
                try
                {
                    var attr = File.GetAttributes(e);
                    if ((attr & (FileAttributes.Hidden | FileAttributes.System)) != 0) continue;
                    if (Path.GetFileName(e).Equals("desktop.ini", StringComparison.OrdinalIgnoreCase)) continue;
                    bool dir = (attr & FileAttributes.Directory) != 0;
                    var item = new PersonalItem
                    {
                        Path = e, Folder = name, IsFolder = dir,
                        Modified = dir ? Directory.GetLastWriteTime(e) : File.GetLastWriteTime(e),
                        Size = dir ? DeclutterEngine.FolderSize(e) : new FileInfo(e).Length,
                    };
                    var full = e.TrimEnd('\\');
                    if (full.Equals(clips, StringComparison.OrdinalIgnoreCase) || CleanSlate.Under(clips, full))
                        item.KeptBecause = "Your Vanta clips";
                    else if (kept.FirstOrDefault(k => item.Name.Contains(k, StringComparison.OrdinalIgnoreCase) || k.Contains(item.Name, StringComparison.OrdinalIgnoreCase) && item.Name.Length >= 4) is string app)
                        item.KeptBecause = $"Belongs to {app}, which you keep";
                    list.Add(item);
                }
                catch { }
            }
        }
        return list;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct SHFILEOPSTRUCT
    {
        public IntPtr hwnd;
        public uint wFunc;
        [MarshalAs(UnmanagedType.LPWStr)] public string pFrom;
        [MarshalAs(UnmanagedType.LPWStr)] public string pTo;
        public ushort fFlags;
        public int fAnyOperationsAborted;
        public IntPtr hNameMappings;
        [MarshalAs(UnmanagedType.LPWStr)] public string lpszProgressTitle;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    static extern int SHFileOperation(ref SHFILEOPSTRUCT op);

    const uint FO_DELETE = 3;
    // Undoable (Recycle Bin), no "are you sure" per item, no error pop-ups, but Windows still warns before anything
    // too big for the Recycle Bin would be deleted for good.
    const ushort FOF_NOCONFIRMATION = 0x10, FOF_ALLOWUNDO = 0x40, FOF_NOERRORUI = 0x400, FOF_WANTNUKEWARNING = 0x4000;

    /// <summary>Sends the picked items to the Recycle Bin, one at a time. Returns (moved, bytes, failed names).</summary>
    public static Task<(int moved, long bytes, List<string> failed)> RecycleAsync(IEnumerable<PersonalItem> items, IProgress<string> progress)
    {
        var list = items.Where(i => i.Remove && i.KeptBecause.Length == 0).ToList();
        var done = new TaskCompletionSource<(int, long, List<string>)>();
        var th = new Thread(() =>
        {
            int moved = 0; long bytes = 0; var failed = new List<string>();
            for (int n = 0; n < list.Count; n++)
            {
                var it = list[n];
                progress?.Report($"Moving {it.Name} to the Recycle Bin ({n + 1} of {list.Count})");
                try
                {
                    var op = new SHFILEOPSTRUCT { wFunc = FO_DELETE, pFrom = it.Path + "\0\0", fFlags = (ushort)(FOF_ALLOWUNDO | FOF_NOCONFIRMATION | FOF_NOERRORUI | FOF_WANTNUKEWARNING) };
                    bool ok = SHFileOperation(ref op) == 0 && op.fAnyOperationsAborted == 0 && !File.Exists(it.Path) && !Directory.Exists(it.Path);
                    if (ok) { moved++; bytes += it.Size; } else failed.Add(it.Name);
                }
                catch { failed.Add(it.Name); }
            }
            if (moved > 0) TweakEngine.AddLog("clean", $"Clean slate: moved {moved} of your files and folders ({Format.Bytes(bytes)}) to the Recycle Bin");
            done.SetResult((moved, bytes, failed));
        }) { IsBackground = true };
        th.SetApartmentState(ApartmentState.STA);
        th.Start();
        return done.Task;
    }
}
