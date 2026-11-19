using System.Diagnostics;
using System.Text.Json;

namespace DeskNest.Core;

public sealed record CodexTask(string Project, string? Title, string Event, DateTimeOffset UpdatedAt);
public sealed record CodexQuota(double UsedPercent, int Minutes, DateTimeOffset? ResetsAt);
public sealed record CodexActivitySnapshot(List<CodexTask> Tasks, List<CodexQuota> Quotas, DateTimeOffset? QuotaUpdatedAt);

public static class CodexActivity
{
    public static string Home => Environment.GetEnvironmentVariable("CODEX_HOME") ??
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".codex");

    public static CodexActivitySnapshot Read(string home, DateTimeOffset now, bool includeTasks = true)
    {
        var titles = includeTasks ? ReadTitles(Path.Combine(home, "session_index.jsonl")) : null;
        var tasks = new List<CodexTask>();
        var quotas = new List<CodexQuota>();
        DateTimeOffset? quotaUpdated = null;
        var files = Enumerable.Range(0, 14).SelectMany(days =>
        {
            var folder = Path.Combine(home, "sessions", now.ToLocalTime().AddDays(-days).ToString("yyyy/MM/dd", System.Globalization.CultureInfo.InvariantCulture));
            return Directory.Exists(folder) ? new DirectoryInfo(folder).EnumerateFiles("rollout-*.jsonl") : [];
        }).OrderByDescending(file => file.LastWriteTimeUtc).Take(10);
        foreach (var file in files)
        {
            try
            {
                using var stream = new FileStream(file.FullName, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                using var reader = new StreamReader(stream);
                using var header = Parse(reader.ReadLine());
                if (header is null || Str(header.RootElement, "type") != "session_meta") continue;
                var meta = Property(header.RootElement, "payload");
                if (Property(Property(meta, "source"), "subagent").ValueKind != JsonValueKind.Undefined) continue;
                var cwd = Str(meta, "cwd");
                var id = Str(meta, "id") ?? "";
                string? lastEvent = null;
                DateTimeOffset lastEventTime = default;
                DateTimeOffset? lastActivity = null;
                if (stream.Length > 768 * 1024)
                {
                    reader.DiscardBufferedData();
                    stream.Seek(-768 * 1024, SeekOrigin.End);
                    reader.ReadLine();
                }
                Scan();
                if (includeTasks && lastEvent is null && stream.Length > 768 * 1024)
                {
                    reader.DiscardBufferedData();
                    stream.Seek(0, SeekOrigin.Begin);
                    Scan(lifecycleOnly: true);
                }
                if (titles is not null && lastEvent is not null)
                {
                    string project = string.IsNullOrEmpty(cwd) ? "Codex" : Path.GetFileName(Path.TrimEndingDirectorySeparator(cwd));
                    tasks.Add(new CodexTask(string.IsNullOrWhiteSpace(project) ? "Codex" : project,
                        titles.GetValueOrDefault(id), lastEvent,
                        lastEvent == "task_started" && lastActivity > lastEventTime ? lastActivity.Value : lastEventTime));
                }

                void Scan(bool lifecycleOnly = false)
                {
                    while (reader.ReadLine() is { } line)
                    {
                        if (!line.Contains("\"event_msg\"", StringComparison.Ordinal)) continue;
                        if (!line.Contains("\"task_", StringComparison.Ordinal) &&
                            !line.Contains("\"turn_aborted\"", StringComparison.Ordinal) &&
                            (lifecycleOnly || !line.Contains("\"token_count\"", StringComparison.Ordinal))) continue;
                        using var entry = Parse(line);
                        if (entry is null || Str(entry.RootElement, "type") != "event_msg" ||
                            !DateTimeOffset.TryParse(Str(entry.RootElement, "timestamp"), out var at)) continue;
                        var payload = Property(entry.RootElement, "payload");
                        var kind = Str(payload, "type");
                        if (kind is "task_started" or "task_complete" or "turn_aborted")
                        {
                            if (includeTasks)
                            {
                                lastEvent = kind;
                                lastEventTime = at;
                            }
                        }
                        if (lifecycleOnly || kind != "token_count") continue;
                        lastActivity = at;
                        if (quotaUpdated is { } known && at <= known) continue;
                        var rate = Property(payload, "rate_limits");
                        if (Str(rate, "limit_id") is not (null or "codex")) continue;
                        var parsed = ParseWindows(rate, camelCase: false);
                        if (parsed.Count == 0) continue;
                        quotas = parsed;
                        quotaUpdated = at;
                    }
                }
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
        return new CodexActivitySnapshot(tasks.OrderByDescending(item => item.Event == "task_started" && now - item.UpdatedAt < TimeSpan.FromMinutes(15))
            .ThenByDescending(item => item.UpdatedAt).ToList(), quotas, quotaUpdated);
    }

    public static async Task<List<CodexQuota>> ReadLiveQuotaAsync(CancellationToken token)
    {
        string? executable = (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator)
            .Select(path => path.Trim().Trim('"')).Where(Path.IsPathFullyQualified)
            .Select(path => Path.Combine(path, "codex.exe")).FirstOrDefault(File.Exists);
        if (executable is null) return [];
        var options = new ProcessStartInfo(executable, "app-server")
        {
            UseShellExecute = false, CreateNoWindow = true, RedirectStandardInput = true, RedirectStandardOutput = true,
            RedirectStandardError = true, WorkingDirectory = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile)
        };
        using var process = Process.Start(options);
        if (process is null) return [];
        var drain = process.StandardError.ReadToEndAsync(token);
        try
        {
            await process.StandardInput.WriteLineAsync("""{"id":1,"method":"initialize","params":{"clientInfo":{"name":"desknest","version":"1.0.0"}}}""".AsMemory(), token);
            await process.StandardInput.FlushAsync(token);
            using var initialized = await Receive(1);
            if (initialized is null || Property(initialized.RootElement, "result").ValueKind != JsonValueKind.Object) return [];
            await process.StandardInput.WriteLineAsync("""{"method":"initialized"}""".AsMemory(), token);
            await process.StandardInput.WriteLineAsync("""{"id":2,"method":"account/rateLimits/read"}""".AsMemory(), token);
            await process.StandardInput.FlushAsync(token);
            using var response = await Receive(2);
            if (response is null) return [];
            var result = Property(response.RootElement, "result");
            var rate = Property(Property(result, "rateLimitsByLimitId"), "codex");
            if (rate.ValueKind != JsonValueKind.Object) rate = Property(result, "rateLimits");
            return ParseWindows(rate, camelCase: true);
        }
        finally
        {
            try { if (!process.HasExited) process.Kill(); }
            catch (InvalidOperationException) { }
            try { await drain; }
            catch (OperationCanceledException) { }
        }

        async Task<JsonDocument?> Receive(int id)
        {
            while (await process.StandardOutput.ReadLineAsync(token) is { } line)
            {
                var message = Parse(line);
                if (message is null) continue;
                var identifier = Property(message.RootElement, "id");
                if (identifier.ValueKind == JsonValueKind.Number && identifier.TryGetInt32(out int value) && value == id)
                    return message;
                message.Dispose();
            }
            return null;
        }
    }

    static List<CodexQuota> ParseWindows(JsonElement rate, bool camelCase)
    {
        var windows = new List<CodexQuota>(2);
        foreach (var key in new[] { "primary", "secondary" })
        {
            var bucket = Property(rate, key);
            var percent = Property(bucket, camelCase ? "usedPercent" : "used_percent");
            var duration = Property(bucket, camelCase ? "windowDurationMins" : "window_minutes");
            if (percent.ValueKind != JsonValueKind.Number || !percent.TryGetDouble(out double used) ||
                !double.IsFinite(used) || duration.ValueKind != JsonValueKind.Number || !duration.TryGetInt32(out int minutes) || minutes < 1) continue;
            var reset = Property(bucket, camelCase ? "resetsAt" : "resets_at");
            DateTimeOffset? resetsAt = reset.ValueKind == JsonValueKind.Number && reset.TryGetInt64(out long seconds) &&
                seconds is >= 0 and <= 253402300799 ? DateTimeOffset.FromUnixTimeSeconds(seconds) : null;
            windows.Add(new CodexQuota(Math.Clamp(used, 0, 100), minutes, resetsAt));
        }
        return windows;
    }

    static Dictionary<string, string> ReadTitles(string path)
    {
        var titles = new Dictionary<string, string>();
        try
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var reader = new StreamReader(stream);
            while (reader.ReadLine() is { } line)
            {
                using var item = Parse(line);
                if (item is not null && Str(item.RootElement, "id") is { } id && Str(item.RootElement, "thread_name") is { } title)
                    titles[id] = title;
            }
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
        return titles;
    }

    static JsonDocument? Parse(string? line)
    {
        if (string.IsNullOrWhiteSpace(line)) return null;
        try { return JsonDocument.Parse(line); }
        catch (JsonException) { return null; }
    }

    static JsonElement Property(JsonElement element, string key) =>
        element.ValueKind == JsonValueKind.Object && element.TryGetProperty(key, out var value) ? value : default;

    static string? Str(JsonElement element, string key) =>
        Property(element, key) is { ValueKind: JsonValueKind.String } value ? value.GetString() : null;
}
