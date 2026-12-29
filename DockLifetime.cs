using System.ComponentModel;

namespace QuickDock;

// One session per Codex window. Leave all UI, account polling and
// conversation resources behind when that window is destroyed.
internal sealed class DockLifetime(
    bool follow, Func<nint> findWindow, Func<CancellationToken, Dock> makeDock,
    Action<Dock> load, Action<string> report) : IDisposable
{
    CancellationTokenSource? session;
    Dock? dock;
    bool closed;
    internal WindowHost? Host { get; private set; }
    internal bool Stopped { get; private set; }

    internal void Poll()
    {
        if (Stopped) return;
        if (Host != null)
        {
            Host.Position();
            if (!closed && Host.Attached && (!follow || Host.OwnerVisible))
            {
                if (Host.Visible) dock!.RefreshActivity();
                return;
            }
            Detach();
            if (!follow) { Stopped = true; return; }
        }

        var parent = findWindow();
        if (parent == 0)
        {
            if (follow) report("waiting for Codex");
            else
            {
                report("请先打开 Microsoft Store 版 Codex 主窗口，然后重启 QuickDock。");
                Stopped = true;
            }
            return;
        }

        session = new CancellationTokenSource();
        dock = makeDock(session.Token);
        try
        {
            Host = new WindowHost(parent, dock);
        }
        catch (Exception ex) when (follow && ex is Win32Exception or InvalidOperationException)
        {
            // Windows can retire a startup window between discovery and attach.
            Detach();
            report($"waiting to reattach: {ex.Message}");
            return;
        }
        Host.Closed += OnClosed;
        dock.Quit += OnQuit;
        load(dock);
    }

    void OnClosed() => closed = true;
    void OnQuit() => Stopped = true;

    void Detach()
    {
        if (dock != null) dock.Quit -= OnQuit;
        if (Host != null) Host.Closed -= OnClosed;
        session?.Cancel();
        Host?.Dispose();
        session?.Dispose();
        session = null;
        Host = null;
        dock = null;
        closed = false;
    }

    public void Dispose()
    {
        Stopped = true;
        Detach();
    }
}
