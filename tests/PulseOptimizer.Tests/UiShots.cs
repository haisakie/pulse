using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Xunit;
using Xunit.Abstractions;

namespace PulseOptimizer.Tests;

/// <summary>
/// The real main window on a real Windows desktop, page by page, saved as pictures so the look can be checked before a
/// release. Only with PULSE_UI_SHOTS set (the "UI screenshots" workflow); normal builds skip it.
/// </summary>
public class UiShots
{
    readonly ITestOutputHelper _out;
    public UiShots(ITestOutputHelper o) => _out = o;

    internal static void Pump(int ms)
    {
        var end = DateTime.UtcNow.AddMilliseconds(ms);
        while (DateTime.UtcNow < end)
        {
            var f = new DispatcherFrame();
            Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.Background, new Action(() => f.Continue = false));
            Dispatcher.PushFrame(f);
            Thread.Sleep(25);
        }
    }

    /// <summary>
    /// Lays the window's contents out at the full size (the build machine's screen is smaller than Pulse's window) and
    /// draws them over the window's own background, which isn't part of the contents.
    /// </summary>
    /// <summary>
    /// Like <see cref="Save"/>, for pages that size themselves from the window (Home): lays out once at the size, lets
    /// the window and the page fit to it (what SizeChanged does in the app), lays out again, then saves.
    /// </summary>
    internal static string SaveSized(Pulse.MainWindow win, FrameworkElement root, string path, int w, int h, string key = "home")
    {
        var flags = System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance;
        for (int i = 0; i < 2; i++)
        {
            root.Measure(new Size(w, h));
            root.Arrange(new Rect(0, 0, w, h));
            typeof(Pulse.MainWindow).GetMethod("LayoutContent", flags)?.Invoke(win, null);
            var cache = (System.Collections.IDictionary)typeof(Pulse.MainWindow).GetField("_pages", flags).GetValue(win);
            if (cache[key] is FrameworkElement page)
                page.GetType().GetMethod("Fit", flags, null, Type.EmptyTypes, null)?.Invoke(page, null);
            // Measure skips anything already measured at the same size, even after a child changed (the queue
            // that passes that on only runs in UpdateLayout, which would size the window to the screen): mark all.
            Invalidate(root);
        }
        Save(root, path, w, h);
        var rootGrid = (FrameworkElement)win.FindName("Root");
        return $"SIZED {w}x{h}: root {root.ActualWidth}x{root.ActualHeight}, Root {rootGrid?.ActualWidth}x{rootGrid?.ActualHeight}";
    }

    static void Invalidate(DependencyObject d)
    {
        if (d is UIElement u) { u.InvalidateMeasure(); u.InvalidateArrange(); }
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(d); i++) Invalidate(VisualTreeHelper.GetChild(d, i));
    }

    internal static void Save(FrameworkElement el, string path, int w, int h)
    {
        // No UpdateLayout here: it would lay the window out again at the (smaller) screen size.
        el.Measure(new Size(w, h));
        el.Arrange(new Rect(0, 0, w, h));
        var dv = new DrawingVisual();
        using (var dc = dv.RenderOpen())
        {
            dc.DrawRectangle((Brush)Application.Current.Resources["BgBrush"], null, new Rect(0, 0, w, h));
            dc.DrawRectangle(new VisualBrush(el) { Stretch = Stretch.None, AlignmentX = AlignmentX.Left, AlignmentY = AlignmentY.Top, ViewboxUnits = BrushMappingMode.Absolute, Viewbox = new Rect(0, 0, w, h), ViewportUnits = BrushMappingMode.Absolute, Viewport = new Rect(0, 0, w, h) }, null, new Rect(0, 0, w, h));
        }
        var rtb = new RenderTargetBitmap(w, h, 96, 96, PixelFormats.Pbgra32);
        rtb.Render(dv);
        var enc = new PngBitmapEncoder();
        enc.Frames.Add(BitmapFrame.Create(rtb));
        using var fs = File.Create(path);
        enc.Save(fs);
    }

    /// <summary>Ten short clips from FFmpeg's test pictures, named like real ones, in a folder Clips is pointed at.</summary>
    internal static string SeedClips(string ffmpeg, List<string> log)
    {
        var ffDir = Pulse.Core.Clips.Ffmpeg.Dir;
        Directory.CreateDirectory(ffDir);
        if (!File.Exists(Pulse.Core.Clips.Ffmpeg.Exe)) File.Copy(ffmpeg, Pulse.Core.Clips.Ffmpeg.Exe);
        var folder = Path.Combine(Path.GetTempPath(), "pulse-shots-clips");
        Directory.CreateDirectory(folder);
        var sources = new[] { "testsrc2", "mandelbrot", "smptehdbars", "life=s=1280x720:mold=10:ratio=0.1:death_color=#1a1a2a:life_color=#ff4655", "cellauto=s=1280x720:rule=110", "gradients=s=1280x720:c0=0x1d2b53:c1=0xff4655:speed=0.02", "testsrc", "rgbtestsrc", "mandelbrot=end_scale=0.01", "gradients=s=1280x720:c0=0x0e3b2e:c1=0xf5c451" };
        var games = new[] { "VALORANT", "VALORANT", "Roblox", "Fortnite", "Counter-Strike 2", "Roblox", "VALORANT", "Desktop", "Marvel Rivals", "Apex Legends" };
        string first = null;
        for (int i = 0; i < sources.Length; i++)
        {
            var when = DateTime.Now.AddHours(-i * 7 - 1);
            var path = Path.Combine(folder, $"{games[i]} {when:yyyy-MM-dd HH-mm-ss}.mp4");
            if (!File.Exists(path))
            {
                var src = sources[i].Contains("s=") ? sources[i] : sources[i] + "=s=1280x720";
                var psi = new System.Diagnostics.ProcessStartInfo(ffmpeg,
                    $"-hide_banner -loglevel error -y -f lavfi -i \"{src}:r=30\" -f lavfi -i \"sine=f={220 + i * 40}\" -t {6 + i % 4 * 3} -c:v libx264 -preset ultrafast -pix_fmt yuv420p -c:a aac -movflags +faststart \"{path}\"")
                { UseShellExecute = false, CreateNoWindow = true, RedirectStandardError = true };
                using var p = System.Diagnostics.Process.Start(psi)!;
                var err = p.StandardError.ReadToEnd();
                p.WaitForExit(60_000);
                if (p.ExitCode != 0) { log.Add($"seed {i}: {err.Trim()}"); continue; }
                File.SetCreationTime(path, when); File.SetLastWriteTime(path, when);
            }
            first ??= path;
            // Pictures for the cards (the Clips page makes them on a real PC; Home is shot before it's opened).
            try { var clip = path; Task.Run(() => Pulse.Core.Clips.ClipLibrary.MakeThumbnail(clip)).Wait(40_000); } catch { }
        }
        var c = Pulse.Core.TweakEngine.State.Clips;
        c.Enabled = true;
        c.Folder = folder;
        c.OnlyWhileGaming = true;
        c.Favorites = new List<string> { Path.GetFileName(first) };
        log.Add($"ok seeded {Directory.GetFiles(folder, "*.mp4").Length} clips");
        return first;
    }

    [Fact]
    public void Every_page()
    {
        var dir = Environment.GetEnvironmentVariable("PULSE_UI_SHOTS");
        if (string.IsNullOrEmpty(dir)) return;
        Directory.CreateDirectory(dir);
        var log = new List<string>();
        var th = new Thread(() =>
        {
            SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(Dispatcher.CurrentDispatcher));
            Dispatcher.CurrentDispatcher.UnhandledException += (_, e) => { log.Add("UI exception: " + e.Exception.GetType().Name + ": " + e.Exception.Message); e.Handled = true; };
            if (Application.Current == null)
            {
                var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
                app.Resources.MergedDictionaries.Add(new ResourceDictionary { Source = new Uri("pack://application:,,,/Pulse;component/Themes/Theme.xaml") });
            }
            // Built-in pictures (game covers) are found in Vanta's own assembly, as in the real app.
            try { Application.ResourceAssembly = typeof(Pulse.MainWindow).Assembly; } catch (Exception ex) { log.Add("note: resource assembly " + ex.Message); }
            const int W = 1280, H = 800;
            // One example play session, so Home's "Continue playing" hero has something to show.
            var rep = Pulse.Core.TweakEngine.State.Report ??= new Pulse.Core.Reports.ReportState();
            if (rep.Sessions.Count == 0)
                rep.Sessions.Add(new Pulse.Core.Reports.PlaySession { Game = "VALORANT", Start = DateTime.Now.AddHours(-3), End = DateTime.Now.AddHours(-2.2), Frames = 700_000, FrameSeconds = 2900, AvgFps = 241, Low1 = 188 });
            // With FFmpeg given (CI), a small library of real clips so the Clips page and its editor can be seen full.
            string firstClip = null;
            var ff = Environment.GetEnvironmentVariable("PULSE_FFMPEG_TEST");
            if (!string.IsNullOrEmpty(ff) && File.Exists(ff))
            {
                try { firstClip = SeedClips(ff, log); } catch (Exception ex) { log.Add("FAIL seed clips: " + ex.Message); }
            }
            Pulse.MainWindow win = null;
            try
            {
                win = new Pulse.MainWindow { Width = W, Height = H, Left = 0, Top = 0, WindowStartupLocation = WindowStartupLocation.Manual, ShowActivated = false };
                win.Show();
                Pump(4000);
                if (win.FindName("UpdateBar") is UIElement ub0) ub0.Visibility = Visibility.Collapsed;
                var root = (FrameworkElement)win.Content;
                Save(root, Path.Combine(dir, "00-first-open.png"), W, H);
                log.Add("ok first open");
                // What Vanta costs while it just sits open on Home: processor time over 20 seconds (all its threads,
                // drawing included: this machine draws in software) and memory. Compared before and after the redesign.
                try
                {
                    var p = System.Diagnostics.Process.GetCurrentProcess();
                    int layouts = 0;
                    EventHandler onLayout = (_, _) => layouts++;
                    win.LayoutUpdated += onLayout;
                    p.Refresh();
                    var cpu0 = p.TotalProcessorTime;
                    var clock = System.Diagnostics.Stopwatch.StartNew();
                    Pump(20000);
                    p.Refresh();
                    double secs = clock.Elapsed.TotalSeconds;
                    win.LayoutUpdated -= onLayout;
                    GC.Collect(); GC.WaitForPendingFinalizers(); GC.Collect();
                    p.Refresh();
                    try
                    {
                        string Desc(string k) => Application.Current.Resources[k] switch
                        {
                            System.Windows.Media.GradientBrush g => $"{k} grad frozen={g.IsFrozen} stops={string.Join(",", g.GradientStops.Select(x => x.Color.ToString()))}",
                            System.Windows.Media.SolidColorBrush b => $"{k} solid frozen={b.IsFrozen} {b.Color}",
                            var o => $"{k} {o?.GetType().Name}",
                        };
                        log.Add("THEME game=" + Pulse.Ui.Themes.GameColor + " | " + Desc("AccentBrush") + " | " + Desc("AccentGradient") + " | " + Desc("PrimaryFill"));
                        foreach (var e in Pulse.Core.TweakEngine.State.Log.Where(e => e.Kind == "theme").Take(5)) log.Add("THEME log: " + e.Text);
                        Pulse.Ui.Themes.Apply(Pulse.Ui.Themes.Current.Id);
                        log.Add("THEME again | " + Desc("AccentBrush") + " | " + Desc("AccentGradient") + " | " + Desc("PrimaryFill"));
                    }
                    catch (Exception ex) { log.Add("THEME fail " + ex.Message); }
                    var line = $"IDLE window {win.ActualWidth:0}x{win.ActualHeight:0}: processor {(p.TotalProcessorTime - cpu0).TotalSeconds / secs * 100:0.0}% of one core, {layouts / secs:0.0} layout passes/s, private memory {p.PrivateMemorySize64 / 1048576.0:0} MB, managed {GC.GetTotalMemory(false) / 1048576.0:0} MB";
                    log.Add(line);
                    var summary = Environment.GetEnvironmentVariable("GITHUB_STEP_SUMMARY");
                    if (!string.IsNullOrEmpty(summary)) File.AppendAllText(summary, line + "\n");
                }
                catch (Exception ex) { log.Add("FAIL idle: " + ex.Message); }
                // The first-run setup (a fresh install opens it on its own; otherwise open it).
                try
                {
                    win.ShowSetup();
                    Pump(3500);
                    Save(root, Path.Combine(dir, "01-setup.png"), W, H);
                    log.Add("ok setup");
                }
                catch (Exception ex) { log.Add("FAIL setup: " + ex.Message); }
                // Close the setup if it's showing.
                var setupField = typeof(Pulse.MainWindow).GetField("_setup", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
                if (setupField?.GetValue(win) is FrameworkElement setup)
                {
                    ((Panel)setup.Parent)?.Children.Remove(setup);
                    setupField.SetValue(win, null);
                }
                var want = Environment.GetEnvironmentVariable("PULSE_UI_PAGES");
                var pages = (string.IsNullOrWhiteSpace(want) ? "home,lag,monitor,games,valorant,clips,crosshair,roblox,poe2,diagnose,tweaks,measure,speed,report,gpu,cleanup,startup,fresh,macros,reaction,mouse,keyboard,controller,guide,security,safety,settings" : want)
                    .Split(',', StringSplitOptions.RemoveEmptyEntries);
                // A few Deadlock games for its page's frame rate card (like the ones on a real PC).
                var playLog = rep;
                if (!playLog.Sessions.Any(x => x.Game == "Deadlock"))
                {
                    var rnd = new Random(7);
                    for (int i = 0; i < 8; i++)
                    {
                        double avg = 105 + rnd.Next(0, 110), secs = 300 + rnd.Next(0, 1500);
                        var start = DateTime.Now.AddHours(-3 * i - 1);
                        // Sample frame times across the session (marked as sample data in every preview), for Home's graph.
                        var timeline = Enumerable.Range(0, 120).Select(k => (float)(1000.0 / Math.Max(30, avg + 18 * Math.Sin(k / 9.0) + rnd.Next(-12, 12) - (k % 37 == 0 ? 40 : 0)))).ToList();
                        playLog.Sessions.Add(new Pulse.Core.Reports.PlaySession { Game = "Deadlock", Start = start, End = start.AddSeconds(secs + 20), Frames = (long)(avg * secs), FrameSeconds = secs, AvgFps = avg, Low1 = 25 + rnd.Next(0, 32), FrameTimeline = timeline, HitchesCounted = true, Stutters = rnd.Next(0, 4) });
                    }
                }
                int n = 2;
                foreach (var key in pages)
                {
                    try
                    {
                        win.Navigate(key);
                        Pump(3000);
                        // The test copy calls itself 0.1.0, so the "new version" card would cover every page.
                        if (win.FindName("UpdateBar") is UIElement ub) ub.Visibility = Visibility.Collapsed;
                        Save(root, Path.Combine(dir, $"{n++:00}-{key}.png"), W, H);
                        // Home is long: also the whole page, as if the window were tall enough.
                        // Home at the three window sizes the redesign is checked at, and each as a whole page.
                        if (key == "home")
                        {
                            foreach (var (sw, sh) in new[] { (1280, 720), (1920, 1080), (2560, 1440) })
                            {
                                log.Add(SaveSized(win, root, Path.Combine(dir, $"02-home-{sw}.png"), sw, sh));
                            }
                            log.Add(SaveSized(win, root, Path.Combine(dir, "02-home.png"), W, H));
                        }
                        // The Keyboard page builds itself again on every visit and after every change: do both, twice.
                        if (key == "keyboard")
                        {
                            try
                            {
                                var flags = System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance;
                                var cache = (System.Collections.IDictionary)typeof(Pulse.MainWindow).GetField("_pages", flags).GetValue(win);
                                var kp = (Pulse.Pages.KeyboardPage)cache["keyboard"];
                                kp.OnShown(null); Pump(300); kp.OnShown(null); Pump(300);
                                typeof(Pulse.Pages.KeyboardPage).GetMethod("BuildPage", flags).Invoke(kp, null);
                                Pump(300);
                                Save(root, Path.Combine(dir, "22b-keyboard-again.png"), W, 1200);
                            }
                            catch (Exception ex) { log.Add("FAIL keyboard rebuild: " + (ex.InnerException?.Message ?? ex.Message)); throw; }
                        }
                        // The Controller page in full, then with Xbox controller mode on (no driver on the test PC: the "get ViGEmBus" box).
                        if (key == "controller")
                        {
                            Save(root, Path.Combine(dir, "98a-controller-full.png"), W, 1900);
                            var pads = Pulse.Core.TweakEngine.State.Pads ??= new Pulse.Core.Pads.PadSettings();
                            pads.XboxMode = true;
                            win.Navigate("home"); Pump(800); win.Navigate("controller"); Pump(3000);
                            Save(root, Path.Combine(dir, "98b-controller-xbox.png"), W, 1900);
                            // A button picked on the drawing, with one changed, to show the picker.
                            try
                            {
                                var flags = System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance;
                                var cache = (System.Collections.IDictionary)typeof(Pulse.MainWindow).GetField("_pages", flags).GetValue(win);
                                var cp = (Pulse.Pages.ControllerPage)cache["controller"];
                                pads.Normalize();
                                pads.Default.Remap["Circle"] = "Y";
                                typeof(Pulse.Pages.ControllerPage).GetField("_pick", flags).SetValue(cp, "Cross");
                                typeof(Pulse.Pages.ControllerPage).GetMethod("BuildProfile", flags).Invoke(cp, null);
                                Pump(1200);
                                Save(root, Path.Combine(dir, "98c-controller-buttons.png"), W, 1900);
                                foreach (var (lay, file) in new[] { ("xbox", "98e-controller-xbox.png") })
                                {
                                    typeof(Pulse.Pages.ControllerPage).GetField("_layout", flags).SetValue(cp, lay);
                                    typeof(Pulse.Pages.ControllerPage).GetMethod("BuildProfile", flags).Invoke(cp, null);
                                    Pump(1000);
                                    Save(root, Path.Combine(dir, file), W, 1900);
                                }
                                pads.Default.Remap.Clear();
                            }
                            catch (Exception ex) { log.Add("FAIL controller buttons: " + (ex.InnerException?.Message ?? ex.Message)); }
                            pads.XboxMode = false;
                            Pulse.Ui.PadService.Sync();
                        }
                        if (key == "poe2")
                        {
                            // The build maker, with a sample Witch build.
                            var fp = System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance;
                            var pp = ((System.Collections.IDictionary)typeof(Pulse.MainWindow).GetField("_pages", fp).GetValue(win))["poe2"];
                            var plan = new Pulse.Core.Poe2.MakerPlan { Class = "Witch", Ascendancy = "Infernalist" };
                            var fb = Pulse.Core.Poe2.BuildMaker.FindGems("active", "Fireball").FirstOrDefault();
                            if (fb.Id != null) plan.Skills.Add(new Pulse.Core.Poe2.MakerSkill { Gem = fb.Id, Main = true, Supports = Pulse.Core.Poe2.BuildMaker.FindGems("support", "").Take(3).Select(g => g.Id).ToList() });
                            foreach (var (nm, st) in new[] { ("Heartstopper", 1), ("Avatar of Fire", 2) })
                                if (Pulse.Core.Poe2.BuildMaker.FindPassives(nm).FirstOrDefault() is { } nd) plan.Targets.Add(new Pulse.Core.Poe2.MakerTarget { Node = nd.Id, Stage = st });
                            plan.Ascendancies.AddRange(Pulse.Core.Poe2.BuildMaker.AscendancyNotables("Infernalist").Take(3).Select(n => n.Id));
                            plan.Gear["Helmet"] = new() { "Life", "Resistances" };
                            pp.GetType().GetField("_plan", fp).SetValue(pp, plan);
                            pp.GetType().GetField("_making", fp).SetValue(pp, true);
                            pp.GetType().GetMethod("Build", fp).Invoke(pp, null);
                            Pump(1500);
                            Save(root, Path.Combine(dir, "11b-poe2-maker.png"), 1920, 3000);
                            pp.GetType().GetField("_making", fp).SetValue(pp, false);
                        }
                        if (key == "gear")
                        {
                            var fg = System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance;
                            var gpg = ((System.Collections.IDictionary)typeof(Pulse.MainWindow).GetField("_pages", fg).GetValue(win))["gear"];
                            foreach (var (sw, sh) in new[] { (1280, 720), (1920, 1080), (2560, 1440) })
                                log.Add(SaveSized(win, root, Path.Combine(dir, $"06-gear-mouse-{sw}.png"), sw, sh, "gear"));
                            foreach (var v in new[] { "keys", "cross" })
                            {
                                gpg.GetType().GetMethod("Show", fg).Invoke(gpg, new object[] { v });
                                Pump(1200);
                                foreach (var (sw, sh) in new[] { (1280, 720), (1920, 1080), (2560, 1440) })
                                    log.Add(SaveSized(win, root, Path.Combine(dir, $"06-gear-{v}-{sw}.png"), sw, sh, "gear"));
                            }
                            gpg.GetType().GetMethod("Show", fg).Invoke(gpg, new object[] { "mouse" });
                        }
                        if (key == "pc")
                        {
                            foreach (var (sw, sh) in new[] { (1280, 720), (1920, 1080), (2560, 1440) })
                                log.Add(SaveSized(win, root, Path.Combine(dir, $"05-pc-{sw}.png"), sw, sh, "pc"));
                            // The processor row opened: the programs using the most of it.
                            var fl = System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance;
                            var pcp = ((System.Collections.IDictionary)typeof(Pulse.MainWindow).GetField("_pages", fl).GetValue(win))["pc"];
                            var rows = (System.Collections.IList)pcp.GetType().GetField("_all", fl).GetValue(pcp);
                            pcp.GetType().GetMethod("Toggle", fl).Invoke(pcp, new[] { rows[0] });
                            Pump(4500);
                            log.Add(SaveSized(win, root, Path.Combine(dir, "05b-pc-cpu-open-1920.png"), 1920, 1080, "pc"));
                            pcp.GetType().GetMethod("Toggle", fl).Invoke(pcp, new[] { rows[2] });
                            Pump(2500);
                            log.Add(SaveSized(win, root, Path.Combine(dir, "05c-pc-ram-open-1920.png"), 1920, 1080, "pc"));
                        }
                        if (key == "games")
                        {
                            foreach (var (sw, sh) in new[] { (1280, 720), (1920, 1080), (2560, 1440) })
                                log.Add(SaveSized(win, root, Path.Combine(dir, $"03-games-{sw}.png"), sw, sh, "games"));
                            // The single game page (the panel opened full window), and All games.
                            var flags2 = System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance;
                            var gp = (Pulse.Pages.GamesPage)((System.Collections.IDictionary)typeof(Pulse.MainWindow).GetField("_pages", flags2).GetValue(win))["games"];
                            win.Navigate("games", "deadlock"); Pump(2500);
                            log.Add(SaveSized(win, root, Path.Combine(dir, "03c-game-page-1920.png"), 1920, 1080, "games"));
                            Save(root, Path.Combine(dir, "03d-game-page-full.png"), 1920, 2600);
                            win.Navigate("games"); Pump(1500);
                            typeof(Pulse.Pages.GamesPage).GetMethod("ShowLibrary", flags2)?.Invoke(gp, new object[] { gp.FindName("YourGamesAnchor") });
                            Pump(1500);
                            log.Add(SaveSized(win, root, Path.Combine(dir, "03e-all-games-1920.png"), 1920, 1080, "games"));
                            win.Navigate("games"); Pump(1500);
                        }
                        // VALORANT: every tracker view in full, a match, and the store.
                        if (key == "valorant") log.Add("valorant page host: " + (win.FindName("Stage")?.GetType().Name ?? "none") + " / " + string.Join(",", ((win.FindName("Stage") as Panel)?.Children.Cast<object>() ?? Array.Empty<object>()).Select(c => c.GetType().Name)));
                        if (key == "valorant" && win.FindName("Stage") is Panel stage && stage.Children.OfType<ContentControl>().Select(c => c.Content).Concat(stage.Children.Cast<object>()).OfType<Pulse.Pages.ValorantPage>().FirstOrDefault() is { } vp)
                        {
                            var t = typeof(Pulse.Pages.ValorantPage);
                            var flags = System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance;
                            void Call(string m, params object[] a) => t.GetMethod(m, flags)?.Invoke(vp, a);
                            foreach (var view in new[] { "overview", "matches", "performance", "agents", "maps", "weapons", "encounters", "insights" })
                            {
                                try
                                {
                                    // _trView is static (the page remembers the view across visits).
                                    t.GetField("_trView", flags | System.Reflection.BindingFlags.Static)?.SetValue(vp, view);
                                    Call("Build");
                                    Pump(1500);
                                    Save(root, Path.Combine(dir, $"v-{view}.png"), W, 2400);
                                }
                                catch (Exception ex) { log.Add($"FAIL valorant {view}: {ex.InnerException?.Message ?? ex.Message}"); }
                            }
                            try
                            {
                                var first = Pulse.Core.Games.Valorant.VStore.All.FirstOrDefault();
                                if (first != null) { Call("OpenMatch", first.Id); Pump(2000); Save(root, Path.Combine(dir, "v-match.png"), W, 2000); Call("CloseMatch"); }
                            }
                            catch (Exception ex) { log.Add($"FAIL valorant match: {ex.InnerException?.Message ?? ex.Message}"); }
                            try { Call("ShowTab", "store", false); Pump(2500); Save(root, Path.Combine(dir, "v-store.png"), W, 1600); }
                            catch (Exception ex) { log.Add($"FAIL valorant store: {ex.InnerException?.Message ?? ex.Message}"); }
                            Save(root, Path.Combine(dir, $"{n - 1:00}-{key}.png"), W, H);
                        }
                        log.Add("ok " + key);
                    }
                    catch (Exception ex) { log.Add($"FAIL {key}: {ex.GetType().Name}: {ex.Message}"); }
                }
                // The Aim training page with a few weeks of KovaaK's runs, written like the game writes them.
                try
                {
                    var stats = Path.Combine(Path.GetTempPath(), "pulse-shots-kovaaks");
                    Directory.CreateDirectory(stats);
                    var rnd = new Random(3);
                    var scen = new (string Name, double Start, double Gain)[] { ("VT Pasu Novice S5", 600, 4), ("VT PGT Novice S5", 2300, 14), ("VT voxTS Novice S5", 820, 3), ("1w4ts Voltaic", 95, 0.4), ("Smoothsphere Viscose", 5100, 22) };
                    for (int d = 24; d >= 0; d--)
                    {
                        if (rnd.NextDouble() < 0.3) continue;
                        var day = DateTime.Now.Date.AddDays(-d).AddHours(19);
                        foreach (var (name, start, gain) in scen)
                            for (int r = 0; r < 2; r++)
                            {
                                var end = day.AddMinutes(rnd.Next(0, 90));
                                double score = start + gain * (24 - d) + (rnd.NextDouble() - 0.5) * start * 0.06;
                                var kills = new System.Text.StringBuilder("Kill #,Timestamp,Bot,Weapon,TTK,Shots,Hits,Accuracy,Damage Done,Damage Possible,Efficiency,Cheated,OverShots\n");
                                for (int k = 0; k < 40; k++)
                                {
                                    var at = end.AddMinutes(-1).AddSeconds(1 + k * (k < 27 ? 1.2 : 1.9)); // slower near the end
                                    int shots = rnd.Next(0, 5) == 0 ? 3 : 1;
                                    kills.Append($"{k + 1},{at:HH:mm:ss.fff},Bot,pistol,0.0s,{shots},1,0,1,{shots},0,0,0\n");
                                }
                                var text = kills + $"\nWeapon,Shots\n\nHit Count:,80\nMiss Count:,20\nScore:,{score.ToString(System.Globalization.CultureInfo.InvariantCulture)}\nScenario:,{name}\nChallenge Start:,{end.AddMinutes(-1):HH:mm:ss}.000\nAvg Target Scale:,1.0\nAvg Time Dilation:,1.0\n";
                                File.WriteAllText(Path.Combine(stats, $"{name} - Challenge - {end:yyyy.MM.dd-HH.mm.ss} Stats.csv"), text);
                            }
                    }
                    (Pulse.Core.TweakEngine.State.Aim ??= new()).KovaaksStats = stats;
                    win.Navigate("aim");
                    Pump(4000);
                    if (win.FindName("UpdateBar") is UIElement ub5) ub5.Visibility = Visibility.Collapsed;
                    Save(root, Path.Combine(dir, "95-aim-full.png"), W, 2000);
                    log.Add("ok aim");
                }
                catch (Exception ex) { log.Add("FAIL aim: " + ex.Message); }
                // The controller input overlay, at rest and with things held.
                try
                {
                    var held = new Pulse.Core.Clips.InputFrame { Pad = (int)(Pulse.Core.Clips.PadButton.South | Pulse.Core.Clips.PadButton.RightBumper | Pulse.Core.Clips.PadButton.Up), Sticks = new[] { 70, 40, 0, 0 }, Triggers = new[] { 60, 0 } };
                    foreach (var (kind, theme, frame, name) in new[] { ("xbox", "dark", held, "96a-pad-xbox"), ("ps", "dark", held, "96b-pad-ps"), ("ps", "neon", held, "96c-pad-ps-neon"), ("xbox", "light", new Pulse.Core.Clips.InputFrame(), "96d-pad-rest") })
                    {
                        var bmp = Pulse.Ui.InputOverlayView.Render(frame, kind, 2, theme);
                        var dv = new DrawingVisual();
                        using (var dc = dv.RenderOpen()) { dc.DrawRectangle(new SolidColorBrush(Color.FromRgb(0x3A, 0x4A, 0x5A)), null, new Rect(0, 0, bmp.PixelWidth + 40, bmp.PixelHeight + 40)); dc.DrawImage(bmp, new Rect(20, 20, bmp.PixelWidth, bmp.PixelHeight)); }
                        var rtb = new RenderTargetBitmap(bmp.PixelWidth + 40, bmp.PixelHeight + 40, 96, 96, PixelFormats.Pbgra32);
                        rtb.Render(dv);
                        var enc = new PngBitmapEncoder();
                        enc.Frames.Add(BitmapFrame.Create(rtb));
                        using var fs = File.Create(Path.Combine(dir, name + ".png"));
                        enc.Save(fs);
                    }
                    log.Add("ok pad overlay");
                }
                catch (Exception ex) { log.Add("FAIL pad overlay: " + ex.Message); }
                // The keyboard and mouse overlay: every look and layout, with keys, a click and a scroll held.
                try
                {
                    var held = new Pulse.Core.Clips.InputFrame { Keys = new[] { 0x57, 0x10, 0x20 }, Mouse = (int)(Pulse.Core.Clips.MouseButton.Left | Pulse.Core.Clips.MouseButton.WheelUp) };
                    int shot = 0;
                    foreach (var layout in new[] { "compact", "full", "minimal" })
                        foreach (var theme in Pulse.Ui.InputOverlayView.Themes.Select(t => t.Id))
                        {
                            if (layout != "compact" && theme != "glass") continue;
                            Pulse.Ui.InputOverlayView.Layout = layout;
                            var bmp = Pulse.Ui.InputOverlayView.Render(held, "kbm", 2, theme);
                            var dv = new DrawingVisual();
                            var bg = new LinearGradientBrush(Color.FromRgb(0x3A, 0x5A, 0x78), Color.FromRgb(0xC9, 0xB4, 0x89), 30);
                            using (var dc = dv.RenderOpen()) { dc.DrawRectangle(bg, null, new Rect(0, 0, bmp.PixelWidth + 40, bmp.PixelHeight + 40)); dc.DrawImage(bmp, new Rect(20, 20, bmp.PixelWidth, bmp.PixelHeight)); }
                            var rtb = new RenderTargetBitmap(bmp.PixelWidth + 40, bmp.PixelHeight + 40, 96, 96, PixelFormats.Pbgra32);
                            rtb.Render(dv);
                            var enc = new PngBitmapEncoder();
                            enc.Frames.Add(BitmapFrame.Create(rtb));
                            using var fs = File.Create(Path.Combine(dir, $"97{(char)('a' + shot++)}-kbm-{layout}-{theme}.png"));
                            enc.Save(fs);
                        }
                    Pulse.Ui.InputOverlayView.Layout = "compact";
                    log.Add("ok kbm overlay");
                }
                catch (Exception ex) { log.Add("FAIL kbm overlay: " + ex.Message); }

                // gamepadviewer, opened hidden and moved by Pulse: A and the right bumper held, left stick pushed.
                foreach (var (url, kind, name) in new[] { ("https://gamepadviewer.com/?p=1&s=0", "xbox", "97a-viewer-s0"), ("https://gamepadviewer.com/?p=1&s=2", "ps", "97b-viewer-s2") })
                {
                    try
                    {
                        var started = DateTime.UtcNow;
                        Pulse.Ui.PadViewerPage.Trace = m => log.Add($"viewer {name}: {m} after {(DateTime.UtcNow - started).TotalSeconds:0.0} s");
                        var opening = Pulse.Ui.PadViewerPage.Open(url, kind);
                        var until = DateTime.UtcNow.AddSeconds(70);
                        while (!opening.IsCompleted && DateTime.UtcNow < until) Pump(100);
                        if (!opening.IsCompleted) throw new TimeoutException("page didn't open in 70 s");
                        using var page = opening.GetAwaiter().GetResult();
                        log.Add($"viewer {name}: opened");
                        var held = new Pulse.Core.Clips.InputFrame { Pad = (int)(Pulse.Core.Clips.PadButton.South | Pulse.Core.Clips.PadButton.RightBumper), Sticks = new[] { 80, 50, 0, 0 }, Triggers = new[] { 70, 0 } };
                        var shot = page.Shot(held);
                        until = DateTime.UtcNow.AddSeconds(15);
                        while (!shot.IsCompleted && DateTime.UtcNow < until) Pump(50);
                        if (!shot.IsCompleted) throw new TimeoutException("picture didn't come back in 15 s");
                        var png = shot.GetAwaiter().GetResult();
                        File.WriteAllBytes(Path.Combine(dir, name + "-raw.png"), png);
                        var pic = Pulse.Ui.PadViewer.Cut(png);
                        var box = Pulse.Ui.PadViewer.Bounds(pic.Px, pic.W, pic.H);
                        log.Add($"viewer {name}: {pic.W}x{pic.H}, drawing {box.Width}x{box.Height} at {box.X},{box.Y}");
                        if (!box.IsEmpty)
                        {
                            var cut = Pulse.Ui.PadViewer.Crop(pic, box);
                            var enc = new PngBitmapEncoder();
                            enc.Frames.Add(BitmapFrame.Create(cut));
                            using var fs = File.Create(Path.Combine(dir, name + ".png"));
                            enc.Save(fs);
                        }
                    }
                    catch (Exception ex) { log.Add($"FAIL viewer {name}: {ex.GetType().Name}: {ex.Message}"); }
                }
                // A game's own banner on the Games page.
                try
                {
                    win.Navigate("games", "deadlock");
                    Pump(3500);
                    if (win.FindName("UpdateBar") is UIElement ub4) ub4.Visibility = Visibility.Collapsed;
                    Save(root, Path.Combine(dir, "94-game-banner.png"), W, H);
                    log.Add("ok game banner");
                }
                catch (Exception ex) { log.Add("FAIL game banner: " + ex.Message); }
                // The macro editor's simple view, with a Deadlock combo like a real one.
                try
                {
                    var combo = new Pulse.Core.Input.MacroDef { Name = "1nq", Kind = "sequence", TriggerKey = 0xDE };
                    Pulse.Core.Input.SimpleMacro.Write(combo, new[] { 0x31, 0x51, 0x31 }, 0);
                    lock (Pulse.Ui.MacroService.Gate) Pulse.Ui.MacroService.List.Add(combo);
                    win.Navigate("macros", combo.Id);
                    Pump(3000);
                    if (win.FindName("UpdateBar") is UIElement ub3) ub3.Visibility = Visibility.Collapsed;
                    Save(root, Path.Combine(dir, "93-macro-simple.png"), W, 1100);
                    log.Add("ok macro simple");
                }
                catch (Exception ex) { log.Add("FAIL macro simple: " + ex.Message); }
                // Path of Exile 2: a build imported (a Stormweaver guide), its page, and the guide over the game.
                try
                {
                    var poe = Pulse.Core.TweakEngine.State.Poe2;
                    // The PoE Vault Monk guide: it has gear for every stage and a video link in its notes.
                    poe.Code = Pulse.Core.Poe2.PobBuild.CodeFrom(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Poe2", "vault-monk.txt")).Trim()).GetAwaiter().GetResult();
                    poe.Source = "";
                    poe.Character = "Exile_One";
                    Pulse.Pages.Poe2Page.OpenFirstForShots = true;
                    Pulse.Ui.Poe2Overlay.OpenFirstForShots = true;
                    Pulse.Ui.Poe2Service.Pretend(44, "Monk", "The Halani Gates", 52, 2);
                    win.Navigate("poe2");
                    Pump(2500);
                    if (win.FindName("UpdateBar") is UIElement ub5) ub5.Visibility = Visibility.Collapsed;
                    Save(root, Path.Combine(dir, "95-poe2-build.png"), W, 2000);
                    // Changing the build: the editor, then a change the guide follows.
                    try
                    {
                        var fe = System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance;
                        var page = ((System.Collections.IDictionary)typeof(Pulse.MainWindow).GetField("_pages", fe).GetValue(win))["poe2"];
                        typeof(Pulse.Pages.Poe2Page).GetField("_editing", fe).SetValue(page, true);
                        typeof(Pulse.Pages.Poe2Page).GetField("_editSlot", fe).SetValue(page, "Boots");
                        typeof(Pulse.Pages.Poe2Page).GetField("_editPassive", fe).SetValue(page, "life");
                        typeof(Pulse.Pages.Poe2Page).GetMethod("Build", fe, null, Type.EmptyTypes, null).Invoke(page, null);
                        Pump(1200);
                        Save(root, Path.Combine(dir, "95c-poe2-edit.png"), W, 2600);
                        typeof(Pulse.Pages.Poe2Page).GetField("_editing", fe).SetValue(page, false);
                        typeof(Pulse.Pages.Poe2Page).GetMethod("Build", fe, null, Type.EmptyTypes, null).Invoke(page, null);
                        log.Add("ok poe2 edit");
                    }
                    catch (Exception ex) { log.Add("FAIL poe2 edit: " + (ex.InnerException ?? ex).Message); }
                    Pulse.Ui.Poe2Overlay.Update();
                    Pump(800);
                    if (Pulse.Ui.Poe2Overlay.Panel is FrameworkElement panel)
                    {
                        var host = new System.Windows.Controls.Border { Background = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(0x2A, 0x24, 0x20)), Padding = new Thickness(20) };
                        var parent = panel.Parent as System.Windows.Window;
                        if (parent != null) parent.Content = null;
                        host.Child = panel;
                        Save(host, Path.Combine(dir, "95b-poe2-overlay.png"), 360, 900);
                    }
                    Pulse.Ui.Poe2Overlay.Hide();
                    log.Add("ok poe2");
                }
                catch (Exception ex) { log.Add("FAIL poe2: " + ex.Message); }
                // Match recaps: play sessions (one with a clip, one with FPS counted, one with nothing) and the cards.
                try
                {
                    var now = DateTime.Now;
                    Pulse.Core.Games.MatchStore.Add(new Pulse.Core.Games.MatchRecord { Game = "Apex Legends", Character = "Apex Legends", Mode = "Session", Session = true, Start = now.AddHours(-63.5), End = now.AddHours(-62.8) });
                    Pulse.Core.Games.MatchStore.Add(new Pulse.Core.Games.MatchRecord { Game = "Fortnite", Character = "Fortnite", Mode = "Session", Session = true, Start = now.AddHours(-22.4), End = now.AddHours(-21.6), Highlights = new() { "Clutch 1v3", "Sniper no-scope" } });
                    Pulse.Core.Games.MatchStore.Add(new Pulse.Core.Games.MatchRecord { Game = "Roblox", Character = "Roblox", Mode = "Session", Session = true, Start = now.AddHours(-15.5), End = now.AddHours(-14.6) });
                    Pulse.Core.Games.MatchStore.Add(new Pulse.Core.Games.MatchRecord { Game = "Path of Exile 2", Character = "Path of Exile 2", Mode = "Session", Session = true, Start = now.AddMinutes(-80), End = now.AddMinutes(-59) });
                    var recapLog = Pulse.Core.TweakEngine.State.Report ??= new();
                    recapLog.Sessions.Add(new Pulse.Core.Reports.PlaySession { Game = "Roblox", Start = now.AddHours(-15.5), End = now.AddHours(-14.6), Frames = 400_000, FrameSeconds = 3200, AvgFps = 231, Low1 = 142, Stutters = 3, HitchesCounted = true });
                    win.Navigate("clips", "matches");
                    Pump(3000);
                    if (win.FindName("UpdateBar") is UIElement ub4) ub4.Visibility = Visibility.Collapsed;
                    Save(root, Path.Combine(dir, "07b-match-recaps.png"), W, H);
                    log.Add("ok match recaps");
                }
                catch (Exception ex) { log.Add("FAIL match recaps: " + ex.Message); }
                // The clip editor, with a clip open.
                if (firstClip != null)
                {
                    try
                    {
                        win.Navigate("clips", "open:" + firstClip);
                        Pump(5000);
                        if (win.FindName("UpdateBar") is UIElement ub2) ub2.Visibility = Visibility.Collapsed;
                        Save(root, Path.Combine(dir, "92-clip-editor.png"), W, H);
                        // The clip screen at the three sizes the redesign is checked at, then narrow windows.
                        foreach (var (sw, sh) in new[] { (1280, 720), (1920, 1080), (2560, 1440) })
                            log.Add(SaveSized(win, root, Path.Combine(dir, $"04-clips-{sw}.png"), sw, sh, "clips"));
                        Save(root, Path.Combine(dir, "92b-clip-editor-1100.png"), 1100, H);
                        Save(root, Path.Combine(dir, "92c-clip-editor-900.png"), 900, H);
                        // All clips (the library), from the shelf's last tile.
                        var flags3 = System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance;
                        var cp = (Pulse.Pages.ClipsPage)((System.Collections.IDictionary)typeof(Pulse.MainWindow).GetField("_pages", flags3).GetValue(win))["clips"];
                        // Full screen and back (0.11.0 crashed here: the controls had moved into a new panel).
                        try
                        {
                            typeof(Pulse.Pages.ClipsPage).GetMethod("ToggleFullscreen", flags3).Invoke(cp, null);
                            Pump(1200);
                            typeof(Pulse.Pages.ClipsPage).GetMethod("ToggleFullscreen", flags3).Invoke(cp, null);
                            Pump(800);
                            log.Add("ok clip full screen and back");
                        }
                        catch (Exception ex) { log.Add("FAIL clip full screen: " + (ex.InnerException ?? ex).Message); }
                        typeof(Pulse.Pages.ClipsPage).GetMethod("ClosePlayer", flags3).Invoke(cp, null);
                        Pump(800);
                        log.Add(SaveSized(win, root, Path.Combine(dir, "04b-all-clips-1920.png"), 1920, 1080, "clips"));
                        log.Add("ok clip editor");
                    }
                    catch (Exception ex) { log.Add("FAIL clip editor: " + ex.Message); }
                }
                // The Performance flyout from the dock (a popup, so it's drawn on its own).
                try
                {
                    var F = System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance;
                    var t = typeof(Pulse.MainWindow);
                    var sections = (System.Collections.IList)t.GetField("_sections", F)!.GetValue(win)!;
                    var perf = sections[3]!;
                    var tabs = (System.Collections.IDictionary)t.GetField("_sectionTab", F)!.GetValue(win)!;
                    t.GetMethod("OpenFlyout", F)!.Invoke(win, new[] { perf, tabs[perf] });
                    Pump(1500);
                    var pop = (System.Windows.Controls.Primitives.Popup)t.GetField("_fly", F)!.GetValue(win)!;
                    var card = (FrameworkElement)pop.Child;
                    card.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
                    Save(card, Path.Combine(dir, "90-flyout.png"), (int)Math.Ceiling(card.DesiredSize.Width), (int)Math.Ceiling(card.DesiredSize.Height));
                    log.Add("ok flyout");
                }
                catch (Exception ex) { log.Add("FAIL flyout: " + ex); }
            }
            catch (Exception ex) { log.Add("FAIL window: " + ex); }
            // What the smoothness log noted while the pictures were taken.
            try { File.Copy(Path.Combine(Pulse.Core.TweakEngine.DataDir, "smoothness.log"), Path.Combine(dir, "smoothness.log"), true); } catch { }
            try { win?.Close(); } catch { }
        });
        th.SetApartmentState(ApartmentState.STA);
        th.Start();
        th.Join();
        foreach (var l in log) _out.WriteLine(l);
        File.WriteAllLines(Path.Combine(dir, "log.txt"), log);
    }
}
