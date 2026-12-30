using System.IO;
using System.Runtime.InteropServices;
using System.Text.Json;
using static QuickDock.LocalSqlite;

namespace QuickDock;

internal sealed record SidebarGroup(string Id, string Name, IReadOnlyList<Session> Chats);

internal sealed record SidebarGroups(IReadOnlyList<SidebarGroup> Items, string? Error = null)
{
    const string Prefix = "codex:thread:local:";
    const string Query = "SELECT value FROM settings WHERE key = 'sidebar-custom-sections-v3'";
    sealed record Layout(Section[]? Sections, string[]? SectionOrder);
    sealed record Section(string Id, string Name, string[]? ItemKeys);

    internal static SidebarGroups Parse(IEnumerable<string> values, IReadOnlyList<Session> sessions)
    {
        // Several account layouts may be stored together. Only show sections
        // with explicit local thread keys present in the current account's list.
        var byKey = sessions.ToDictionary(s => Prefix + s.Id, StringComparer.OrdinalIgnoreCase);
        var groups = new List<SidebarGroup>();
        var seen = new HashSet<string>();
        foreach (var json in values)
        {
            var layouts = JsonSerializer.Deserialize<Dictionary<string, Layout>>(json, JsonSerializerOptions.Web);
            if (layouts == null) continue;
            foreach (var layout in layouts.Values)
            {
                if (layout?.Sections == null) continue;
                int Rank(Section s) => Array.IndexOf(layout.SectionOrder ?? [], "custom:" + s.Id) is var pos && pos >= 0
                    ? pos : int.MaxValue;
                foreach (var section in layout.Sections.OrderBy(Rank))
                {
                    if (string.IsNullOrEmpty(section.Id) || string.IsNullOrWhiteSpace(section.Name)) continue;
                    var chats = (section.ItemKeys ?? []).Where(k => k != null && byKey.ContainsKey(k))
                        .Distinct(StringComparer.OrdinalIgnoreCase).Select(k => byKey[k]).ToArray();
                    if (chats.Length > 0 && seen.Add(section.Id))
                        groups.Add(new(section.Id, section.Name, chats));
                }
            }
        }
        return new(groups);
    }

    internal static SidebarGroups Read(IReadOnlyList<Session> sessions)
    {
        var path = DatabasePath(".codex-global-state.sqlite");
        if (!File.Exists(path)) return new([], "未找到 Codex 侧边栏设置。");
        nint db = 0, stmt = 0;
        try
        {
            if (sqlite3_open_v2(path, out db, ReadOnly, 0) != 0) return new([], "无法打开侧边栏设置。");
            sqlite3_busy_timeout(db, 250);
            if (sqlite3_prepare_v2(db, Query, -1, out stmt, 0) != 0) return new([], "无法读取侧边栏分组。");
            var values = new List<string>();
            int result;
            while ((result = sqlite3_step(stmt)) == LocalSqlite.Row)
                values.Add(Marshal.PtrToStringUTF8(sqlite3_column_text(stmt, 0)) ?? "{}");
            if (result != Done) return new([], "侧边栏设置忙，请刷新重试。");
            return Parse(values, sessions);
        }
        catch (Exception ex) when (ex is JsonException or DllNotFoundException or EntryPointNotFoundException)
        {
            return new([], "当前版本的侧边栏设置无法读取。");
        }
        finally
        {
            if (stmt != 0) sqlite3_finalize(stmt);
            if (db != 0) sqlite3_close(db);
        }
    }
}
