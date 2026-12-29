using System.Diagnostics;
using System.IO;
using System.Text.Json;
using System.Windows.Threading;

namespace QuickDock;

internal static class Program
{
    const string StopEvent = @"Local\QuickDock.Codex.Stop.0.1";
    static readonly string Base = AppContext.BaseDirectory;
    static void Status(string message)
    {
        try { File.WriteAllText(Path.Combine(Base, "quickdock.status"), $"{DateTime.Now:s} {message}"); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Debug.WriteLine(ex.Message); }
    }

    [STAThread]
    static int Main(string[] args)
    {
        var test = args.Contains("--self-test");
        try
        {
            if (test) { SmokeTest.Run(); return 0; }
            if (args.Contains("--stop"))
            {
                if (EventWaitHandle.TryOpenExisting(StopEvent, out var signal))
                    using (signal) signal.Set();
                return 0;
            }
            using var stop = new EventWaitHandle(false, EventResetMode.AutoReset, StopEvent, out var created);
            if (!created) return 0;
            bool follow = args.Contains("--follow");
            var path = Path.Combine(Base, "local", "projects.json");
            if (!File.Exists(path) && new DirectoryInfo(Base).Name.Equals("dist", StringComparison.OrdinalIgnoreCase))
                path = Path.GetFullPath(Path.Combine(Base, "..", "local", "projects.json"));
            var projects = File.Exists(path) ? JsonSerializer.Deserialize<Project[]>(File.ReadAllText(path)) ?? [] : [];
            var dispatcher = Dispatcher.CurrentDispatcher;
            SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(dispatcher));
            void Navigate(string uri) => Process.Start(new ProcessStartInfo(uri) { UseShellExecute = true })?.Dispose();
            string? latest = null;
            void Report(string message)
            {
                var state = $"follow={follow} {message}";
                if (latest != state) Status(state);
                latest = state;
            }
            using var lifetime = new DockLifetime(follow, WindowHost.FindCodex,
                token => new Dock(projects, Navigate, token), dock => dock.Load(), Report);
            var timer = new DispatcherTimer();
            var accountTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(15) };
            accountTimer.Tick += (_, _) => lifetime.Host?.CheckProfile();
            long nextCheck = 0;
            void Tick()
            {
                if (stop.WaitOne(0) || lifetime.Stopped)
                {
                    accountTimer.Stop();
                    timer.Stop();
                    if (!dispatcher.HasShutdownStarted) dispatcher.BeginInvokeShutdown(DispatcherPriority.Normal);
                    return;
                }
                lifetime.Poll();
                var host = lifetime.Host;
                accountTimer.IsEnabled = host != null;
                timer.Interval = TimeSpan.FromMilliseconds(host == null ? 1500 : 65);
                if (host == null) { nextCheck = 0; return; }
                if (Environment.TickCount64 >= nextCheck && host.Attached)
                {
                    nextCheck = Environment.TickCount64 + 1500;
                    Report($"owned={host.Attached} shown={host.Visible} centerHit={host.InputExposed()} bounds={host.Bounds} projects={projects.Length}");
                }
            }
            timer.Tick += (_, _) => Tick();
            Tick();
            if (lifetime.Stopped) return 2;
            timer.Start();
            Dispatcher.Run();
            Status("stopped");
            return 0;
        }
        catch (Exception error)
        {
            if (test) File.WriteAllText(Path.Combine(Base, "test.txt"), error.ToString());
            else Status($"error {error.GetBaseException().GetType().Name} {error.GetBaseException().Message}");
            return 1;
        }
    }
}
