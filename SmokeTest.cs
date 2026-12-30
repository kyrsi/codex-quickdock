using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Input;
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
    [DllImport("user32.dll")] static extern bool SetWindowPos(nint hwnd, nint after, int x, int y, int w, int h, uint flags);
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
        Verify(ProfileMenu.InAccountRow(30, 28, 1, 328) && ProfileMenu.InAccountRow(420, 42, 1.5, 328)
            && !ProfileMenu.InAccountRow(30, 82, 1, 328) && !ProfileMenu.InAccountRow(360, 27, 1, 328),
            "account row respects DPI and excludes chat and dock");
        // Only show our own test host, off-screen and without activation.
        const uint noActivateOrMove = 0x17;
        SetWindowPos(parent.Handle, 0, 0, 0, 0, 0, noActivateOrMove | 0x40);
        host.Position();
        var openBounds = host.Bounds;
        Verify(host.Visible, "test dock visible before account press");
        void Gesture(long time, bool down = false, bool account = false, bool escKey = false, bool active = true)
        {
            host.Profile.Update(time, active, down, account, escKey);
            host.Position();
        }
        Gesture(0, account: true);
        Gesture(10, down: true);
        Gesture(20, down: true, account: true);
        Gesture(30);
        Verify(host.Visible, "hover, normal click and drag into account row leave dock visible");
        Gesture(50, down: true, account: true);
        Gesture(100, down: true, account: true);
        Gesture(200);
        Gesture(60000);
        Verify(!host.Visible && host.Attached, "account press fully hides the overlay until dismissal");
        Gesture(60100, down: true);
        Gesture(60200);
        Verify(!host.Visible, "menu click and close animation remain unobstructed");
        Gesture(60400);
        Verify(host.Visible && host.Bounds == openBounds && dock.Choices.Items.Count == 1 &&
               ((Row)dock.Choices.Items[0]).Target == id, "restore running selection and geometry after dismissal");
        Gesture(61000, down: true, account: true);
        Gesture(61100);
        Gesture(61200, escKey: true);
        Gesture(61400);
        Verify(host.Visible, "escape restores dock");
        Gesture(62000, down: true, account: true);
        Gesture(62100);
        Gesture(62200, down: true, account: true);
        Gesture(62300);
        Gesture(62500);
        Verify(host.Visible, "second account click restores dock");
        Gesture(63000, down: true, account: true);
        Gesture(63100, active: false);
        Verify(host.Visible, "switching apps clears transient hide");
        Click(go);
        Verify(link == "codex://threads/" + id, "existing thread link");
        Click(dock.Menu);
        Picture("settings.png");
        Verify(dock.Options.Visibility == Visibility.Visible && host.Bounds.Y + host.Bounds.H == rest.Y + rest.H,
            "settings open upwards");
        Click(dock.Narrow);
        Verify(dock.PanelWidth == 312 && dock.WidthValue.Text == "312" && dock.Options.Visibility == Visibility.Visible,
            "shrink without closing settings");
        for (int i = 0; i < 10; i++) Click(dock.Narrow);
        Picture("settings-small.png");
        Verify(dock.PanelWidth == 224 && !dock.Narrow.IsEnabled, "minimum width");
        for (int i = 0; i < 15; i++) Click(dock.Widen);
        Verify(dock.PanelWidth == 416 && !dock.Widen.IsEnabled, "maximum width");
        Click(dock.ResetWidth);
        Verify(dock.PanelWidth == 328 && dock.Widen.IsEnabled && dock.Narrow.IsEnabled, "restore default width");
        Click(dock.MinimizeButton);
        Picture("compact.png");
        Verify(host.Bounds.H < rest.H, "collapse");
        Gesture(64000, down: true, account: true);
        Gesture(64100);
        Verify(!host.Visible && dock.PanelWidth == 36, "compact button also makes room for menu");
        Gesture(64200, down: true);
        Gesture(64300);
        Gesture(64500);
        Verify(host.Visible && dock.PanelWidth == 36, "restore compact button without expanding");
        Click(dock.Compact);
        Verify(host.Bounds == rest && dock.Options.Visibility == Visibility.Collapsed, "expand and dismiss settings");
        Click(dock.Recent);
        dock.Query.Text = "DemoAI";
        Gesture(65000, down: true, account: true);
        Gesture(65100);
        Gesture(65200, escKey: true);
        Gesture(65400);
        Verify(host.Visible && dock.Query.Text == "DemoAI" && dock.Results.Visibility == Visibility.Visible,
            "profile hide preserves typed filter and list");
        SetWindowPos(parent.Handle, 0, 0, 0, 0, 0, noActivateOrMove | 0x80);
        host.Position();
        Click(dock.Menu);
        Verify(dock.Results.Visibility == Visibility.Collapsed, "settings replace results");
        link = "";
        Click(go);
        Verify(link == "" && dock.Results.Visibility == Visibility.Visible && dock.Query.Text == "DemoAI"
            && dock.Choices.Items.Count == 1 && ((Row)dock.Choices.Items[0]).Target == id, "return to query without stale jump");
        Click(dock.Menu);
        Click(dock.Running);
        Verify(dock.Options.Visibility == Visibility.Collapsed && dock.Results.Visibility == Visibility.Visible,
            "mode switch replaces settings");
        Click(dock.Menu);
        var esc = new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(dock), 0, Key.Escape)
            { RoutedEvent = Keyboard.PreviewKeyDownEvent };
        dock.Menu.RaiseEvent(esc);
        Verify(esc.Handled && dock.Options.Visibility == Visibility.Collapsed && dock.Results.Visibility == Visibility.Visible
               && dock.Query.Text == "DemoAI", "escape restores search");
        dock.CloseResults();
        MoveWindow(parent.Handle, -31500, -31000, 1050, 800, false);
        host.Position();
        CheckPosition();
        MoveWindow(parent.Handle, -31000, -31000, 1050, 720, false);
        Pump();
        host.Position();
        Verify(rest.Y - host.Bounds.Y == 80 && host.Bounds.X == rest.X, "anchor on move and resize");
        CheckPosition();
        bool quit = false;
        dock.Quit += () => quit = true;
        Theme.ApplyDark(dock);
        dock.Query.Text = "";
        Click(dock.New);
        dock.CloseResults();
        Click(dock.Menu);
        Picture("settings-dark.png");
        Verify(((SolidColorBrush)dock.Background).Color.R == 0x21 && dock.WidthValue.Text == "328",
            "dark settings theme");
        Click(dock.ExitButton);
        Verify(quit, "exit button requests shutdown");
        host.Dispose();
        Verify(!host.Attached && !parent.IsDisposed, "detach leaves parent intact");
        const string paper = "12345678-abcd-4def-abcd-456789012345";
        const string notes = "22345678-abcd-4def-abcd-456789012345";
        var index = new ActivitySnapshot(["running"], 7, 0, null)
        {
            Completed = [paper, notes, "read", "unknown", "running", "live"]
        };
        Session[] inbox =
        [
            new(paper, @"D:\Work\Paperlight", "整理画布缩放的测试结果", 1785000000, false, true),
            new(notes, @"D:\Work\Pine Notes", "导出本周的阅读清单", 1784997500, false, true),
            new("read", "", "已查看", 1784997000, false, false),
            new("unknown", "", "没有回执", 1784996900, false),
            new("running", "", "本机运行中", 1784996800, false, true),
            new("live", "", "服务运行中", 1784996700, true, true),
            new("failed", "", "没有完成", 1784996600, false, true)
        ];
        link = "";
        dock = new Dock([], s => link = s, CancellationToken.None, inbox, index);
        using var inboxHost = new WindowHost(parent.Handle, dock);
        Click(dock.Completed);
        Picture("completed.png");
        Verify(dock.Choices.Items.Cast<Row>().Select(r => r.Target).SequenceEqual([paper, notes])
            && dock.Choices.Items.Cast<Row>().All(r => r.BlueDot), "only completed, unread, inactive sessions");
        Verify(!index.FinishedUnread(inbox[0] with { Unread = false }), "read receipt removes completed result");
        Verify(JumpLogic.Parse("查看蓝点", Mode.New) == ("", Mode.Completed)
            && JumpLogic.Parse("Paperlight 已完成", Mode.New) == ("Paperlight", Mode.Completed)
            && JumpLogic.Parse("未读 Pine", Mode.Recent) == ("Pine", Mode.Completed), "completed query aliases");
        Click(dock.Menu);
        for (int i = 0; i < 8; i++) Click(dock.Narrow);
        Click(dock.Menu);
        Picture("completed-narrow.png");
        Verify(dock.PanelWidth == 224 && dock.CompletedGlyph.Visibility == Visibility.Collapsed &&
               dock.Tabs.Children.Cast<Button>().All(b => ((StackPanel)b.Content).DesiredSize.Width <= b.ActualWidth - 2),
               "all five labels fit in narrow mode");
        dock.Query.Text = "Paperlight";
        Verify(dock.Choices.Items.Count == 1 && ((Row)dock.Choices.Items[0]).Target == paper,
            "completed project filter");
        dock.Query.Text = "阅读";
        Verify(dock.Choices.Items.Count == 1 && ((Row)dock.Choices.Items[0]).Target == notes,
            "completed title filter");
        Click(dock.Send);
        Verify(link == "codex://threads/" + notes, "open selected unread conversation");
        inboxHost.Dispose();

        link = "";
        var groupChats = new[] { inbox[0], inbox[1] with { Title = "查看最近" },
            inbox[0] with { Id = "other", Title = "同目录未分组" } };
        const string layout = """
            {"old":{"sections":[{"id":"old","name":"old","itemKeys":["codex:thread:local:foreign"]}]},
             "current":{"sectionOrder":["custom:b","custom:a"],"sections":[
              {"id":"a","name":"草稿","itemKeys":["codex:thread:local:other"]},
              {"id":"b","name":"画布工作组","itemKeys":["codex:project:other","codex:thread:remote:other",
               "codex:thread:local:22345678-abcd-4def-abcd-456789012345",
               "codex:thread:local:12345678-abcd-4def-abcd-456789012345",
               "codex:thread:local:12345678-abcd-4def-abcd-456789012345"]}]}}
            """;
        var groups = SidebarGroups.Parse([layout], groupChats);
        Verify(groups.Items.Select(g => g.Id).SequenceEqual(["b","a"]), "sidebar order and account filtering");
        Verify(groups.Items[0].Chats.Select(s => s.Id).SequenceEqual([notes,paper]),
            "respect manual thread order, ignore folders, remote items, duplicates and unrelated same-directory chats");
        dock = new Dock([], s => link = s, CancellationToken.None, groupChats, index, groups);
        using var projectHost = new WindowHost(parent.Handle, dock);
        Click(dock.Projects);
        Picture("projects.png");
        Verify(dock.Choices.Items.Count == 2 && dock.Choices.Items[0] is Row { BlueDot: true } topGroup
            && topGroup.Badge.StartsWith("2 条"), "group shows correct count and unread marker");
        Verify(dock.Tabs.Children.Cast<Button>().All(b => ((StackPanel)b.Content).DesiredSize.Width <= b.ActualWidth - 2),
            "default width fits all tabs");
        Click(dock.New);
        dock.Query.Text = "查看 画布 的项目对话";
        Verify(dock.Choices.Items.Count == 1 && JumpLogic.Parse("项目组 画布", Mode.New) == ("画布", Mode.Projects),
            "group commands search sidebar names");
        Click(dock.Send);
        Picture("project-chats.png");
        Verify(link == "" && dock.Choices.Items.Cast<Row>().Select(r => r.Target).SequenceEqual([notes, paper])
            && dock.BackToProjects.Visibility == Visibility.Visible, "open cross-directory group without navigating");
        dock.Query.Text = "查看最近";
        Verify(dock.Choices.Items.Count == 1 && ((Row)dock.Choices.Items[0]).Target == notes,
            "literal command words in group titles");
        Click(dock.BackToProjects);
        Verify(dock.Query.Text == "画布" && dock.Choices.Items.Count == 1, "back restores group filter");
        Click(dock.Send);
        dock.Query.Text = "整理";
        Click(dock.Send);
        Verify(link == "codex://threads/" + paper && dock.BackToProjects.Visibility == Visibility.Collapsed,
            "open existing group chat and clear scope");
        projectHost.Dispose();

        // Exercise the real owned HWND destruction and re-creation path
        // with two disposable, off-screen owners, never the user's window.
        HwndSource NewOwner()
        {
            var owner = new HwndSource(new HwndSourceParameters("QuickDock lifecycle test")
            {
                WindowStyle = 0x00cf0000, Width = 1050, Height = 800, PositionX = -31000, PositionY = -31000
            });
            SetWindowPos(owner.Handle, 0, 0, 0, 0, 0, noActivateOrMove | 0x40);
            return owner;
        }
        nint current = 0;
        var loads = 0;
        Dock? mounted = null;
        CancellationToken mountedToken = default;
        using var follower = new DockLifetime(true, () => current,
            token => { mountedToken = token; return new Dock([], _ => { }, token, inbox, index); },
            d => { mounted = d; loads++; }, _ => { });
        follower.Poll();
        Verify(!follower.Stopped && follower.Host == null && loads == 0, "wait before Codex opens without loading sessions");
        using (var first = NewOwner())
        {
            current = first.Handle;
            follower.Poll();
            follower.Poll();
            Verify(follower.Host?.Visible == true && loads == 1, "attach once to the first Codex window");
        }
        current = 0;
        Pump();
        follower.Poll();
        Verify(!follower.Stopped && follower.Host == null && mountedToken.IsCancellationRequested,
            "return to idle and cancel outstanding work after owner closes");
        using (var second = NewOwner())
        {
            current = second.Handle;
            follower.Poll();
            Verify(follower.Host?.Visible == true && loads == 2 && !mountedToken.IsCancellationRequested,
                "automatically attach a fresh dock when Codex restarts");
            Click(mounted!.Completed);
            Verify(mounted.Choices.Items.Count == 2, "completed unread tab still works on restart");
            Click(mounted.Menu);
            Click(mounted.ExitButton);
            follower.Poll();
            Verify(follower.Stopped && loads == 2, "manual quit stops following");
            follower.Dispose();
            Verify(!second.IsDisposed && mountedToken.IsCancellationRequested, "shutdown leaves the owner alive");
        }
        File.WriteAllLines(Path.Combine(AppContext.BaseDirectory, "test.txt"), lines);
    }
}
