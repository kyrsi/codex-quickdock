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
            var parent = WindowHost.FindCodex();
            if (parent == 0)
            {
                Status("请先打开 Microsoft Store 版 Codex 主窗口，然后重启 QuickDock。");
                return 2;
            }
            var path = Path.Combine(Base, "local", "projects.json");
            if (!File.Exists(path) && new DirectoryInfo(Base).Name.Equals("dist", StringComparison.OrdinalIgnoreCase))
                path = Path.GetFullPath(Path.Combine(Base, "..", "local", "projects.json"));
            var projects = File.Exists(path) ? JsonSerializer.Deserialize<Project[]>(File.ReadAllText(path)) ?? [] : [];
            using var cancel = new CancellationTokenSource();
            var dispatcher = Dispatcher.CurrentDispatcher;
            SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(dispatcher));
            void Navigate(string uri) => Process.Start(new ProcessStartInfo(uri) { UseShellExecute = true })?.Dispose();
            var dock = new Dock(projects, Navigate, cancel.Token);
            using var host = new WindowHost(parent, dock);
            var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(65) };
            void Exit()
            {
                timer.Stop();
                cancel.Cancel();
                if (!dispatcher.HasShutdownStarted) dispatcher.BeginInvokeShutdown(DispatcherPriority.Normal);
            }
            host.Closed += Exit;
            long nextCheck = 0;
            string? latest = null;
            timer.Tick += (_, _) =>
            {
                if (stop.WaitOne(0)) { Exit(); return; }
                host.Position();
                if (host.Visible) dock.RefreshActivity();
                if (Environment.TickCount64 >= nextCheck && host.Attached)
                {
                    nextCheck = Environment.TickCount64 + 1500;
                    var state = $"owned={host.Attached} shown={host.Visible} centerHit={host.InputExposed()} bounds={host.Bounds} projects={projects.Length}";
                    if (state != latest) Status(state);
                    latest = state;
                }
            };
            timer.Start();
            dock.Load();
            Dispatcher.Run();
            host.Closed -= Exit;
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
