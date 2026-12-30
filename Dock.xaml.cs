using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace QuickDock;

internal record Row(string Primary, string Secondary, string Badge, string Tip, string Target, bool Create,
    bool BlueDot = false, string? GroupId = null);

public partial class Dock : UserControl
{
    IReadOnlyList<Project> projects;
    readonly bool discoverProjects;
    readonly Action<string> navigate;
    readonly CancellationToken token;
    IReadOnlyList<Session>? sessions;
    ActivitySnapshot activity = new([], 0, 0, null);
    bool checking;
    long nextPoll;
    Mode preferred, action;
    SidebarGroups sidebar = new([]);
    string? groupId;
    string projectFilter = "";
    bool loading, ignoreText;
    string? failure;
    DateTime refreshed;
    internal event Action? LayoutChanged;
    const int DefaultWidth = 328, Narrowest = 224, Widest = 416;
    int panelWidth = DefaultWidth;
    bool restoreResults;
    bool OptionsOpen => Options.Visibility == Visibility.Visible;
    internal event Action? Quit;
    internal int ExpandedWidth => panelWidth;
    internal int PanelWidth => Compact.Visibility == Visibility.Visible ? 36 : panelWidth;
    internal int PanelHeight => Compact.Visibility == Visibility.Visible ? 32
        : OptionsOpen ? 88 + 127
        : Results.Visibility == Visibility.Visible
        ? 88 + 37 + (Choices.Items.Count == 0 ? 60 : Math.Min(4, Choices.Items.Count) * 46)
        : 88;

    internal Dock(IReadOnlyList<Project> projects, Action<string> navigate, CancellationToken token,
        IReadOnlyList<Session>? initialSessions = null, ActivitySnapshot? initialActivity = null,
        SidebarGroups? initialGroups = null)
    {
        this.projects = projects;
        discoverProjects = projects.Count == 0;
        this.navigate = navigate;
        this.token = token;
        sessions = initialSessions;
        if (initialGroups != null) sidebar = initialGroups;
        if (initialActivity != null) activity = initialActivity;
        if (sessions != null) refreshed = DateTime.UtcNow;
        InitializeComponent();
        Theme.Apply(this);
        UpdateTabs(Mode.New);
        UpdateWidth();
        Query.GotKeyboardFocus += (_, _) => DismissOptions();
        IsKeyboardFocusWithinChanged += (_, _) =>
        {
            if (!IsKeyboardFocusWithin && OptionsOpen)
                Dispatcher.BeginInvoke(new Action(() => { if (!IsKeyboardFocusWithin) DismissOptions(); }));
        };
    }

    void UpdateTabs(Mode mode)
    {
        action = mode;
        foreach (Button button in Tabs.Children)
        {
            var selected = (string)button.Tag == mode.ToString();
            button.Background = selected ? (Brush)Resources["Tint"] : Brushes.Transparent;
            button.Foreground = (Brush)Resources[selected ? "Accent" : "Muted"];
        }
        BackToProjects.Visibility = groupId == null ? Visibility.Collapsed : Visibility.Visible;
        Hint.Text = mode switch
        {
            Mode.New => "输入项目名或指令",
            Mode.Projects => groupId == null ? "搜索侧边栏项目组" : "搜索组内对话",
            _ => "搜索项目或对话"
        };
        Hint.Visibility = Query.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    void Switch(object sender, RoutedEventArgs e)
    {
        preferred = Enum.Parse<Mode>((string)((Button)sender).Tag);
        var clean = groupId == null ? JumpLogic.Parse(Query.Text, preferred).Query
            : preferred == Mode.Projects ? projectFilter : "";
        groupId = null;
        if (clean != Query.Text) SetText(clean);
        ShowList();
        Query.Focus();
    }

    void SetText(string value)
    {
        ignoreText = true;
        Query.Text = value;
        Query.CaretIndex = value.Length;
        ignoreText = false;
    }

    void Typed(object sender, TextChangedEventArgs e)
    {
        if (!ignoreText) ShowList();
    }

    (string Query, Mode Action) CurrentQuery() => groupId == null
        ? JumpLogic.Parse(Query.Text, preferred) : (Query.Text.Trim(), Mode.Projects);

    void ReturnToProjects(object sender, RoutedEventArgs e)
    {
        groupId = null;
        SetText(projectFilter);
        ShowList();
        Query.Focus();
    }

    void ShowList()
    {
        if (OptionsOpen) SetOptions(false);
        var command = CurrentQuery();
        UpdateTabs(command.Action);
        Results.Visibility = Visibility.Visible;
        if (action != Mode.New && !loading &&
            DateTime.UtcNow - refreshed > TimeSpan.FromSeconds(action is Mode.Completed or Mode.Projects ? 5 : 30))
            Load();
        Populate(command.Query);
    }

    static string NormalizePath(string cwd) =>
        (cwd.StartsWith(@"\\?\") ? cwd[4..] : cwd).Replace('/', '\\').TrimEnd('\\');

    static string ShortPath(string path)
    {
        var parts = NormalizePath(path).Split('\\');
        return parts.Length > 3 ? "…\\" + string.Join('\\', parts[^2..]) : path;
    }

    void Populate(string key)
    {
        var matched = JumpLogic.Match(key, projects);
        if (action == Mode.New)
        {
            var rows = matched.Select(p => new Row(p.Label, ShortPath(p.Path), "新建", p.Path, p.Path, true)).ToList();
            Present(rows, rows.Count == 1 ? "在此项目中新建" : $"选择项目 · {rows.Count}",
                projects.Count == 0 ? loading ? "正在从本机 Codex 发现项目…" : failure ?? "暂无项目，请检查 local/projects.json。"
                    : "未找到项目，试试项目名或目录名。");
            return;
        }
        var label = action switch
        {
            Mode.Recent => "最近", Mode.Completed => "已完成未读",
            Mode.Projects => "项目组", _ => "运行中"
        };
        if (sessions == null || failure != null)
        {
            Present([], label, failure ?? "正在从本机 Codex 读取会话…");
            return;
        }
        var source = sessions;
        if (action == Mode.Projects)
        {
            if (groupId == null)
            {
                var rows = sidebar.Items.Where(g => g.Name.Contains(key, StringComparison.OrdinalIgnoreCase))
                    .Select(g => new Row(g.Name, g.Chats.First().Title, $"{g.Chats.Count} 条  ›",
                        g.Name, "group:" + g.Id, false, g.Chats.Any(activity.FinishedUnread), g.Id)).ToList();
                Present(rows, $"项目组 · {rows.Count}", sidebar.Error ?? (key.Length == 0
                    ? "顶部项目组中暂无本地对话。" : "没有匹配的项目组。"));
                return;
            }
            var group = sidebar.Items.FirstOrDefault(g => g.Id == groupId);
            if (group == null)
            {
                Present([], label, sidebar.Error ?? "此组已移除或已无本地对话，请返回项目组。");
                return;
            }
            label = group.Name;
            source = group.Chats;
        }
        var filtered = new List<Row>();
        foreach (var s in source)
        {
            var cwd = NormalizePath(s.Cwd);
            if (groupId != null && !s.Title.Contains(key, StringComparison.OrdinalIgnoreCase)) continue;
            var running = activity.Running(s);
            if (action == Mode.Running && !running) continue;
            var blueDot = activity.FinishedUnread(s);
            if (action == Mode.Completed && !blueDot) continue;
            var project = projects.FirstOrDefault(p => NormalizePath(p.Path).Equals(cwd, StringComparison.OrdinalIgnoreCase));
            var name = project?.Label ?? Path.GetFileName(cwd);
            if (groupId == null && key.Length > 0 && !(project != null && matched.Contains(project))
                && !name.Contains(key, StringComparison.OrdinalIgnoreCase)
                && !s.Title.Contains(key, StringComparison.OrdinalIgnoreCase)) continue;
            var title = string.IsNullOrWhiteSpace(s.Title) ? "未命名对话" : s.Title;
            var date = DateTimeOffset.FromUnixTimeSeconds(s.UpdatedAt).ToLocalTime();
            filtered.Add(new Row(title, name, running ? "活动中" : date.ToString("MM/dd HH:mm"),
                $"{title}\n{cwd}", s.Id, false, blueDot));
        }
        var message = "没有匹配的对话。";
        var heading = $"{label} · {filtered.Count}";
        if (action == Mode.Running)
        {
            if (activity.Error != null)
            {
                heading += " · 状态不完整";
                message = activity.Error + " 可在 Codex 按 Ctrl+Alt+U 查看活动。";
            }
            else if (key.Length == 0)
            {
                message = activity.Known == 0 && sessions.Count > 0
                    ? "本机会话暂无可读取的轮次状态。" : "目前没有检测到正在运行的本地对话。";
            }
        }
        if (action == Mode.Completed)
        {
            if (activity.Error != null)
                message = activity.Error + " 暂时无法判断完成状态。";
            else if (sessions.Count > 0 && !sessions.Any(s => s.Unread.HasValue))
                message = "当前 Codex 未提供未读回执，请更新桌面端后刷新。";
            else if (sessions.Count > 0 && activity.Known == 0)
                message = "暂时无法读取完成状态，请稍后刷新。";
            else if (key.Length == 0)
                message = "没有已完成但尚未查看的对话。";
            if (loading) heading += " · 刷新中";
        }
        Present(filtered, heading, message);
        if (groupId != null) Heading.ToolTip = heading;
        else if (action == Mode.Running)
            Heading.ToolTip = activity.Error ?? $"每两秒检查当前列表。{activity.Unconfirmed} 条缺少开始时间或早于本次系统启动的记录未计入。";
        else if (action == Mode.Completed)
            Heading.ToolTip = "只显示最后一轮已完成，且 Codex 仍标为未读的本地对话。";
    }

    void Present(List<Row> rows, string heading, string message)
    {
        Heading.Text = heading;
        Heading.ToolTip = null;
        if (Choices.ItemsSource is not List<Row> previous || !previous.SequenceEqual(rows))
        {
            var selection = Choices.SelectedItem as Row;
            Choices.ItemsSource = rows;
            Choices.SelectedIndex = rows.Count == 1 ? 0 : rows.FindIndex(r => selection != null && r.Target == selection.Target);
            if (rows.Count > 0) Choices.ScrollIntoView(Choices.SelectedItem ?? rows[0]);
        }
        Message.Text = rows.Count == 0 ? message : "";
        Message.IsHitTestVisible = false;
        LayoutChanged?.Invoke();
    }

    internal async void Load()
    {
        if (loading) return;
        loading = true;
        refreshed = DateTime.UtcNow;
        failure = null;
        try
        {
            var list = await SessionSource.LoadAsync(token);
            (activity, sidebar) = await Task.Run(() => (ActivityIndex.Read(list, token), SidebarGroups.Read(list)), token);
            sessions = list;
            if (discoverProjects)
            {
                projects = list.Select(s => NormalizePath(s.Cwd))
                    .Where(p => p.Length >= 3 && char.IsAsciiLetter(p[0]) && Path.IsPathFullyQualified(p))
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .Select(p => new Project(Path.GetFileName(p), p)).ToArray();
            }
            refreshed = DateTime.UtcNow;
            nextPoll = Environment.TickCount64 + 2000;
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { return; }
        catch (Exception ex)
        {
            failure = ex is IOException or TimeoutException ? ex.Message + " 点击刷新重试。" : "读取失败，请检查 Codex 后刷新。";
        }
        finally { loading = false; }
        if (!token.IsCancellationRequested && Results.Visibility == Visibility.Visible && (action != Mode.New || discoverProjects))
            Populate(CurrentQuery().Query);
    }

    internal async void RefreshActivity()
    {
        if (Results.Visibility != Visibility.Visible || action is not (Mode.Running or Mode.Completed) || loading || checking ||
            Environment.TickCount64 < nextPoll || token.IsCancellationRequested) return;
        nextPoll = Environment.TickCount64 + 2000;
        // Read receipts arrive with thread/list. Never infer read status
        // from a local click or a completed turn alone.
        if (action == Mode.Completed)
        {
            if (DateTime.UtcNow - refreshed >= TimeSpan.FromSeconds(10)) Load();
            return;
        }
        if (DateTime.UtcNow - refreshed > TimeSpan.FromSeconds(30))
        {
            Load();
            return;
        }
        var list = sessions;
        if (list == null) return;
        checking = true;
        try
        {
            var snapshot = await Task.Run(() => ActivityIndex.Read(list, token), token);
            if (list != sessions || loading || token.IsCancellationRequested) return;
            activity = snapshot;
            if (action == Mode.Running && Results.Visibility == Visibility.Visible)
                Populate(CurrentQuery().Query);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        finally { checking = false; }
    }

    void Reload(object sender, RoutedEventArgs e)
    {
        if (action != Mode.New || discoverProjects) Load();
        ShowList();
    }

    internal void CloseResults()
    {
        Results.Visibility = Visibility.Collapsed;
        LayoutChanged?.Invoke();
    }

    void CloseList(object sender, RoutedEventArgs e) => CloseResults();

    void Go(object sender, RoutedEventArgs e)
    {
        if (OptionsOpen) { DismissOptions(); Query.Focus(); return; }
        if (Results.Visibility != Visibility.Visible) ShowList();
        if (Choices.SelectedItem is Row item) Open(item);
        else if (Choices.Items.Count > 0) Heading.Text = "请点选，或用 ↑ ↓ 选择后回车";
    }

    void Open(Row item)
    {
        if (item.GroupId != null)
        {
            projectFilter = CurrentQuery().Query;
            groupId = item.GroupId;
            preferred = Mode.Projects;
            SetText("");
            ShowList();
            Query.Focus();
            return;
        }
        if (item.Create && !Directory.Exists(item.Target))
        {
            Heading.Text = "项目目录不可用，请检查路径";
            return;
        }
        try
        {
            navigate(item.Create ? JumpLogic.NewLink(item.Target) : JumpLogic.ThreadLink(item.Target));
            if (item.BlueDot) refreshed = DateTime.MinValue;
            groupId = null;
            SetText("");
            preferred = Mode.New;
            UpdateTabs(preferred);
            CloseResults();
        }
        catch (Exception ex) when (ex is ArgumentException or System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            Heading.Text = "跳转失败，请检查 Codex 链接";
            Heading.ToolTip = ex.Message;
        }
    }

    void ChooseMouse(object sender, MouseButtonEventArgs e)
    {
        if (ItemsControl.ContainerFromElement(Choices, (DependencyObject)e.OriginalSource)
            is ListBoxItem { DataContext: Row item }) Open(item);
    }

    void HandleKey(object sender, KeyEventArgs e)
    {
        if (OptionsOpen)
        {
            if (e.Key == Key.Escape)
            {
                DismissOptions();
                Query.Focus();
                e.Handled = true;
            }
            return;
        }
        if (e.Key == Key.Escape && groupId != null && Results.Visibility == Visibility.Visible)
            ReturnToProjects(sender, e);
        else if (e.Key == Key.Escape) CloseResults();
        else if (e.OriginalSource is Button) return;
        else if (e.Key is Key.Enter) Go(sender, e);
        else if (e.Key is Key.Up or Key.Down)
        {
            if (Results.Visibility != Visibility.Visible) ShowList();
            var n = Choices.Items.Count;
            if (n > 0)
            {
                var old = Choices.SelectedIndex;
                Choices.SelectedIndex = e.Key == Key.Down ? (old + 1) % n : old <= 0 ? n - 1 : old - 1;
                Choices.ScrollIntoView(Choices.SelectedItem);
            }
        }
        else return;
        e.Handled = true;
    }

    void OpenOptions(object sender, RoutedEventArgs e)
    {
        if (OptionsOpen) { DismissOptions(); Query.Focus(); return; }
        restoreResults = Results.Visibility == Visibility.Visible;
        Results.Visibility = Visibility.Collapsed;
        SetOptions(true);
        LayoutChanged?.Invoke();
        if (InputManager.Current.MostRecentInputDevice is KeyboardDevice)
            ResetWidth.Focus();
    }

    void SetOptions(bool open)
    {
        Options.Visibility = CloseGlyph.Visibility = open ? Visibility.Visible : Visibility.Collapsed;
        CommandGlyph.Visibility = open ? Visibility.Collapsed : Visibility.Visible;
        Menu.Background = open ? (Brush)Resources["Tint"] : Brushes.Transparent;
        Menu.ToolTip = open ? "关闭设置 (Esc)" : "QuickDock 设置";
    }

    internal void DismissOptions()
    {
        if (!OptionsOpen) return;
        SetOptions(false);
        if (restoreResults) ShowList();
        else LayoutChanged?.Invoke();
    }

    void ChangeWidth(object sender, RoutedEventArgs e)
    {
        panelWidth = sender == ResetWidth ? DefaultWidth
            : Math.Clamp(panelWidth + (sender == Widen ? 16 : -16), Narrowest, Widest);
        if ((panelWidth == Narrowest && Narrow.IsKeyboardFocused) || (panelWidth == Widest && Widen.IsKeyboardFocused))
            ResetWidth.Focus();
        UpdateWidth();
        LayoutChanged?.Invoke();
    }

    void UpdateWidth()
    {
        WidthValue.Text = panelWidth.ToString();
        var icons = panelWidth >= 328 ? Visibility.Visible : Visibility.Collapsed;
        NewGlyph.Visibility = ProjectsGlyph.Visibility = RecentGlyph.Visibility = ActiveGlyph.Visibility = CompletedGlyph.Visibility = icons;
        foreach (Button button in Tabs.Children)
        {
            button.FontSize = panelWidth < 240 ? 13 : 14;
            button.Padding = new Thickness(1, 2, 1, 2);
        }
        Narrow.IsEnabled = panelWidth > Narrowest;
        Widen.IsEnabled = panelWidth < Widest;
    }

    internal void Collapse(bool value)
    {
        if (value)
        {
            SetOptions(false);
            Results.Visibility = Visibility.Collapsed;
        }
        Compact.Visibility = value ? Visibility.Visible : Visibility.Collapsed;
        Panel.Visibility = value ? Visibility.Collapsed : Visibility.Visible;
        LayoutChanged?.Invoke();
        if (!value) Query.Focus();
    }

    void ShrinkDock(object sender, RoutedEventArgs e) => Collapse(true);
    void ExpandDock(object sender, RoutedEventArgs e) => Collapse(false);
    void ExitDock(object sender, RoutedEventArgs e) => Quit?.Invoke();
}
