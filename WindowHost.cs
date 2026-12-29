using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Threading;

namespace QuickDock;

// Chromium's render child can cover other WS_CHILD windows. Use an owned
// popup with its own surface. Never move or change the style of the owner.
internal sealed class WindowHost : IDisposable
{
    [StructLayout(LayoutKind.Sequential)]
    struct Rect { public int Left, Top, Right, Bottom; }
    [StructLayout(LayoutKind.Sequential)]
    struct NativePoint { public int X, Y; }
    [DllImport("user32.dll")] static extern bool GetClientRect(nint window, out Rect rect);
    [DllImport("user32.dll")] static extern bool ClientToScreen(nint window, ref NativePoint point);
    [DllImport("user32.dll")] static extern bool GetWindowRect(nint window, out Rect rect);
    [DllImport("user32.dll")] static extern nint WindowFromPoint(NativePoint point);
    [DllImport("user32.dll")] static extern nint GetAncestor(nint window, uint flags);
    [DllImport("user32.dll")] static extern bool GetCursorPos(out NativePoint point);
    [DllImport("user32.dll")] static extern bool ScreenToClient(nint window, ref NativePoint point);
    [DllImport("user32.dll")] static extern short GetAsyncKeyState(int key);
    [DllImport("user32.dll")] static extern int GetSystemMetrics(int index);
    [DllImport("user32.dll")] static extern bool IsIconic(nint window);
    [DllImport("user32.dll")] internal static extern bool IsWindowVisible(nint window);
    [DllImport("user32.dll")] static extern uint GetDpiForWindow(nint window);
    [DllImport("user32.dll")] static extern nint GetForegroundWindow();
    [DllImport("user32.dll")] static extern nint GetWindow(nint window, int cmd);
    [DllImport("dwmapi.dll")] static extern int DwmGetWindowAttribute(nint window, int attribute, out int value, int size);
    [DllImport("user32.dll", SetLastError = true)]
    static extern bool SetWindowPos(nint window, nint after, int x, int y, int w, int h, uint flags);
    [DllImport("user32.dll")] static extern int SetWindowRgn(nint window, nint region, bool redraw);
    [DllImport("gdi32.dll")] static extern nint CreateRoundRectRgn(int l, int t, int r, int b, int ew, int eh);
    [DllImport("gdi32.dll")] static extern bool DeleteObject(nint obj);

    internal static nint FindCodex()
    {
        nint found = 0;
        var foreground = GetForegroundWindow();
        foreach (var process in Process.GetProcessesByName("ChatGPT").Concat(Process.GetProcessesByName("Codex")))
        {
            using (process)
            {
                try
                {
                    var hwnd = process.MainWindowHandle;
                    if (hwnd == 0 || !IsWindowVisible(hwnd)) continue;
                    var exe = process.MainModule?.FileName;
                    if (exe == null || !exe.Contains(@"\WindowsApps\OpenAI.Codex_", StringComparison.OrdinalIgnoreCase)
                        || !string.Equals(System.IO.Path.GetFileName(System.IO.Path.GetDirectoryName(exe)), "app",
                                         StringComparison.OrdinalIgnoreCase)) continue;
                    if (found == 0 || hwnd == foreground) found = hwnd;
                }
                catch (Exception ex) when (ex is Win32Exception or InvalidOperationException) { /* process has exited */ }
            }
        }
        return found;
    }

    readonly HwndSource source;
    readonly nint parent;
    readonly Dock dock;
    internal ProfileMenu Profile { get; } = new();
    internal (int X, int Y, int W, int H) Bounds { get; private set; }
    internal bool Attached => !source.IsDisposed && GetWindow(source.Handle, 4 /* GW_OWNER */) == parent;
    internal bool OwnerVisible => IsWindowVisible(parent);
    internal bool Visible => Attached && IsWindowVisible(source.Handle);
    internal bool InputExposed()
    {
        if (!Visible || !GetWindowRect(source.Handle, out var r)) return false;
        var center = new NativePoint { X = (r.Left + r.Right) / 2, Y = (r.Bottom + r.Top) / 2 };
        return WindowFromPoint(center) == source.Handle;
    }
    internal event Action? Closed;

    internal WindowHost(nint parent, Dock dock)
    {
        this.parent = parent;
        this.dock = dock;
        NativePoint initial = default;
        ClientToScreen(parent, ref initial);
        var settings = new HwndSourceParameters("QuickDock")
        {
            ParentWindow = parent,
            WindowStyle = unchecked((int)0x86000000), // WS_POPUP | WS_CLIPCHILDREN | WS_CLIPSIBLINGS
            ExtendedWindowStyle = 0x80, // WS_EX_TOOLWINDOW; can receive focus on click
            PositionX = initial.X + 10, PositionY = initial.Y + 64, Width = 1, Height = 1,
            TreatAsInputRoot = true
        };
        source = new HwndSource(settings);
        source.SizeToContent = SizeToContent.Manual;
        source.Disposed += (_, _) => Closed?.Invoke();
        source.RootVisual = dock;
        dock.LayoutChanged += Position;
        try
        {
            if (!Attached) throw new InvalidOperationException("未能将 QuickDock 连接到 Codex 窗口。");
            Position();
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    // No input interception. Only the foreground Codex window (or its own
    // dock) is eligible. Only hit-test a new press, in owner coordinates.
    internal void CheckProfile()
    {
        if (source.IsDisposed) return;
        var foreground = GetForegroundWindow();
        var active = foreground == parent || foreground == source.Handle;
        bool down = active && GetAsyncKeyState(GetSystemMetrics(23 /* SM_SWAPBUTTON */) != 0 ? 2 : 1) < 0;
        bool escape = active && Profile.Hidden && GetAsyncKeyState(0x1B /* VK_ESCAPE */) < 0;
        bool onAccount = false;
        if (Profile.NeedsHitTest(down) && GetCursorPos(out var pt) &&
            GetAncestor(WindowFromPoint(pt), 2 /* GA_ROOT */) == parent &&
            ScreenToClient(parent, ref pt) && GetClientRect(parent, out var area))
        {
            onAccount = ProfileMenu.InAccountRow(pt.X, area.Bottom - pt.Y,
                GetDpiForWindow(parent) / 96.0, dock.ExpandedWidth);
        }
        if (Profile.Update(Environment.TickCount64, active, down, onAccount, escape)) Position();
    }

    internal void Position()
    {
        if (!Attached || !GetClientRect(parent, out var rect)) { Closed?.Invoke(); return; }
        const uint keepOrder = 0x0010 | 0x0004 | 0x0200; // NOACTIVATE | NOZORDER | NOOWNERZORDER
        if (IsIconic(parent) || rect.Right == 0 || rect.Bottom == 0)
        {
            if (Visible) SetWindowPos(source.Handle, 0, 0, 0, 0, 0, keepOrder | 0x83); // hide, no move/resize
            return;
        }
        var show = !Profile.Hidden && IsWindowVisible(parent) &&
            (DwmGetWindowAttribute(parent, 14 /* DWMWA_CLOAKED */, out int cloaked, sizeof(int)) != 0 || cloaked == 0);
        NativePoint origin = default;
        if (!ClientToScreen(parent, ref origin)) return;
        // The owner's monitor may have a different DPI from the popup's
        // WPF target during a move. Size to the units actually being drawn.
        var scale = source.CompositionTarget?.TransformToDevice.M11 ?? 1.0;
        int Px(int n) => (int)Math.Round(n * scale);
        var ownerScale = GetDpiForWindow(parent) / 96.0;
        var x = (int)Math.Round(10 * ownerScale);
        var w = Math.Max(1, Math.Min(Px(dock.PanelWidth), rect.Right - x * 2));
        var h = Math.Max(1, Math.Min(Px(dock.PanelHeight), rect.Bottom - Px(64)));
        var y = Math.Max(0, rect.Bottom - (int)Math.Round(56 * ownerScale) - h);
        var left = origin.X + x;
        var top = origin.Y + y;
        var sameSize = Bounds.W == w && Bounds.H == h;
        if (sameSize && show == Visible && GetWindowRect(source.Handle, out var actual) &&
            actual.Left == left && actual.Top == top && actual.Right == left + w && actual.Bottom == top + h)
        {
            Bounds = (x, y, w, h);
            return;
        }
        if (!SetWindowPos(source.Handle, 0, left, top, w, h, keepOrder | (show ? 0x40u : 0x80u)))
            throw new Win32Exception(Marshal.GetLastWin32Error());
        if (!sameSize)
        {
            var region = CreateRoundRectRgn(0, 0, w + 1, h + 1, Px(26), Px(26));
            if (region != 0 && SetWindowRgn(source.Handle, region, true) == 0) DeleteObject(region);
        }
        Bounds = (x, y, w, h);
    }

    public void Dispose()
    {
        dock.LayoutChanged -= Position;
        if (!source.IsDisposed) source.Dispose();
    }
}
