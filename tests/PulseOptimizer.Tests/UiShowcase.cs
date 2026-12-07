using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Xunit;
using Xunit.Abstractions;

namespace PulseOptimizer.Tests;

/// <summary>
/// A screen recording of the real window going through every tab and page (scrolling each one), recorded in real time
/// and encoded to an MP4. Only with PULSE_UI_VIDEO set (the "Showcase video" workflow); normal builds skip it.
/// </summary>
public class UiShowcase
{
    readonly ITestOutputHelper _out;
    public UiShowcase(ITestOutputHelper o) => _out = o;

    const int W = 1280, H = 800, Fps = 30;
    const double Slow = 5;   // animations run 5x slower while filming; the video is app time, so it plays at normal speed

    [Fact]
    public void Tour()
    {
        var dir = Environment.GetEnvironmentVariable("PULSE_UI_VIDEO");
        if (string.IsNullOrEmpty(dir)) return;
        Directory.CreateDirectory(dir);
        var ff = Environment.GetEnvironmentVariable("PULSE_FFMPEG_TEST");
        var log = new List<string>();
        var th = new Thread(() =>
        {
            SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(Dispatcher.CurrentDispatcher));
            Dispatcher.CurrentDispatcher.UnhandledException += (_, e) => { log.Add("UI exception: " + e.Exception.Message); e.Handled = true; };
            if (Application.Current == null)
            {
                var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
                app.Resources.MergedDictionaries.Add(new ResourceDictionary { Source = new Uri("pack://application:,,,/Pulse;component/Themes/Theme.xaml") });
            }
            Seed();
            try { UiShots.SeedClips(ff, log); } catch (Exception ex) { log.Add("seed clips: " + ex.Message); }

            var psi = new ProcessStartInfo(ff,
                $"-hide_banner -loglevel error -y -f rawvideo -pix_fmt bgra -s {W}x{H} -r {Fps} -i - -c:v libx264 -preset veryfast -crf 20 -pix_fmt yuv420p -movflags +faststart \"{Path.Combine(dir, "vanta-showcase.mp4")}\"")
            { UseShellExecute = false, CreateNoWindow = true, RedirectStandardInput = true, RedirectStandardError = true };
            using var enc = Process.Start(psi)!;
            var input = enc.StandardInput.BaseStream;
            var buf = new byte[W * H * 4];
            var clock = Stopwatch.StartNew();
            long written = 0;

            Pulse.MainWindow win = null;
            try
            {
                Pulse.Ui.Motion.ForceEnabled = true;
                win = new Pulse.MainWindow { Width = W, Height = H, Left = 0, Top = 0, WindowStartupLocation = WindowStartupLocation.Manual, ShowActivated = false };
                (Pulse.Core.TweakEngine.State.Setup ??= new()).Done = true;   // no first-run setup over the tour
                var root = (FrameworkElement)win.Content;
                Pulse.Ui.Motion.TimeScale = Slow;
                clock.Restart();
                double AppMs() => clock.Elapsed.TotalMilliseconds / Slow;

                // Records for `ms`, calling `step(t)` (0..1) before each frame; frames are written in real time
                // (a slow frame is repeated), so the video plays at the speed the app actually ran.
                void Record(double ms, Action<double> step = null)
                {
                    var start = AppMs();
                    while (true)
                    {
                        double t = (AppMs() - start) / ms;
                        if (t >= 1) break;
                        step?.Invoke(t);
                        var f = new DispatcherFrame();
                        Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.Background, new Action(() => f.Continue = false));
                        Dispatcher.PushFrame(f);
                        if (win.FindName("UpdateBar") is UIElement ub) ub.Visibility = Visibility.Collapsed;
                        Grab(root, buf);
                        long due = (long)(AppMs() * Fps / 1000);
                        if (written == 0) due = Math.Max(due, 1);
                        while (written < due) { input.Write(buf, 0, buf.Length); written++; }
                    }
                }

                // Opening the app: the logo's entrance.
                win.Show();
                CloseSetup(win);
                Record(2600);

                var tour = new[]
                {
                    "home", "games", "valorant", "roblox", "clips",
                    "diagnose", "monitor", "tweaks", "cleanup", "startup", "gpu", "speed", "measure", "report", "fresh", "security", "safety",
                    "macros", "crosshair", "mouse", "aim", "reaction", "guide", "settings",
                };
                foreach (var key in tour)
                {
                    try
                    {
                        win.Navigate(key);
                        Record(1600);   // the switch and the page coming in
                        // Then a slow scroll to the bottom and back to the top, so the whole page is seen.
                        var sv = FindScroller(win.FindName("PageHost") as DependencyObject);
                        if (sv != null && sv.ScrollableHeight > 40)
                        {
                            double max = Math.Min(sv.ScrollableHeight, 2600);
                            double down = Math.Clamp(max * 1.4, 1200, 3600);
                            Record(down, t => sv.ScrollToVerticalOffset(max * Ease(t)));
                            Record(500);
                            Record(700, t => sv.ScrollToVerticalOffset(max * (1 - Ease(t))));
                        }
                        Record(400);
                        log.Add("ok " + key);
                    }
                    catch (Exception ex) { log.Add($"FAIL {key}: {ex.Message}"); }
                }
                // Home for a game whose frame rate couldn't be read (art from its latest clip, the week in bars).
                try
                {
                    var last = Pulse.Core.TweakEngine.State.Report.Sessions[0];
                    last.Game = "VALORANT"; last.Frames = 0; last.FrameSeconds = 0; last.AvgFps = 0; last.Low1 = 0; last.FrameTimeline = new();
                    win.Navigate("settings"); Record(400);
                    win.Navigate("home"); Record(2600);
                    UiShots.Save(root, Path.Combine(dir, "home-no-fps.png"), W, H);
                    UiShots.Save(root, Path.Combine(dir, "home-no-fps-full.png"), W, 1500);
                }
                catch (Exception ex) { log.Add("FAIL no-fps home: " + ex.Message); }

                // Hovering the logo: the glint and the tip.
                var hover = typeof(Pulse.MainWindow).GetMethod("Logo_Hover", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
                for (int i = 0; i < 2; i++) { hover?.Invoke(win, new object[] { null, null }); Record(1300); }

                // Section jumps both ways, nothing else, so the transition itself is easy to watch.
                foreach (var key in new[] { "home", "games", "clips", "diagnose", "macros", "cleanup", "valorant", "home", "settings", "home" })
                {
                    win.Navigate(key);
                    Record(1300);
                }
            }
            catch (Exception ex) { log.Add("FAIL window: " + ex); }
            try { input.Close(); } catch { }
            var err = enc.StandardError.ReadToEnd();
            enc.WaitForExit(120_000);
            log.Add($"encoder exit {enc.ExitCode}, {written} frames ({written / (double)Fps:0} s) {err.Trim()}");
            try { win?.Close(); } catch { }
        });
        th.SetApartmentState(ApartmentState.STA);
        th.Start();
        th.Join();
        foreach (var l in log) _out.WriteLine(l);
        File.WriteAllLines(Path.Combine(dir, "showcase-log.txt"), log);
    }

    static double Ease(double t) => t < 0.5 ? 4 * t * t * t : 1 - Math.Pow(-2 * t + 2, 3) / 2;

    static void Grab(FrameworkElement el, byte[] buf)
    {
        el.Measure(new Size(W, H));
        el.Arrange(new Rect(0, 0, W, H));
        var dv = new DrawingVisual();
        using (var dc = dv.RenderOpen())
        {
            dc.DrawRectangle((Brush)Application.Current.Resources["BgBrush"], null, new Rect(0, 0, W, H));
            dc.DrawRectangle(new VisualBrush(el) { Stretch = Stretch.None, AlignmentX = AlignmentX.Left, AlignmentY = AlignmentY.Top, ViewboxUnits = BrushMappingMode.Absolute, Viewbox = new Rect(0, 0, W, H), ViewportUnits = BrushMappingMode.Absolute, Viewport = new Rect(0, 0, W, H) }, null, new Rect(0, 0, W, H));
        }
        var rtb = new RenderTargetBitmap(W, H, 96, 96, PixelFormats.Pbgra32);
        rtb.Render(dv);
        rtb.CopyPixels(buf, W * 4, 0);
    }

    /// <summary>The page's own scroller: the first ScrollViewer that actually scrolls vertically.</summary>
    static ScrollViewer FindScroller(DependencyObject d)
    {
        if (d == null) return null;
        if (d is ScrollViewer sv && sv.ScrollableHeight > 40) return sv;
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(d); i++)
            if (FindScroller(VisualTreeHelper.GetChild(d, i)) is ScrollViewer r) return r;
        return null;
    }

    static void CloseSetup(Pulse.MainWindow win)
    {
        var f = typeof(Pulse.MainWindow).GetField("_setup", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
        if (f?.GetValue(win) is FrameworkElement setup) { ((Panel)setup.Parent)?.Children.Remove(setup); f.SetValue(win, null); }
    }

    /// <summary>A believable last game (with its frame-time line) and a few older ones.</summary>
    static void Seed()
    {
        var rep = Pulse.Core.TweakEngine.State.Report ??= new Pulse.Core.Reports.ReportState();
        rep.Sessions.Clear();
        var rnd = new Random(3);
        var line = new List<float>();
        for (int i = 0; i < 190; i++)
        {
            double v = 4.1 + Math.Sin(i / 9.0) * 0.18 + (rnd.NextDouble() - 0.5) * 0.25;
            if (i is 37 or 112 or 151) v += 1.6 + rnd.NextDouble();
            line.Add((float)Math.Round(v, 2));
        }
        var end = DateTime.Now.AddHours(-1);
        rep.Sessions.Add(new Pulse.Core.Reports.PlaySession
        {
            Game = "VALORANT", Start = end.AddMinutes(-48), End = end, Frames = 694_000, FrameSeconds = 2880, AvgFps = 241, Low1 = 188,
            Stutters = 3, HitchesCounted = true, FrameTimeline = line,
        });
        for (int i = 0; i < 8; i++)
        {
            double avg = 105 + rnd.Next(0, 110), secs = 300 + rnd.Next(0, 1500);
            var start = DateTime.Now.AddDays(-2).AddHours(-3 * i);
            rep.Sessions.Add(new Pulse.Core.Reports.PlaySession { Game = "Deadlock", Start = start, End = start.AddSeconds(secs + 20), Frames = (long)(avg * secs), FrameSeconds = secs, AvgFps = avg, Low1 = 25 + rnd.Next(0, 32) });
        }
    }
}
