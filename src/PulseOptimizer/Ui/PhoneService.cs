using System.IO;
using System.Net;
using System.Windows;
using Pulse.Core;
using Pulse.Core.Clips;
using Pulse.Core.Phone;

namespace Pulse.Ui;

/// <summary>
/// Runs the phone companion while it's turned on (Clips page → Phone): the server, the pairing code, and what the
/// phone may do (see your clips, save the replay, take a screenshot, make a link).
/// </summary>
public static class PhoneService
{
    static ClipSettings S => TweakEngine.State.Clips ??= new ClipSettings();
    static PhoneServer _server;

    public static bool Running => _server?.Running == true;
    public static int Port => _server?.Port ?? 0;
    /// <summary>Why it isn't running, when it was turned on.</summary>
    public static string Problem { get; private set; }
    /// <summary>This PC's address on the home network, when it has one.</summary>
    public static IPAddress Address { get; private set; }
    /// <summary>The link in the pairing code, or null.</summary>
    public static string PairUrl => Running && Address != null ? PhoneServer.PairUrl(Address, Port, S.PhoneKey) : null;

    public static event Action Changed;

    /// <summary>Starts or stops the server to match the setting. Call at start and when the setting changes.</summary>
    public static void Sync()
    {
        bool want = S.PhoneEnabled;
        if (!want)
        {
            Stop();
            Problem = null;
            Changed?.Invoke();
            return;
        }
        if (string.IsNullOrEmpty(S.PhoneKey)) { S.PhoneKey = PhoneServer.NewKey(); TweakEngine.Save(); }
        Address = PhoneServer.LanAddress();
        if (Running) { Changed?.Invoke(); return; }
        try
        {
            var server = new PhoneServer(new Host(), S.PhoneKey);
            int port = server.Start(S.PhonePort > 1024 ? S.PhonePort : 8787);
            _server = server;
            Problem = Address == null ? "This PC isn't on a home network right now (no Wi-Fi or cable with a router)." : null;
            TweakEngine.AddLog("phone", $"Phone companion on port {port}");
        }
        catch (Exception ex)
        {
            Problem = ex.Message;
            TweakEngine.AddLog("phone", "Phone companion couldn't start: " + ex.Message);
        }
        Changed?.Invoke();
    }

    /// <summary>A new pairing code: phones paired before have to scan again.</summary>
    public static void NewKey()
    {
        S.PhoneKey = PhoneServer.NewKey();
        TweakEngine.Save();
        Stop();
        Sync();
    }

    public static void Stop()
    {
        try { _server?.Dispose(); } catch { }
        _server = null;
    }

    sealed class Host : IPhoneHost
    {
        static T OnUi<T>(Func<T> f) => Application.Current?.Dispatcher is { } d && !d.CheckAccess() ? d.Invoke(f) : f();

        // Listing the folders for every picture the phone asks for would read the disk dozens of times a second.
        static List<ClipFile> _clips;
        static DateTime _listed;
        public List<ClipFile> Clips()
        {
            var c = _clips;
            if (c != null && DateTime.UtcNow - _listed < TimeSpan.FromSeconds(4)) return c;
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
                replay = S.ReplaySeconds,
                hotkey = ClipsService.HotkeyText(S.HotkeyModifiers, S.HotkeyKey),
                console = S.RecordsConsole(),
            };
        });

        public Task<string> SaveClip() => OnUi(() => ClipsService.SaveClip());
        public Task<string> SaveScreenshot() => OnUi(() => ClipsService.SaveScreenshot());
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
    }
}
