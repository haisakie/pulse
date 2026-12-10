using System.IO;
using System.Net;
using System.Windows;
using Pulse.Core;
using Pulse.Core.Clips;
using Pulse.Core.Phone;

namespace Pulse.Ui;

/// <summary>
/// Runs the phone companion while it's turned on (Clips page → Phone): the server, the pairing code, the paired
/// phones, Windows Firewall, and what a phone may do (see and manage your clips, and work as a remote for the replay).
/// </summary>
public static class PhoneService
{
    static ClipSettings S => TweakEngine.State.Clips ??= new ClipSettings();
    static PhoneServer _server;
    static bool _hooked;

    public static bool Running => _server?.Running == true;
    public static int Port => _server?.Port ?? 0;
    /// <summary>Why it isn't working, when it was turned on.</summary>
    public static string Problem { get; private set; }
    /// <summary>This PC's addresses on home networks (best first).</summary>
    public static List<PhoneServer.Lan> Lans { get; private set; } = new();
    /// <summary>The address in the pairing code.</summary>
    public static IPAddress Address =>
        Lans.FirstOrDefault(l => l.Address.ToString() == S.PhoneAddress)?.Address ?? Lans.FirstOrDefault()?.Address;
    public static string Code => _server?.CurrentCode();
    public static DateTime CodeExpires => _server?.CodeExpires ?? default;
    /// <summary>The link in the pairing code, or null.</summary>
    public static string PairUrl => Running && Address is { } a ? PhoneServer.PairUrl(a, Port, _server.CurrentCode()) : null;
    /// <summary>The address to type, for a phone that can't scan ("192.168.1.23:8787").</summary>
    public static string TypeAddress => Running && Address is { } a ? $"{a}:{Port}" : null;
    /// <summary>Phones with the page open right now.</summary>
    public static int Connected => _server?.Connected ?? 0;
    public static IReadOnlyList<PhoneDevice> Devices => S.PhoneDevices;
    /// <summary>Windows Firewall as last read.</summary>
    public static PhoneFirewall.State Firewall { get; private set; }

    /// <summary>Anything on the Phone card changed (raised on any thread).</summary>
    public static event Action Changed;
    /// <summary>A phone starred or renamed a clip: the library shows it.</summary>
    public static event Action LibraryChanged;

    static string Exe => Environment.ProcessPath;

    static bool IsAdmin()
    {
        try
        {
            using var id = System.Security.Principal.WindowsIdentity.GetCurrent();
            return new System.Security.Principal.WindowsPrincipal(id).IsInRole(System.Security.Principal.WindowsBuiltInRole.Administrator);
        }
        catch { return false; }
    }

    /// <summary>Starts or stops everything to match the setting. Call at start and when the setting changes.</summary>
    public static void Sync()
    {
        HookEvents();
        if (!S.PhoneEnabled)
        {
            bool was = _server != null;
            Stop();
            Problem = null;
            if (was && IsAdmin()) _ = Task.Run(PhoneFirewall.Remove);   // nothing left open when it's off
            Changed?.Invoke();
            return;
        }
        Lans = PhoneServer.LanAddresses();
        if (!Running)
        {
            try
            {
                var server = new PhoneServer(new Host());
                int port = server.Start(S.PhonePort is > 1024 and < 65000 ? S.PhonePort : 8787);
                server.Activity += () => Changed?.Invoke();
                _server = server;
                TweakEngine.AddLog("phone", $"Phone companion on port {port}");
            }
            catch (Exception ex)
            {
                Problem = ex.Message;
                TweakEngine.AddLog("phone", "Phone companion couldn't start: " + ex.Message);
                Changed?.Invoke();
                return;
            }
        }
        Problem = Lans.Count == 0 ? "This PC isn't on a home network right now (no Wi-Fi or cable to a router)." : null;
        Changed?.Invoke();
        _ = Task.Run(() => CheckFirewall(fix: true));
    }

    /// <summary>
    /// Reads Windows Firewall, and (when asked) adds Vanta's rule. Vanta runs with admin rights, so this needs no
    /// prompt. The blocking rules a cancelled Windows pop-up leaves behind are only removed when the user presses Fix.
    /// </summary>
    public static void CheckFirewall(bool fix)
    {
        try
        {
            var exe = Exe;
            var st = PhoneFirewall.Check(exe);
            if (fix && Running && !st.FirewallOff && !st.Allowed && IsAdmin() && PhoneFirewall.AllowIn(exe, S.PhonePort, S.PhonePort + 9))
            {
                TweakEngine.AddLog("phone", "Let paired phones through Windows Firewall (local network, private networks only)");
                st = PhoneFirewall.Check(exe);
            }
            Firewall = st;
        }
        catch { }
        Changed?.Invoke();
    }

    /// <summary>The Fix button: Vanta's rule, and no rule blocking Vanta. Returns a message, or null when all is well.</summary>
    public static string FixFirewall()
    {
        if (!IsAdmin()) return "Vanta needs to run as administrator to change Windows Firewall. Close it and open it again.";
        var exe = Exe;
        int removed = PhoneFirewall.RemoveBlocks(exe);
        if (removed > 0) TweakEngine.AddLog("phone", $"Removed {removed} Windows Firewall rule(s) that blocked Vanta");
        PhoneFirewall.AllowIn(exe, S.PhonePort, S.PhonePort + 9);
        CheckFirewall(fix: false);
        return Firewall is { Known: true, Open: false, PublicNetwork: false } ? "Windows Firewall still blocks it. Another firewall (from an antivirus) may be in the way." : null;
    }

    public static void SetAddress(string ip)
    {
        S.PhoneAddress = ip ?? "";
        TweakEngine.Save();
        Changed?.Invoke();
    }

    /// <summary>A new pairing code now (the old one stops working).</summary>
    public static void NewCode()
    {
        _server?.NewCode();
        Changed?.Invoke();
    }

    /// <summary>Signs one phone out: it has to pair again.</summary>
    public static void Remove(PhoneDevice d)
    {
        S.PhoneDevices.RemoveAll(x => x.Id == d.Id);
        TweakEngine.Save();
        Changed?.Invoke();
    }

    public static void Stop()
    {
        try { _server?.Dispose(); } catch { }
        _server = null;
    }

    /// <summary>What Clips does reaches open phone pages at once.</summary>
    static void HookEvents()
    {
        if (_hooked) return;
        _hooked = true;
        ClipsService.Changed += () => _server?.Notify("status");
        ClipsService.Saved += _ => { Host.Forget(); _server?.Notify("clips"); };
    }

    sealed class Host : IPhoneHost
    {
        static T OnUi<T>(Func<T> f) => Application.Current?.Dispatcher is { } d && !d.CheckAccess() ? d.Invoke(f) : f();
        static void OnUi(Action f) { if (Application.Current?.Dispatcher is { } d && !d.CheckAccess()) d.Invoke(f); else f(); }

        // Listing the folders for every picture the phone asks for would read the disk dozens of times a second.
        static List<ClipFile> _clips;
        static DateTime _listed;
        public static void Forget() => _clips = null;

        public List<ClipFile> Clips()
        {
            var c = _clips;
            if (c != null && DateTime.UtcNow - _listed < TimeSpan.FromSeconds(5)) return c;
            _clips = c = ClipLibrary.List(S);
            _listed = DateTime.UtcNow;
            return c;
        }

        public string Thumbnail(ClipFile clip)
        {
            var t = ClipLibrary.ThumbFor(clip.Path);
            return File.Exists(t) ? t : clip.Thumbnail;
        }

        public object Status() => OnUi(() =>
        {
            var state = ClipsService.State;
            string text = state switch
            {
                ClipsState.Recording => ClipsService.Game is { } g ? Loc.F("Recording {0}", g) : Loc.T("Recording"),
                ClipsState.WaitingForGame => Loc.T("Waiting for a game"),
                ClipsState.Problem => Loc.T("Clips needs attention"),
                ClipsState.NeedsSetup => Loc.T("Clips isn't set up"),
                _ => S.Enabled ? Loc.T("Starting…") : Loc.T("Clips is off"),
            };
            return new
            {
                text,
                recording = state == ClipsState.Recording,
                problem = state == ClipsState.Problem ? Loc.T(ClipsService.Problem) : null,
                enabled = S.Enabled,
                game = ClipsService.Game,
                replay = S.ReplaySeconds,
                lengths = PhoneLengths.For(S.ReplaySeconds),
                hotkey = ClipsService.HotkeyText(S.HotkeyModifiers, S.HotkeyKey),
                session = ClipsService.SessionActive,
                sessionSeconds = (int)ClipsService.SessionSeconds,
            };
        });

        public Task<string> SaveClip(int seconds) => OnUi(() => seconds <= 0 ? ClipsService.SaveClip() : ClipsService.SaveClip(Math.Min(seconds, S.ReplaySeconds)));
        public Task<string> SaveScreenshot() => OnUi(() => ClipsService.SaveScreenshot());

        public bool Bookmark() => OnUi(() =>
        {
            if (ClipsService.State != ClipsState.Recording) return false;
            ClipsService.Bookmark();
            return true;
        });

        public async Task<bool?> ToggleRecording()
        {
            var t = OnUi(() => ClipsService.State == ClipsState.Recording ? ClipsService.ToggleSession() : null);
            if (t == null) return null;
            await t;
            return OnUi(() => ClipsService.SessionActive);
        }

        public void SetFavorite(ClipFile clip, bool on) => OnUi(() =>
        {
            var name = Path.GetFileName(clip.Path);
            S.Favorites.RemoveAll(f => f.Equals(name, StringComparison.OrdinalIgnoreCase));
            if (on) S.Favorites.Add(name);
            TweakEngine.Save();
            Forget();
            LibraryChanged?.Invoke();
        });

        public void Rename(ClipFile clip, string name) => OnUi(() =>
        {
            var key = Path.GetFileNameWithoutExtension(clip.Path);
            if (string.IsNullOrWhiteSpace(name)) S.Names.Remove(key);
            else S.Names[key] = name.Trim();
            TweakEngine.Save();
            Forget();
            LibraryChanged?.Invoke();
        });

        public Task<string> Link(string clip) => QuickLink.LinkFor(clip);

        static byte[] _icon;
        public byte[] Icon => _icon ??= LoadIcon();

        static byte[] LoadIcon()
        {
            try
            {
                var res = Application.GetResourceStream(new Uri("pack://application:,,,/Assets/vanta-mark.png"));
                if (res == null) return null;
                using var s = res.Stream;
                using var ms = new MemoryStream();
                s.CopyTo(ms);
                return ms.ToArray();
            }
            catch { return null; }
        }

        /// <summary>
        /// A console capture sent from the phone: a picture goes to the Screenshots folder; a video to the clips
        /// folder as an MP4 (an iPhone's MOV or another format is repackaged, or converted if it has to be), named like
        /// Vanta's own clips ("PlayStation 5 2026-12-09 21-04-11.mp4") so it's filed under the console.
        /// </summary>
        public async Task<string> Import(string file, string originalName, string game, DateTime created)
        {
            game = System.Text.RegularExpressions.Regex.Replace(game ?? "", @"[\\/:*?""<>|\x00-\x1f]", "").Trim();
            if (game.Length > 40) game = game[..40].Trim();
            if (game.Length == 0) game = "Console";
            var (clipsFolder, shotsFolder) = OnUi(() => (S.ClipsFolder, S.ScreenshotsFolder));
            bool picture = PhoneServer.KindOf(originalName) == "image";
            string dest;
            if (picture)
            {
                Directory.CreateDirectory(shotsFolder);
                dest = ClipImport.TargetName(shotsFolder, new ImportCandidate(file, game, created, 0));
                File.Move(file, dest);
            }
            else
            {
                Directory.CreateDirectory(clipsFolder);
                dest = ClipImport.TargetName(clipsFolder, new ImportCandidate(Path.ChangeExtension(file, ".mp4"), game, created, 0));
                if (Path.GetExtension(file).Equals(".mp4", StringComparison.OrdinalIgnoreCase)) File.Move(file, dest);
                else
                {
                    if (!Ffmpeg.Installed) throw new InvalidOperationException(Loc.T("Turn on Clips in Vanta first: it uses its recorder to bring in phone videos."));
                    // Same picture and sound in an MP4 (seconds, no quality lost); converted only if that can't work.
                    var (code, _) = await Ffmpeg.Run($"-hide_banner -loglevel error -y -i \"{file}\" -map 0:v:0 -map 0:a? -c copy -movflags +faststart \"{dest}\"", default, 600_000, background: true);
                    if (code != 0 || !File.Exists(dest))
                    {
                        try { File.Delete(dest); } catch { }
                        var (code2, err) = await Ffmpeg.Run($"-hide_banner -loglevel error -y -i \"{file}\" -map 0:v:0 -map 0:a? -c:v libx264 -preset veryfast -crf 20 -pix_fmt yuv420p -c:a aac -b:a 192k -movflags +faststart \"{dest}\"", default, 3_600_000, background: true);
                        if (code2 != 0 || !File.Exists(dest)) throw new InvalidOperationException(Loc.T("Vanta couldn't read that video.") + " " + err.Trim());
                    }
                }
            }
            try { File.SetCreationTime(dest, created); File.SetLastWriteTime(dest, created); } catch { }
            OnUi(() =>
            {
                S.ImportedNames ??= new();
                S.ImportedNames.Add(Path.GetFileName(dest));
                TweakEngine.Save();
                TweakEngine.AddLog("phone", $"Imported {Path.GetFileName(dest)} from a phone");
            });
            if (!picture)
            {
                Forget();
                try { await ClipLibrary.MakeThumbnail(dest); } catch { }
                Forget();
                OnUi(() => LibraryChanged?.Invoke());
                _server?.Notify("clips");
            }
            return dest;
        }

        public IReadOnlyList<PhoneDevice> Devices() => OnUi(() => S.PhoneDevices.ToList());

        public void Paired(PhoneDevice device) => OnUi(() =>
        {
            S.PhoneDevices.Add(device);
            TweakEngine.Save();
            TweakEngine.AddLog("phone", "Paired " + device.Name);
            ClipToast.Show(Loc.T("Phone paired"), Loc.F("{0} can see your clips and save the replay now.", device.Name), true);
            Changed?.Invoke();
        });

        public void Seen(PhoneDevice device) => OnUi(() =>
        {
            var d = S.PhoneDevices.FirstOrDefault(x => x.Id == device.Id);
            if (d != null) { d.LastSeen = device.LastSeen; TweakEngine.Save(); }
            Changed?.Invoke();
        });

        public void Forget(PhoneDevice device) => OnUi(() =>
        {
            S.PhoneDevices.RemoveAll(x => x.Id == device.Id);
            TweakEngine.Save();
            Changed?.Invoke();
        });
    }
}
