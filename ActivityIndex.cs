using System.IO;
using System.Runtime.InteropServices;

namespace QuickDock;

// A separate app-server sees only its own loaded threads. Scope local turn
// metadata to the account-filtered IDs it returned. No message columns or
// rollout files are read, and opening a nonexistent database never creates it.
internal sealed record ActivitySnapshot(HashSet<string> Active, int Known, int Unconfirmed, string? Error)
{
    internal HashSet<string> Completed { get; init; } = new(StringComparer.OrdinalIgnoreCase);
    internal bool Running(Session session) => session.Running || Active.Contains(session.Id);
    internal bool FinishedUnread(Session session) =>
        session.Unread == true && !Running(session) && Completed.Contains(session.Id);
}

internal static class ActivityIndex
{
    const string Sql = """
        SELECT status = 'inProgress', started_at, completed_at IS NULL, status = 'completed'
        FROM thread_turns WHERE thread_id = ?1
        ORDER BY rollout_ordinal DESC LIMIT 1
        """;
    const int ReadOnly = 1, Row = 100, Done = 101;
    const string Library = "winsqlite3.dll";
    [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
    static extern int sqlite3_open_v2([MarshalAs(UnmanagedType.LPUTF8Str)] string path, out nint db, int flags, nint vfs);
    [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
    static extern int sqlite3_busy_timeout(nint db, int milliseconds);
    [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
    static extern int sqlite3_prepare_v2(nint db, [MarshalAs(UnmanagedType.LPUTF8Str)] string sql, int bytes, out nint statement, nint tail);
    [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
    static extern int sqlite3_bind_text(nint statement, int index, [MarshalAs(UnmanagedType.LPUTF8Str)] string text, int bytes, nint destructor);
    [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
    static extern int sqlite3_step(nint statement);
    [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
    static extern long sqlite3_column_int64(nint statement, int index);
    [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
    static extern int sqlite3_reset(nint statement);
    [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
    static extern int sqlite3_finalize(nint statement);
    [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
    static extern int sqlite3_close(nint db);

    internal static bool StartedThisBoot(long start, long boot) =>
        (start > 100_000_000_000L ? start / 1000 : start) >= boot && start > 0;

    internal static ActivitySnapshot Read(IReadOnlyList<Session> scope, CancellationToken token,
        string? database = null)
    {
        static ActivitySnapshot Error(string reason) => new([], 0, 0, reason);
        var home = Environment.GetEnvironmentVariable("CODEX_HOME");
        if (string.IsNullOrWhiteSpace(home))
            home = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".codex");
        database ??= Path.Combine(home, "thread_history_1.sqlite");
        if (!File.Exists(database)) return Error("此版本未提供本地轮次索引。");
        nint db = 0, stmt = 0;
        try
        {
            if (sqlite3_open_v2(database, out db, ReadOnly, 0) != 0) return Error("本机轮次索引暂时无法读取。");
            sqlite3_busy_timeout(db, 200);
            if (sqlite3_prepare_v2(db, Sql, -1, out stmt, 0) != 0) return Error("本机轮次索引不可用或格式已变化。");
            var active = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var completed = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            int known = 0, unconfirmed = 0;
            // An unfinished entry can survive a reboot. Do not impose a time
            // limit on long-running turns from the current Windows session.
            var boot = DateTimeOffset.UtcNow.ToUnixTimeSeconds() - Environment.TickCount64 / 1000;
            foreach (var item in scope)
            {
                token.ThrowIfCancellationRequested();
                if (sqlite3_bind_text(stmt, 1, item.Id, -1, -1) != 0)
                    return Error("读取轮次状态失败。");
                var result = sqlite3_step(stmt);
                if (result == Row)
                {
                    known++;
                    if (sqlite3_column_int64(stmt, 3) != 0) completed.Add(item.Id);
                    if (sqlite3_column_int64(stmt, 0) != 0 && sqlite3_column_int64(stmt, 2) != 0)
                    {
                        if (StartedThisBoot(sqlite3_column_int64(stmt, 1), boot)) active.Add(item.Id);
                        else if (!item.Running) unconfirmed++;
                    }
                }
                else if (result != Done) return Error("本机轮次状态暂时不可用，正在重试。");
                sqlite3_reset(stmt);
            }
            return new ActivitySnapshot(active, known, unconfirmed, null) { Completed = completed };
        }
        catch (Exception e) when (e is DllNotFoundException or EntryPointNotFoundException)
        {
            return Error("系统 SQLite 组件不可用。");
        }
        finally
        {
            if (stmt != 0) sqlite3_finalize(stmt);
            if (db != 0) sqlite3_close(db);
        }
    }
}
