using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace QuickDock;

// Running indicates an explicit "active" report. A separate app-server can
// return "notLoaded" for a thread still running in the desktop application.
internal sealed record Session(string Id, string Cwd, string Title, long UpdatedAt, bool Running, bool? Unread = null);

internal static class SessionSource
{
    // thread/list also carries preview text. Only bind the metadata we use.
    private sealed record ThreadStatus(string Type);
    private sealed record Entry(string Id, string Cwd, string? Name, long UpdatedAt,
                                ThreadStatus Status, string? ParentThreadId);
    private sealed record Receipt(JsonElement? FirstUnread);
    private sealed record Page(Entry[]? Data, string? NextCursor, Dictionary<string, Receipt>? ReadStates);
    private sealed record RpcError(int Code);
    private sealed record Reply(JsonElement Id, string? Method, Page? Result, RpcError? Error);

    public static Task<IReadOnlyList<Session>> LoadAsync(CancellationToken token) =>
        Task.Run(() => LoadCoreAsync(token), token);

    private static async Task<IReadOnlyList<Session>> LoadCoreAsync(CancellationToken token)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
        timeout.CancelAfter(TimeSpan.FromSeconds(15));
        var utf8 = new UTF8Encoding(false);
        var start = new ProcessStartInfo(FindCodex(), "app-server --stdio")
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardInputEncoding = utf8,
            StandardOutputEncoding = utf8,
            StandardErrorEncoding = utf8
        };

        token.ThrowIfCancellationRequested();
        using var server = Process.Start(start) ?? throw new IOException("无法启动 Codex 会话服务。");
        try
        {
            server.BeginErrorReadLine(); // Drain diagnostics without logging local data.
            return await ListAsync(server.StandardInput, server.StandardOutput, timeout.Token);
        }
        catch (OperationCanceledException) when (!token.IsCancellationRequested)
        {
            throw new TimeoutException("读取 Codex 会话列表超时。");
        }
        finally
        {
            // EOF is the normal stdio shutdown. Only terminate our own child on timeout.
            server.StandardInput.Close();
            using var grace = new CancellationTokenSource(TimeSpan.FromMilliseconds(500));
            try
            {
                await server.WaitForExitAsync(grace.Token);
            }
            catch (OperationCanceledException)
            {
                if (!server.HasExited)
                {
                    server.Kill(entireProcessTree: true);
                    server.WaitForExit(500);
                }
            }
        }
    }

    private static async Task<IReadOnlyList<Session>> ListAsync(
        StreamWriter input, StreamReader output, CancellationToken token)
    {
        int id = 0;
        async Task<Page> RequestAsync(string method, object parameters)
        {
            var request = JsonSerializer.Serialize(new { id = ++id, method, @params = parameters });
            await input.WriteLineAsync(request.AsMemory(), token);
            while (await output.ReadLineAsync(token) is { } line)
            {
                var reply = JsonSerializer.Deserialize<Reply>(line, JsonSerializerOptions.Web);
                if (reply is null || reply.Method is not null || reply.Id.ValueKind != JsonValueKind.Number
                    || !reply.Id.TryGetInt32(out int replyId) || replyId != id)
                    continue;
                if (reply.Error is { } error)
                    throw new IOException($"Codex {method} 失败（错误码 {error.Code}）。");
                return reply.Result ?? throw new InvalidDataException($"Codex {method} 未返回结果。");
            }
            throw new EndOfStreamException($"Codex 在 {method} 返回前退出。");
        }

        await RequestAsync("initialize", new { clientInfo = new { name = "quickdock", version = "0.2.6" } });
        await input.WriteLineAsync("""{"method":"initialized"}""".AsMemory(), token);

        var sessions = new List<Session>();
        var ids = new HashSet<string>();
        var cursors = new HashSet<string>();
        string? cursor = null;
        do
        {
            var page = await RequestAsync("thread/list", new
            {
                cursor, limit = 100, sortKey = "updated_at", sortDirection = "desc",
                currentAccountOnly = true, archived = false, useStateDbOnly = true,
                modelProviders = Array.Empty<string>(),
                sourceKinds = new[] { "cli", "vscode", "appServer" }
            });
            foreach (var entry in page.Data ?? throw new InvalidDataException("Codex 未返回会话列表。"))
            {
                if (entry.ParentThreadId is not null || !ids.Add(entry.Id)) continue;
                // The receipt map is page-local. Missing entries are ineligible,
                // while an eligible thread with a null firstUnread is read.
                bool? unread = page.ReadStates != null && page.ReadStates.TryGetValue(entry.Id, out var receipt)
                    ? receipt.FirstUnread.HasValue : null;
                sessions.Add(new Session(entry.Id, entry.Cwd, entry.Name ?? "",
                    entry.UpdatedAt, entry.Status.Type == "active", unread));
            }
            cursor = page.NextCursor;
            if (cursor is not null && !cursors.Add(cursor))
                throw new InvalidDataException("Codex 返回了重复的分页游标。");
        } while (cursor is not null);
        return sessions;
    }

    private static string FindCodex()
    {
        static string? DesktopCli(string path)
        {
            if (!path.Contains(@"\WindowsApps\OpenAI.Codex_", StringComparison.OrdinalIgnoreCase))
                return null;
            var cli = path.EndsWith(@"\resources\codex.exe", StringComparison.OrdinalIgnoreCase)
                ? path : Path.Combine(Path.GetDirectoryName(path)!, "resources", "codex.exe");
            return File.Exists(cli) ? cli : null;
        }

        string? fallback = null;
        foreach (var part in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(';'))
        {
            var directory = part.Trim().Trim('"');
            if (!Path.IsPathFullyQualified(directory))
                continue;
            var path = Path.Combine(directory, "codex.exe");
            if (!File.Exists(path))
                continue;
            if (DesktopCli(path) is { } cli)
                return cli;
            if (!path.Contains(@"\WindowsApps\OpenAI.Codex_", StringComparison.OrdinalIgnoreCase))
                fallback ??= path;
        }

        // Explorer-launched apps often lack the desktop CLI on PATH.
        string? packaged = null;
        foreach (var process in Process.GetProcessesByName("codex")
                     .Concat(Process.GetProcessesByName("ChatGPT")))
        {
            using (process)
            {
                if (packaged is not null)
                    continue;
                string? path;
                try { path = process.MainModule?.FileName; }
                catch (Exception ex) when (ex is Win32Exception or InvalidOperationException) { continue; }
                if (path is not null)
                    packaged = DesktopCli(path);
            }
        }
        return packaged ?? fallback ?? throw new FileNotFoundException("请先打开 Codex 桌面端，或将 codex.exe 加入 PATH。");
    }
}
