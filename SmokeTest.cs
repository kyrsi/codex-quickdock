using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace QuickDock;

internal static class SmokeTest
{
    [DllImport("user32.dll")]
    static extern bool MoveWindow(nint hwnd, int x, int y, int width, int height, bool redraw);
    [DllImport("user32.dll")] static extern nint GetWindow(nint hwnd, int cmd);
    [DllImport("user32.dll")] static extern int GetWindowLong(nint hwnd, int index);
    [DllImport("user32.dll")] static extern bool GetWindowRect(nint hwnd, out BoundsRect bounds);
    [DllImport("user32.dll")] static extern bool ClientToScreen(nint hwnd, ref Position position);
    [StructLayout(LayoutKind.Sequential)] struct BoundsRect { public int X, Y, Right, Bottom; }
    [StructLayout(LayoutKind.Sequential)] struct Position { public int X, Y; }
    // Use only a synthetic, hidden parent. Neither the real app nor its links are opened.
    internal static void Run()
    {
        var lines = new List<string>();
        void Verify(bool ok, string name)
        {
            if (!ok) throw new Exception("Failed: " + name);
            lines.Add("PASS " + name);
        }
        using var parent = new HwndSource(new HwndSourceParameters("QuickDock test")
        {
            WindowStyle = 0x00cf0000, Width = 1050, Height = 800, PositionX = -32000, PositionY = -32000
        });
        var link = "";
        const string id = "01234567-89ab-4def-9123-456789abcdef";
        var dock = new Dock([new("DemoAI", @"C:\Windows"), new("AI Studio", @"D:\Work\AI Studio"),
                             new("AI Notes", @"D:\Notes"), new("AI Lab", @"C:\Work\AI Lab")],
            s => link = s, CancellationToken.None,
            [new(id, @"\\?\C:\Windows", "整理项目文档", 1785000000, false),
             new(Guid.NewGuid().ToString(), @"D:\Notes", "", 1784000000, false)],
            new ActivitySnapshot([id], 2, 0, null));
        Verify(!ActivityIndex.StartedThisBoot(0, 100) && !ActivityIndex.StartedThisBoot(50, 100)
            && ActivityIndex.StartedThisBoot(110, 100), "ignore missing and pre-boot starts");
        using var host = new WindowHost(parent.Handle, dock);
        void Pump()
        {
            Dispatcher.CurrentDispatcher.Invoke(DispatcherPriority.ApplicationIdle, new Action(() => { }));
            dock.UpdateLayout();
        }
        void Picture(string filename)
        {
            Pump();
            var scale = 1.5;
            var bmp = new RenderTargetBitmap((int)Math.Ceiling(dock.ActualWidth * scale),
                (int)Math.Ceiling(dock.ActualHeight * scale), 96 * scale, 96 * scale, PixelFormats.Pbgra32);
            bmp.Render(dock);
            var enc = new PngBitmapEncoder();
            enc.Frames.Add(BitmapFrame.Create(bmp));
            using var stream = File.Create(Path.Combine(AppContext.BaseDirectory, filename));
            enc.Save(stream);
        }
        void Click(Button button) => button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        var go = (Button)dock.FindName("Send");
        var hwnd = ((HwndSource)PresentationSource.FromVisual(dock)).Handle;
        Verify(host.Attached && GetWindow(hwnd, 4) == parent.Handle &&
               (GetWindowLong(hwnd, -16) & 0x40000000) == 0, "owned surface above host render children");
        var ex = GetWindowLong(hwnd, -20);
        Verify((ex & 0x80) != 0 && (ex & (0x08 | 0x08000000)) == 0, "focusable tool window without global topmost");
        Verify(!host.Visible, "hidden host keeps dock hidden");
        void CheckPosition()
        {
            var origin = new Position();
            Verify(ClientToScreen(parent.Handle, ref origin) && GetWindowRect(hwnd, out var actual)
                && actual.X == origin.X + host.Bounds.X && actual.Y == origin.Y + host.Bounds.Y,
                "convert client location to screen coordinates");
        }
        CheckPosition();
        Picture("rest.png");
        Verify(dock.ActualHeight >= 87 && dock.ActualWidth >= 327,
            $"DPI-safe panel size ({dock.ActualWidth}x{dock.ActualHeight}, scale={VisualTreeHelper.GetDpi(dock).DpiScaleX})");
        var rest = host.Bounds;
        dock.Query.Text = "AI";
        Picture("list.png");
        Verify(dock.Choices.Items.Count == 4 && host.Bounds.Y < rest.Y &&
            host.Bounds.H + host.Bounds.Y == rest.H + rest.Y, "four matches expand up");
        Click(go);
        Verify(link == "", "no ambiguous jump");
        dock.Query.Text = "帮我跳转到 DemoAI 并开一个新的对话";
        Verify(dock.Choices.SelectedIndex == 0 && dock.Choices.Items.Count == 1, "command resolves label");
        Click(go);
        Verify(link == "codex://threads/new?path=C%3A%5CWindows" && host.Bounds == rest, "blank chat link and close");
        Click(dock.Recent);
        Verify(dock.Choices.Items.Count == 2 && ((Row)dock.Choices.Items[1]).Primary == "未命名对话", "recent, original empty name");
        dock.Query.Text = "DemoAI";
        Verify(dock.Choices.Items.Count == 1, "match extended cwd to project");
        dock.Query.Text = "";
        Click(dock.Running);
        Verify(dock.Choices.Items.Count == 1 && ((Row)dock.Choices.Items[0]).Target == id,
            "turn index shows running chat despite notLoaded app-server status");
        Click(go);
        Verify(link == "codex://threads/" + id, "existing thread link");
        host.Collapse(true);
        Verify(host.Bounds.H < rest.H, "collapse");
        host.Collapse(false);
        Verify(host.Bounds == rest, "expand");
        MoveWindow(parent.Handle, -31500, -31000, 1050, 800, false);
        host.Position();
        CheckPosition();
        MoveWindow(parent.Handle, -31000, -31000, 1050, 720, false);
        Pump();
        host.Position();
        Verify(rest.Y - host.Bounds.Y == 80 && host.Bounds.X == rest.X, "anchor on move and resize");
        CheckPosition();
        host.Dispose();
        Verify(!host.Attached && !parent.IsDisposed, "detach leaves parent intact");
        File.WriteAllLines(Path.Combine(AppContext.BaseDirectory, "test.txt"), lines);
    }
}
