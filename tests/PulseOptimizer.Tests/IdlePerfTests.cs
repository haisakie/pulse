using System.Diagnostics;
using System.Windows;
using System.Windows.Threading;
using Xunit;
using Xunit.Abstractions;

namespace PulseOptimizer.Tests;

/// <summary>
/// What Vanta costs while it just sits open on Home: processor time (all its threads, the drawing thread included),
/// memory, and how often the window lays itself out again. Only with PULSE_PERF=1 (the "Performance check" workflow).
/// The numbers go to the job summary so a redesign can be compared before and after. The test machine has no real
/// graphics card (Windows draws in software there), so drawing cost shows up as processor time.
/// </summary>
public class IdlePerfTests
{
    readonly ITestOutputHelper _out;
    public IdlePerfTests(ITestOutputHelper o) => _out = o;

    [Fact]
    public void Idle_cost_on_Home()
    {
        if (Environment.GetEnvironmentVariable("PULSE_PERF") != "1") return;
        string report = null;
        Exception error = null;
        var t = new Thread(() =>
        {
            try { report = Run(); }
            catch (Exception ex) { error = ex; }
        });
        t.SetApartmentState(ApartmentState.STA);
        t.Start();
        t.Join();
        if (error != null) throw new Exception("Idle check crashed", error);
        _out.WriteLine(report);
        var summary = Environment.GetEnvironmentVariable("GITHUB_STEP_SUMMARY");
        if (!string.IsNullOrEmpty(summary)) File.AppendAllText(summary, report + "\n");
    }

    static void Pump(int ms)
    {
        var frame = new DispatcherFrame();
        var timer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(ms) };
        timer.Tick += (_, _) => { timer.Stop(); frame.Continue = false; };
        timer.Start();
        Dispatcher.PushFrame(frame);
    }

    static string Run()
    {
        SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(Dispatcher.CurrentDispatcher));
        if (Application.Current == null)
        {
            var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
            app.Resources.MergedDictionaries.Add(new ResourceDictionary { Source = new Uri("pack://application:,,,/Pulse;component/Themes/Theme.xaml") });
        }
        var rep = Pulse.Core.TweakEngine.State.Report ??= new Pulse.Core.Reports.ReportState();
        if (rep.Sessions.Count == 0)
            rep.Sessions.Add(new Pulse.Core.Reports.PlaySession { Game = "VALORANT", Start = DateTime.Now.AddHours(-3), End = DateTime.Now.AddHours(-2.2), Frames = 700_000, FrameSeconds = 2900, AvgFps = 241, Low1 = 188 });

        var lines = new List<string> { "### Idle cost on Home", "", "| Window | Processor (share of one core) | Layout passes per second | Private memory | Managed memory |", "|---|---|---|---|---|" };
        foreach (var (w, h) in new[] { (1280, 720), (1920, 1080), (2560, 1440) })
        {
            var win = new Pulse.MainWindow { Width = w, Height = h, Left = 0, Top = 0, WindowStartupLocation = WindowStartupLocation.Manual };
            win.Show();
            win.Activate();
            Pump(6000);                    // let Home finish loading and its entrance motion settle
            int layouts = 0;
            EventHandler onLayout = (_, _) => layouts++;
            win.LayoutUpdated += onLayout;
            var p = Process.GetCurrentProcess();
            p.Refresh();
            var cpu0 = p.TotalProcessorTime;
            var clock = Stopwatch.StartNew();
            Pump(20000);
            p.Refresh();
            double secs = clock.Elapsed.TotalSeconds;
            double share = (p.TotalProcessorTime - cpu0).TotalSeconds / secs * 100;
            win.LayoutUpdated -= onLayout;
            GC.Collect(); GC.WaitForPendingFinalizers(); GC.Collect();
            p.Refresh();
            lines.Add($"| {w}×{h} | {share:0.0}% | {layouts / secs:0.0} | {p.PrivateMemorySize64 / 1048576.0:0} MB | {GC.GetTotalMemory(false) / 1048576.0:0} MB |");
            win.Close();
            Pump(1000);
        }
        lines.Add("");
        lines.Add("Measured over 20 seconds after Home settled, on GitHub's Windows test machine (software drawing, so drawing shows up as processor time).");
        return string.Join("\n", lines);
    }
}
