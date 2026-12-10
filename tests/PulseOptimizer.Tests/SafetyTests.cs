using System.Text.RegularExpressions;
using Xunit;

namespace PulseOptimizer.Tests;

/// <summary>
/// These tests read Pulse's own source code and fail the build if it ever breaks its promises:
/// no uploading data, no hidden downloads, no deleting outside the cleanup page, no touching game processes.
/// </summary>
public class SafetyTests
{
    static void AssertNotUsed(string pattern, string why, params string[] allowedFiles)
    {
        var rx = new Regex(pattern);
        foreach (var file in Repo.SourceFiles())
        {
            if (allowedFiles.Contains(Path.GetFileName(file))) continue;
            var lines = File.ReadAllLines(file);
            for (int i = 0; i < lines.Length; i++)
            {
                var line = lines[i].Trim();
                if (line.StartsWith("//")) continue;
                Assert.False(rx.IsMatch(line), $"{Path.GetFileName(file)} line {i + 1}: {why}\n{line}");
            }
        }
    }

    [Fact]
    public void Has_no_network_code() =>
        AssertNotUsed(@"\b(HttpClient|WebClient|WebRequest|TcpClient|UdpClient|Socket|ClientWebSocket)\b",
            "Pulse never sends anything, and only downloads from its own GitHub releases: the opt-in Clips download of " +
            "FFmpeg (Ffmpeg.cs) and the update check and install (Updater.cs). The lag checks only send pings (NetworkCheck.cs). " +
            "Vanta accounts sign in with Discord through Vanta's own clip server (Account.cs). Match recaps read the games' own data: League's Live Client API on 127.0.0.1 (LeagueLive.cs), Rocket League's Stats API WebSocket on 127.0.0.1 (RocketLeagueLive.cs) and, for VALORANT, " +
            "your own last match from Riot with the Riot Client's local login (ValorantMatches.cs), plus the opt-in live lobby " +
            "(the players in your current match and their ranks, from Riot the same way: ValorantLobby.cs). The PC guide downloads " +
            "its latest prices and news from Pulse's own website (GuideLive.cs). The VALORANT store reads your own store from Riot " +
            "the same way, with skin names and pictures from valorant-api.com (ValorantStore.cs). The driver check asks " +
            "NVIDIA's public driver lookup for the newest Game Ready version (DriverCheck.cs). The speed test downloads and uploads " +
            "random filler to Cloudflare's public speed-test servers (SpeedTest.cs). The Mouse page downloads device pictures " +
            "from OpenMouse's image server, only from img.openmouse.app and openmouse.app (DeviceArt.cs). The Brawlhalla page reads " +
            "public player stats and leaderboards from Brawlhalla's official API at api.brawlhalla.com, portraits of legends newer than the " +
            "build from brawlhalla.wiki.gg, and Steam's public profile page (steamcommunity.com, ?xml=1) to turn a Steam link into a name (BrawlhallaApi.cs). " +
            "Share link uploads the one clip the user chose to Pulse's own clip server (AppInfo.ClipLinks), only when they click it and after saying it's public, or, with the opt-in Have links ready, their newest clip after a game closes, taken down if not copied in 3 hours (ClipLinks.cs, InstantLinks.cs). " +
            "The Deadlock page reads GameBanana's public Deadlock mod list and downloads the mods the user picks, only from gamebanana.com (GameBanana.cs), " +
            "and reads public hero and build win rates from deadlock-api.com (DeadlockBuilds.cs). " +
            "The VALORANT tracker can look a Riot ID up without the Riot Client, through Vanta's own server or, with the user's own key, the HenrikDev API (api.henrikdev.xyz) (ValorantWeb.cs). " +
            "The opt-in phone companion listens on the home network for the user's own paired phone (a random key in the pairing code) and answers only devices on the local network; it sends nothing anywhere (PhoneServer.cs)",
            "PhoneServer.cs", "ValorantWeb.cs", "GameBanana.cs", "DeadlockBuilds.cs", "Ffmpeg.cs", "Updater.cs", "LeagueLive.cs", "RocketLeagueLive.cs", "ValorantMatches.cs", "ValorantLobby.cs", "GuideLive.cs", "ValorantStore.cs", "DriverCheck.cs", "ValorantSearch.cs", "SpeedTest.cs", "DeviceArt.cs", "BrawlhallaApi.cs", "ClipLinks.cs", "Account.cs", "ServerPing.cs", "PadViewer.cs");

    [Fact]
    public void Deadlock_builds_only_read_deadlock_api()
    {
        var src = File.ReadAllText(Repo.SourceFiles().Single(f => Path.GetFileName(f) == "DeadlockBuilds.cs"));
        var urls = Regex.Matches(src, @"https?://[^\s""{]+").Select(m => m.Value).Distinct().ToList();
        Assert.Equal(new[] { "https://api.deadlock-api.com" }, urls);
        Assert.DoesNotContain("PostAsync", src);
        Assert.DoesNotContain("PutAsync", src);
        Assert.DoesNotContain("HttpMethod.Post", src);
    }

    [Fact]
    public void Deadlock_mods_only_come_from_GameBanana()
    {
        var src = File.ReadAllText(Repo.SourceFiles().Single(f => Path.GetFileName(f) == "GameBanana.cs"));
        var urls = Regex.Matches(src, @"https?://[^\s""{]+").Select(m => m.Value).Distinct().ToList();
        Assert.All(urls, u => Assert.Matches(@"^https://(gamebanana\.com/(apiv11/|dl/|mods/)?|images\.gamebanana\.com/|github\.com/haisakie/pulse\)?)", u));
        Assert.DoesNotContain("PostAsync", src);
        Assert.DoesNotContain("PutAsync", src);
        Assert.DoesNotContain("HttpMethod.Post", src);
    }

    [Fact]
    public void Player_search_only_reads_from_the_Riot_Client_and_Riot()
    {
        var src = File.ReadAllText(Repo.SourceFiles().Single(f => Path.GetFileName(f) == "ValorantSearch.cs"));
        var urls = Regex.Matches(src, @"https?://[^\s""]+").Select(m => m.Value).Distinct().ToList();
        Assert.All(urls, u => Assert.Matches(@"^https://(pd\.\{s\.Shard\}\.a\.pvp\.net/(match-history|match-details)/|api\.account\.riotgames\.com/aliases/)", u));
        Assert.DoesNotContain("HttpMethod.Post", src);
        Assert.DoesNotContain("HttpMethod.Put", src);
        Assert.DoesNotContain("PostAsync", src);
        Assert.DoesNotContain("PutAsync", src);
    }

    [Fact]
    public void The_store_only_reads_your_store_and_skin_pictures()
    {
        var src = File.ReadAllText(Repo.SourceFiles().Single(f => Path.GetFileName(f) == "ValorantStore.cs"));
        var urls = Regex.Matches(src, @"https?://[^\s""]+").Select(m => m.Value).Distinct().ToList();
        Assert.All(urls, u => Assert.Matches(@"^https://(pd\.\{s\.Shard\}\.a\.pvp\.net/store/|valorant-api\.com/v1/(bundles|weapons/skinlevels)/|valorant-api\.com/v1/weapons/skins$|media\.valorant-api\.com/)", u));
        // The one POST is the storefront read (Riot's store answers reads with POST); nothing is ever bought.
        Assert.Single(Regex.Matches(src, @"HttpMethod\.Post"));
        Assert.DoesNotContain("/order", src);
        Assert.DoesNotContain("PostAsync", src);
        Assert.DoesNotContain("PutAsync", src);
    }

    [Fact]
    public void The_speed_test_only_talks_to_Cloudflares_speed_test()
    {
        var src = File.ReadAllText(Repo.SourceFiles().Single(f => Path.GetFileName(f) == "SpeedTest.cs"));
        var urls = Regex.Matches(src, @"https?://[A-Za-z0-9./_-]+").Select(m => m.Value).Distinct().ToList();
        Assert.Equal(new[] { "https://speed.cloudflare.com" }, urls);
        var paths = Regex.Matches(src, @"\{Base\}(/[A-Za-z_]+)").Select(m => m.Groups[1].Value).Distinct().ToList();
        Assert.NotEmpty(paths);
        // __down / __up move test data; /meta is Cloudflare's read-only "who's testing" lookup (provider, IP, server city).
        Assert.All(paths, p => Assert.Matches("^/(__down|__up|meta)$", p));
    }

    [Fact]
    public void The_driver_check_only_asks_NVIDIAs_lookup()
    {
        var src = File.ReadAllText(Repo.SourceFiles().Single(f => Path.GetFileName(f) == "DriverCheck.cs"));
        var called = Regex.Matches(src, @"Get\w*Async\(([^,)]+)").Select(m => m.Groups[1].Value.Trim()).Distinct().ToList();
        Assert.Equal(new[] { "NvidiaLookup" }, called);
        Assert.Contains("https://gfwsl.geforce.com/", src);
        Assert.DoesNotContain("PostAsync", src);
        Assert.DoesNotContain("SendAsync", src);
    }

    [Fact]
    public void The_guide_only_downloads_from_Pulses_own_website()
    {
        var src = File.ReadAllText(Repo.SourceFiles().Single(f => Path.GetFileName(f) == "GuideLive.cs"));
        Assert.DoesNotMatch(@"https?://", src); // the address is built from AppInfo.Website
        Assert.Contains("AppInfo.Website", src);
        Assert.DoesNotContain("PostAsync", src);
        Assert.DoesNotContain("PutAsync", src);
        Assert.DoesNotContain("SendAsync", src);
    }

    [Fact]
    public void Updates_and_downloads_only_come_from_Pulses_own_repos()
    {
        var info = File.ReadAllText(Repo.SourceFiles().Single(f => Path.GetFileName(f) == "AppInfo.cs"));
        Assert.Matches(@"Repo = ""[A-Za-z0-9-]+/[A-Za-z0-9-]+""", info);
        Assert.Contains(@"OldRepo = ""PulseOptimizer-app/PulseOptimizer""", info);
        foreach (var name in new[] { "Updater.cs", "Ffmpeg.cs" })
        {
            var src = File.ReadAllText(Repo.SourceFiles().Single(f => Path.GetFileName(f) == name));
            Assert.DoesNotMatch(@"github\.com/[A-Za-z]", src); // every GitHub URL is built from AppInfo's repos
        }
    }

    [Fact]
    public void The_web_tracker_only_talks_to_the_HenrikDev_API()
    {
        var src = File.ReadAllText(Repo.SourceFiles().Single(f => Path.GetFileName(f) == "ValorantWeb.cs"));
        var urls = Regex.Matches(src, @"https?://[^\s""]+").Select(m => m.Value).Distinct().ToList();
        Assert.All(urls, u => Assert.Matches(@"^https://(api|docs)\.henrikdev\.xyz$", u));
        Assert.Contains("AppInfo.ClipLinks", src);        // otherwise only Vanta's own server
    }

    [Fact]
    public void Match_recaps_only_talk_to_this_PC_and_Riot()
    {
        foreach (var name in new[] { "LeagueLive.cs", "ValorantMatches.cs", "ValorantLobby.cs", "GsiServer.cs" })
        {
            var src = File.ReadAllText(Repo.SourceFiles().Single(f => Path.GetFileName(f) == name));
            var urls = Regex.Matches(src, @"https?://[^\s""]+").Select(m => m.Value).Distinct().ToList();
            Assert.All(urls, u => Assert.Matches(@"^https?://(127\.0\.0\.1[:/]|(pd|shared)\.\{s\.Shard\}\.a\.pvp\.net/|glz-)", u));
            Assert.DoesNotContain("PostAsync", src);
            Assert.DoesNotContain("PutAsync", src);
        }
        // Rocket League: only the game's own WebSocket on this PC, and nothing is ever sent to it.
        var rl = File.ReadAllText(Repo.SourceFiles().Single(f => Path.GetFileName(f) == "RocketLeagueLive.cs"));
        Assert.All(Regex.Matches(rl, @"wss?://[^\s""]+").Select(m => m.Value), u => Assert.StartsWith("ws://127.0.0.1:", u));
        Assert.DoesNotContain("SendAsync", rl);
    }

    [Fact]
    public void The_only_download_is_FFmpeg_from_this_projects_own_releases()
    {
        var src = File.ReadAllText(Repo.SourceFiles().Single(f => Path.GetFileName(f) == "Ffmpeg.cs"));
        var urls = Regex.Matches(src, @"https?://[^\s""{}]+").Select(m => m.Value).Distinct().ToList();
        Assert.All(urls, u => Assert.StartsWith("https://github.com/", u));
        Assert.Contains("AppInfo.Repo", src);
        Assert.Contains("SHA256", src); // checked before use
        Assert.DoesNotContain("PostAsync", src);
        Assert.DoesNotContain("PutAsync", src);
    }

    [Fact]
    public void Never_injects_into_or_reads_other_processes_memory()
    {
        AssertNotUsed(@"\b(OpenProcess|WriteProcessMemory|ReadProcessMemory|CreateRemoteThread|VirtualAllocEx)\b",
            "Pulse must never touch game or other processes' memory (anti-cheat safety)");
        // Hooks that load into other programs are never used. The exceptions are low-level hooks, which Windows runs
        // inside Pulse's own process: the mouse hook for button remaps and the keyboard hook for the Clips hotkeys.
        AssertNotUsed(@"\bSetWindowsHookEx\b", "Pulse must never load hooks into other programs (anti-cheat safety)", "ButtonRemap.cs", "HotkeyHook.cs");
    }

    [Fact]
    public void The_button_remap_hook_is_only_the_low_level_mouse_hook()
    {
        var src = File.ReadAllText(Repo.SourceFiles().Single(f => Path.GetFileName(f) == "ButtonRemap.cs"));
        Assert.Matches(@"const int WH_MOUSE_LL = 14;", src);
        Assert.Matches(@"SetWindowsHookEx\(WH_MOUSE_LL,", src);
        Assert.Single(System.Text.RegularExpressions.Regex.Matches(src, @"SetWindowsHookEx\((?!int )"));   // one call (not counting the declaration)
        Assert.DoesNotMatch(@"WH_KEYBOARD|WH_GETMESSAGE|WH_CALLWNDPROC|WH_CBT|WH_MOUSE\b|WH_DEBUG|WH_SHELL", src);
        // Input sent by programs is never remapped (no loops), and left/right click are never touched.
        Assert.Matches(@"LLMHF_INJECTED\) == 0", src);
        Assert.DoesNotMatch(@"WM_LBUTTON|WM_RBUTTON", src);
    }

    [Fact]
    public void Clip_links_only_talk_to_Pulses_own_server()
    {
        var src = File.ReadAllText(Repo.SourceFiles().Single(f => Path.GetFileName(f) == "ClipLinks.cs"));
        Assert.DoesNotMatch(@"""https?://", src);                 // no address of its own: only AppInfo.ClipLinks
        Assert.Matches(@"Server => \(TestServer \?\? AppInfo\.ClipLinks\)", src);
        // The stand-in address is for tests only: nothing in the app sets it.
        Assert.Matches(@"internal static string TestServer;", src);
        foreach (var f in Repo.SourceFiles())
            Assert.DoesNotMatch(@"TestServer\s*=[^=]", File.ReadAllText(f).Replace("internal static string TestServer;", ""));
    }

    [Fact]
    public void The_clips_hotkey_hook_only_listens()
    {
        var src = File.ReadAllText(Repo.SourceFiles().Single(f => Path.GetFileName(f) == "HotkeyHook.cs"));
        Assert.Matches(@"const int WH_KEYBOARD_LL = 13", src);
        Assert.Matches(@"SetWindowsHookEx\(WH_KEYBOARD_LL,", src);
        Assert.DoesNotMatch(@"WH_KEYBOARD\b|WH_GETMESSAGE|WH_CALLWNDPROC|WH_CBT|WH_DEBUG|WH_SHELL", src);
        // Every key goes on to the game (never swallowed), and nothing typed is kept or sent anywhere.
        Assert.Matches(@"return CallNextHookEx\(", src);
        Assert.DoesNotMatch(@"return \(IntPtr\)1|return new IntPtr\(1\)", src);
        Assert.DoesNotMatch(@"File\.|Http|Socket|StringBuilder", src);
    }

    [Fact]
    public void Only_the_cleaner_deletes_files() =>
        AssertNotUsed(@"\bFile\.Delete\(|\bDirectory\.Delete\(|\.Delete\(\)",
            "deleting files is only allowed in the cleanup engine (and Pulse's own temporary script/state files)",
            "Cleaner.cs", "Shell.cs", "AbTest.cs",
            "ClipLibrary.cs" /* the user's own clips, when they delete one or the storage limit is reached */,
            "Ffmpeg.cs" /* its own download */, "Install.cs" /* the downloaded Pulse.exe it just installed itself from (only a copy of Vanta, never newer) */, "ClipLinks.cs" /* its own temporary embed copy and card picture, after uploading them */, "StartMenu.cs" /* its own Start menu shortcut, when the user turns it off */, "StartupTask.cs" /* its own temporary task file, right after Task Scheduler reads it */, "Lineups.cs" /* the picture Pulse copied for a lineup the user deletes */, "ReplayRecorder.cs" /* its own temporary file */, "PhoneServer.cs" /* its own temporary copy of a file a paired phone sent, after it's filed */, "PhoneService.cs" /* its own half-made MP4 when repackaging a phone video failed, before converting it instead */, "TsRing.cs" /* its own temporary replay file, when the recorder stops, and ones a crashed Vanta left */, "AimRecorder.cs" /* its own saved mouse traces beyond the newest 60 runs */, "AimStats.cs" /* its own temporary copy of Aim Lab's score database */, "DeadlockVideo.cs" /* its own backup of Deadlock's video.txt, after Undo */, "DeadlockMods.cs" /* the mod files it wrote into Deadlock's addons folder (never others), and its own copy of a mod the user removes */, "BrawlhallaMods.cs" /* its own backup of a Brawlhalla file after putting the original back, and the copy of a mod the user removes, a look file being saved over, a shared picture that isn't a picture */);

    [Fact]
    public void Never_deletes_whole_registry_keys() =>
        AssertNotUsed(@"DeleteSubKeyTree|DeleteSubKey\(",
            "tweaks only change single values, which are backed up first. The one exception is Reg.ExportAndDeleteKey, " +
            "which only accepts a single leftover entry under Windows' Uninstall list and exports it to a .reg file first",
            "Reg.cs");

    [Theory]
    [InlineData(@"SOFTWARE\Microsoft\Windows\CurrentVersion")]
    [InlineData(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall")]
    [InlineData(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\Game\Sub")]
    [InlineData(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\..\Run")]
    [InlineData(@"SYSTEM\CurrentControlSet\Services\Something")]
    public void Key_removal_is_limited_to_one_uninstall_entry(string path) =>
        Assert.False(Pulse.Core.Reg.IsUninstallEntry(path));

    [Theory]
    [InlineData(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\Some Game_is1")]
    [InlineData(@"SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall\{1234}")]
    public void Uninstall_entries_are_allowed(string path) =>
        Assert.True(Pulse.Core.Reg.IsUninstallEntry(path));

    [Fact]
    public void Never_turns_off_Defender() =>
        AssertNotUsed(@"DisableRealtimeMonitoring|DisableAntiSpyware|Add-MpPreference\s+-Exclusion",
            "Pulse never weakens antivirus protection or adds exclusions");

    [Fact]
    public void Registry_writes_go_through_the_backup_helper() =>
        AssertNotUsed(@"\.SetValue\(|\.DeleteValue\(|CreateSubKey\(",
            "every registry change must go through Reg.cs, which is used by actions that back up first",
            "Reg.cs", "Controls.cs" /* WPF DependencyObject.SetValue, not the registry */,
            "MouseHost.cs" /* the script engine's globals, not the registry */);
}
