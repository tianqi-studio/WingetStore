using System.Text;
using System.Text.Json;

namespace WingetStore.Services;

/// <summary>
/// 基于 MyMemory 免费接口的翻译实现。
/// 单次请求有长度限制，因此按句切段后顺序翻译，结果写入本地缓存避免重复请求。
/// </summary>
public sealed class TranslationService : ITranslationService
{
    private const int MaxSegmentLength = 450;
    private const int MaxResponseBytes = 256 * 1024;

    private static readonly HttpClient Http = CreateHttpClient();

    private readonly ILogService _log;
    private readonly string _cacheDirectory;

    public TranslationService(ILogService log)
    {
        _log = log;
        _cacheDirectory = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "WingetStore",
            "translations");
        Directory.CreateDirectory(_cacheDirectory);
    }

    public async Task<string?> TranslateAsync(string text, string cacheKey, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return null;
        }

        // 已经以中文为主的内容不再翻译。
        if (IsMostlyChinese(text))
        {
            return text;
        }

        var cachePath = Path.Combine(_cacheDirectory, SanitizeFileName(cacheKey) + ".txt");
        try
        {
            if (File.Exists(cachePath))
            {
                var cached = await File.ReadAllTextAsync(cachePath, ct).ConfigureAwait(false);
                if (!string.IsNullOrWhiteSpace(cached))
                {
                    return cached;
                }
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _log.Warn($"读取翻译缓存失败：{cacheKey}，{ex.Message}");
        }

        var segments = SplitIntoSegments(text);
        var parts = new List<string>(segments.Count);

        foreach (var segment in segments)
        {
            ct.ThrowIfCancellationRequested();

            var translated = await TranslateSegmentAsync(segment, ct).ConfigureAwait(false);
            if (string.IsNullOrWhiteSpace(translated))
            {
                _log.Warn($"翻译失败，已放弃本次请求：{cacheKey}");
                return null;
            }

            parts.Add(translated);
        }

        var result = string.Join(Environment.NewLine, parts);

        try
        {
            await File.WriteAllTextAsync(cachePath, result, Encoding.UTF8, ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _log.Warn($"写入翻译缓存失败：{cacheKey}，{ex.Message}");
        }

        return result;
    }

    private async Task<string?> TranslateSegmentAsync(string segment, CancellationToken ct)
    {
        var request =
            "https://api.mymemory.translated.net/get?q=" +
            Uri.EscapeDataString(segment) +
            "&langpair=en%7Czh-CN";

        using var response = await Http.GetAsync(request, ct).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode)
        {
            return null;
        }

        if (response.Content.Headers.ContentLength is > MaxResponseBytes)
        {
            return null;
        }

        await using var stream = await response.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
        using var document = await JsonDocument.ParseAsync(stream, default, ct).ConfigureAwait(false);

        var root = document.RootElement;

        if (root.TryGetProperty("quotaFinished", out var quota) && quota.ValueKind == JsonValueKind.True)
        {
            _log.Warn("翻译服务当日配额已用完。");
            return null;
        }

        if (!root.TryGetProperty("responseData", out var data) ||
            !data.TryGetProperty("translatedText", out var translatedText) ||
            translatedText.ValueKind != JsonValueKind.String)
        {
            return null;
        }

        var value = translatedText.GetString();
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        // 配额耗尽或超长时，接口会把告警文本塞进 translatedText。
        if (value.Contains("MYMEMORY WARNING", StringComparison.OrdinalIgnoreCase) ||
            value.Contains("QUERY LENGTH LIMIT", StringComparison.OrdinalIgnoreCase))
        {
            _log.Warn($"翻译接口返回告警：{value}");
            return null;
        }

        return value.Trim();
    }

    /// <summary>按句子边界切段，避免在单词中间断开。</summary>
    private static List<string> SplitIntoSegments(string text)
    {
        var normalized = text.Replace("\r\n", "\n").Trim();
        if (normalized.Length <= MaxSegmentLength)
        {
            return new List<string> { normalized };
        }

        var segments = new List<string>();
        var remaining = normalized;

        while (remaining.Length > MaxSegmentLength)
        {
            var cut = remaining.LastIndexOfAny(
                new[] { '.', '!', '?', ';', '\n', ' ' },
                MaxSegmentLength);

            // 找不到合适断点时硬切，防止死循环。
            if (cut < MaxSegmentLength / 2)
            {
                cut = MaxSegmentLength;
            }

            var piece = remaining[..cut].Trim();
            if (piece.Length > 0)
            {
                segments.Add(piece);
            }

            remaining = remaining[cut..].Trim();
        }

        if (remaining.Length > 0)
        {
            segments.Add(remaining);
        }

        return segments;
    }

    private static bool IsMostlyChinese(string text)
    {
        var cjk = 0;
        var letters = 0;

        foreach (var ch in text)
        {
            if (ch >= 0x4E00 && ch <= 0x9FFF)
            {
                cjk++;
                letters++;
            }
            else if (char.IsLetter(ch))
            {
                letters++;
            }
        }

        return letters > 0 && cjk / (double)letters > 0.3;
    }

    private static string SanitizeFileName(string key)
    {
        var invalid = Path.GetInvalidFileNameChars();
        var buffer = key.Select(ch => invalid.Contains(ch) ? '_' : ch).ToArray();
        var name = new string(buffer).Trim();
        return name.Length > 120 ? name[..120] : name;
    }

    private static HttpClient CreateHttpClient()
    {
        var client = new HttpClient { Timeout = TimeSpan.FromSeconds(15) };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("WingetStore/1.2 (+https://github.com/tianqi-studio/WingetStore)");
        return client;
    }
}
