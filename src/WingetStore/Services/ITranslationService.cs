namespace WingetStore.Services;

/// <summary>
/// 应用简介翻译：把英文描述转成中文，结果按包标识缓存到本地。
/// </summary>
public interface ITranslationService
{
    /// <summary>
    /// 翻译文本。命中缓存时直接返回；失败或配额耗尽返回 null。
    /// </summary>
    /// <param name="text">待翻译原文。</param>
    /// <param name="cacheKey">缓存键，通常为包标识。</param>
    /// <param name="ct">取消令牌。</param>
    Task<string?> TranslateAsync(string text, string cacheKey, CancellationToken ct);
}
