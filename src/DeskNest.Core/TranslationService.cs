using System.Net;
using System.Text;
using System.Text.Json;

namespace DeskNest.Core;

public sealed class TranslationService(HttpClient client)
{
    public const int MaxBytes = 500;

    public async Task<string> TranslateAsync(string text, string source, string target, CancellationToken token)
    {
        if (string.IsNullOrWhiteSpace(text) || Encoding.UTF8.GetByteCount(text) > MaxBytes)
            throw new ArgumentException("译文请求需要 1 到 500 字节的原文。", nameof(text));
        if (source == target) throw new ArgumentException("请选择不同的语言。", nameof(target));
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
        deadline.CancelAfter(TimeSpan.FromSeconds(6));
        try
        {
            return await TranslateFastAsync(text, source, target, deadline.Token).ConfigureAwait(false);
        }
        catch (Exception error) when (error is HttpRequestException or JsonException or InvalidDataException or OperationCanceledException)
        {
            token.ThrowIfCancellationRequested();
        }

        using var fallback = CancellationTokenSource.CreateLinkedTokenSource(token);
        fallback.CancelAfter(TimeSpan.FromSeconds(4));
        return await TranslateMyMemoryAsync(text, source, target, fallback.Token).ConfigureAwait(false);
    }

    async Task<string> TranslateFastAsync(string text, string source, string target, CancellationToken token)
    {
        var url = "https://translate.googleapis.com/translate_a/single?client=gtx&dt=t" +
            "&sl=" + Uri.EscapeDataString(source) + "&tl=" + Uri.EscapeDataString(target) +
            "&q=" + Uri.EscapeDataString(text);
        using var response = await client.GetAsync(url, token).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        using var stream = await response.Content.ReadAsStreamAsync(token).ConfigureAwait(false);
        using var json = await JsonDocument.ParseAsync(stream, cancellationToken: token).ConfigureAwait(false);
        if (json.RootElement.ValueKind == JsonValueKind.Array && json.RootElement.GetArrayLength() > 0 &&
            json.RootElement[0].ValueKind == JsonValueKind.Array)
        {
            string result = string.Concat(json.RootElement[0].EnumerateArray()
                .Where(part => part.ValueKind == JsonValueKind.Array && part.GetArrayLength() > 0 &&
                    part[0].ValueKind == JsonValueKind.String).Select(part => part[0].GetString()));
            if (!string.IsNullOrWhiteSpace(result)) return result;
        }
        throw new InvalidDataException("翻译服务未返回译文。");
    }

    async Task<string> TranslateMyMemoryAsync(string text, string source, string target, CancellationToken token)
    {
        var url = "https://api.mymemory.translated.net/get?q=" + Uri.EscapeDataString(text) +
            "&langpair=" + Uri.EscapeDataString(source + "|" + target);
        using var response = await client.GetAsync(url, token);
        if (response.StatusCode == HttpStatusCode.TooManyRequests)
            throw new InvalidDataException("在线翻译已达到使用额度，请稍后重试。");
        response.EnsureSuccessStatusCode();
        using var stream = await response.Content.ReadAsStreamAsync(token);
        using var json = await JsonDocument.ParseAsync(stream, cancellationToken: token);
        var root = json.RootElement;
        if (root.ValueKind == JsonValueKind.Object && root.TryGetProperty("responseStatus", out var status))
        {
            if (status.ToString() == "429")
                throw new InvalidDataException("在线翻译已达到使用额度，请稍后重试。");
            if (status.ToString() == "200" && root.TryGetProperty("responseData", out var data) &&
                data.ValueKind == JsonValueKind.Object && data.TryGetProperty("translatedText", out var result) &&
                result.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(result.GetString()))
                return WebUtility.HtmlDecode(result.GetString()!);
        }
        throw new InvalidDataException("翻译服务未返回译文，请检查所选语言或稍后重试。");
    }
}
