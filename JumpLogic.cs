using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace QuickDock;

internal sealed record Project(string Label, string Path);
internal enum Mode { New, Projects, Recent, Running, Completed }

internal static class JumpLogic
{
    private const string Conversation = @"(?:对话|会话|聊天|线程)";
    private const string ActionPattern =
        @"(?<running> (?:正在运行|运行中|进行中|正在执行|执行中|活跃) (?:的?" + Conversation + @")? )
        | (?<completed> (?:已完成(?:但?未读)?|完成了|未读|蓝点) (?:的?" + Conversation + @")? )
        | (?<projects> 项目组 (?:的?" + Conversation + @")? | 项目 的? " + Conversation + @" )
        | (?<recent> (?:最近|最新|上次|上一个|上一条) (?:的?(?:一[条个])?" + Conversation + @")? )
        | (?<new> (?:新开|新建|创建|开启?|建)? (?:一?[个条])? 新的?" + Conversation + @"
                | (?:新开|新建|创建|开启?) (?:一?[个条])? " + Conversation + @"
                | 新开|新建 )";

    private static readonly Regex Navigation = new(
        @"^(?:麻烦你?|请)?(?:帮我|给我|带我|我想)?\s*
          (?:(?:跳|切|回|转)(?:到|至)|(?:跳转|切换|返回|定位)(?:到|至)?|前往|进入|去|打开|列出|查看|显示)\s*",
        RegexOptions.IgnorePatternWhitespace);
    private static readonly Regex Suffix = new(
        @"(?:(?:并且|并|然后|再|的)\s*)?(?:(?:打开|查看|列出|显示)\s*)?(?:" + ActionPattern + @")$",
        RegexOptions.IgnorePatternWhitespace);
    private static readonly Regex Prefix = new(
        @"^(?:麻烦你?|请)?(?:帮我|给我|我想)?\s*(?:" + ActionPattern + @")(?:\s+|[：:]|$)",
        RegexOptions.IgnorePatternWhitespace);

    public static (string Query, Mode Action) Parse(string text, Mode fallback)
    {
        var query = Navigation.Replace(text.Trim().TrimEnd('。', '！', '!', '？', '?'), "").Trim();
        var action = Prefix.Match(query);
        if (!action.Success)
            action = Suffix.Match(query);
        // Keep names such as D:\Work\新开 intact when the command is a path.
        if (action.Success && Path.IsPathFullyQualified(query) && action.Index > 0
            && !char.IsWhiteSpace(query[action.Index - 1]) && !"，,".Contains(query[action.Index - 1]))
            action = System.Text.RegularExpressions.Match.Empty;

        if (action.Success)
        {
            query = query.Remove(action.Index, action.Length).Trim().TrimEnd('，', ',').Trim();
            fallback = action.Groups["running"].Success ? Mode.Running
                     : action.Groups["completed"].Success ? Mode.Completed
                     : action.Groups["projects"].Success ? Mode.Projects
                     : action.Groups["recent"].Success ? Mode.Recent : Mode.New;
        }
        return (query.Trim('"', '\'', '“', '”', '「', '」', '『', '』'), fallback);
    }

    private static string Fold(string text) =>
        text.Normalize(NormalizationForm.FormKC).Trim().Replace('/', '\\').TrimEnd('\\').ToUpperInvariant();

    private static string Compact(string text) =>
        string.Concat(text.Where(c => !char.IsWhiteSpace(c) && c is not ('-' or '_' or '.' or '\\' or '·')));

    public static IReadOnlyList<Project> Match(string query, IEnumerable<Project> projects)
    {
        if (string.IsNullOrWhiteSpace(query)) return projects.ToList();
        var key = Fold(query);
        var compactKey = Compact(key);
        var matches = new List<Project>();
        var best = int.MaxValue;
        foreach (var project in projects)
        {
            var label = Fold(project.Label);
            var path = Fold(project.Path);
            var leaf = Path.GetFileName(path);
            int rank;
            if (label == key || path == key) rank = 0;
            else if (compactKey.Length > 0 && Compact(label) == compactKey) rank = 1;
            else if (leaf == key || compactKey.Length > 0 && Compact(leaf) == compactKey) rank = 2;
            else if (label.Contains(key) || path.Contains(key) ||
                     compactKey.Length > 0 && (Compact(label).Contains(compactKey) || Compact(leaf).Contains(compactKey)))
                rank = 3;
            else continue;

            if (rank > best) continue;
            if (rank < best) matches.Clear();
            best = rank;
            matches.Add(project);
        }
        return matches;
    }

    public static string NewLink(string path)
    {
        if (!Path.IsPathFullyQualified(path) || !char.IsAsciiLetter(path[0]) || path[1] != ':')
            throw new ArgumentException("请提供带盘符的本地绝对路径。", nameof(path));
        return "codex://threads/new?path=" + Uri.EscapeDataString(Path.GetFullPath(path));
    }

    public static string ThreadLink(string id)
    {
        if (!Guid.TryParseExact(id, "D", out var uuid))
            throw new ArgumentException("会话 ID 应为 UUID。", nameof(id));
        return $"codex://threads/{uuid:D}";
    }
}
