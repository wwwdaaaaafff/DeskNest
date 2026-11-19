using System.ComponentModel;
using System.Diagnostics;
using System.Windows.Controls.Primitives;

namespace DeskNest;

internal sealed partial class UtilityWindow
{
    readonly SemaphoreSlim codexRefresh = new(1);
    CancellationTokenSource? quotaRequest;
    DateTimeOffset? quotaFetchedAt;
    List<CodexQuota> quotaWindows = [];
    string? quotaMessage;
    StackPanel quotaSummary = null!;
    Grid BuildQuota()
    {
        var card = new Grid();
        quotaSummary = new StackPanel { Margin = new Thickness(2, 4, 2, 0) };
        quotaSummary.Margin = new Thickness(8, 6, 8, 0);
        quotaSummary.VerticalAlignment = VerticalAlignment.Center;
        card.Children.Add(quotaSummary);
        RenderQuota();
        return card;
    }

    void OpenQuotaUsage()
    {
        try { Process.Start(new ProcessStartInfo("https://chatgpt.com/settings/usage") { UseShellExecute = true }); }
        catch (Win32Exception error) { app.Report("无法打开官方用量", error); }
    }

    async Task RefreshQuotaAsync(bool live)
    {
        if (!codexRefresh.Wait(0)) return;
        try
        {
            if (live)
            {
                using var request = new CancellationTokenSource(TimeSpan.FromSeconds(12));
                quotaRequest = request;
                quotaMessage = "正在联网刷新…";
                RenderQuota();
                try
                {
                    var windows = await CodexActivity.ReadLiveQuotaAsync(request.Token);
                    if (windows.Count > 0)
                    {
                        quotaWindows = windows;
                        quotaFetchedAt = DateTimeOffset.Now;
                        quotaMessage = "在线更新";
                        RenderQuota();
                        return;
                    }
                }
                catch (Exception error) when (error is IOException or OperationCanceledException or Win32Exception or UnauthorizedAccessException or InvalidOperationException) { }
                finally { quotaRequest = null; }
                quotaMessage = "在线未更新";
            }
            var snapshot = await ReadCodexAsync();
            if (snapshot?.QuotaUpdatedAt is { } recorded && (quotaFetchedAt is null || recorded > quotaFetchedAt))
            {
                quotaWindows = snapshot.Quotas;
                quotaFetchedAt = recorded;
                if (!live) quotaMessage = "最近记录";
            }
            RenderQuota();
        }
        finally { codexRefresh.Release(); }
    }

    void RenderQuota()
    {
        quotaSummary.Children.Clear();
        var title = GlassLabel("Codex", 14);
        title.FontWeight = FontWeights.Bold;
        title.Margin = new Thickness(0, 0, 0, 6);
        quotaSummary.Children.Add(title);
        if (quotaWindows.Count == 0)
            quotaSummary.Children.Add(GlassLabel(quotaMessage ?? "暂无额度记录", 13, muted: true));

        var columns = new UniformGrid { Rows = 1 };
        foreach (var window in quotaWindows)
        {
            var column = new StackPanel { Margin = new Thickness(0, 0, 7, 0) };
            column.Children.Add(GlassLabel(QuotaPeriod(window), 11, muted: true));
            bool expired = QuotaExpired(window);
            var amount = GlassLabel(expired ? "待刷新" : QuotaPercent(window), expired ? 20 : 33);
            amount.FontFamily = DisplayDigits;
            amount.FontWeight = FontWeights.SemiBold;
            if (!expired && 100 - window.UsedPercent <= 10)
                amount.Foreground = Palette.Brush(app.State.Dark ? "#FFC2A7" : "#9A3827");
            column.Children.Add(amount);
            if (window.ResetsAt is { } resets)
                column.Children.Add(GlassLabel($"重置 {resets.ToLocalTime():M/d HH:mm}", 10, muted: true));
            columns.Children.Add(column);
        }
        quotaSummary.Children.Add(columns);
        if (quotaFetchedAt is { } timestamp)
            quotaSummary.ToolTip = $"{quotaMessage ?? "额度记录"} {timestamp.ToLocalTime():HH:mm}";
    }

    static string QuotaPeriod(CodexQuota window) => window.Minutes switch
    {
        10080 => "每周额度",
        300 => "5 小时额度",
        _ when window.Minutes % 1440 == 0 => $"{window.Minutes / 1440} 天额度",
        _ when window.Minutes % 60 == 0 => $"{window.Minutes / 60} 小时额度",
        _ => $"{window.Minutes} 分钟额度"
    };

    static bool QuotaExpired(CodexQuota window) =>
        window.ResetsAt is { } end && end <= DateTimeOffset.Now;

    static string QuotaPercent(CodexQuota window) => $"{100 - window.UsedPercent:0.#}%";

    async Task<CodexActivitySnapshot?> ReadCodexAsync()
    {
        try { return await Task.Run(() => CodexActivity.Read(app.CodexHome, DateTimeOffset.Now, includeTasks: false)); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException) { return null; }
    }
}
