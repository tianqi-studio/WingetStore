using WingetStore.Models;

namespace WingetStore.Services;

/// <summary>
/// 包数据聚合服务：搜索结果来自 COM（失败降级 CLI），已安装列表由 COM 与 CLI 合并，
/// 详情与版本由 CLI 提供并缓存 5 分钟。
/// </summary>
public sealed class PackageService : IPackageService
{
    private static readonly TimeSpan DetailCacheDuration = TimeSpan.FromMinutes(5);
    private static readonly TimeSpan ListCacheDuration = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan SourceCacheDuration = TimeSpan.FromSeconds(60);

    private readonly object _sync = new();
    private readonly IWingetCatalogService _catalog;
    private readonly IWingetCliService _cli;
    private readonly ILogService _log;

    private readonly Dictionary<string, CacheEntry<PackageDetail>> _detailCache = new(StringComparer.OrdinalIgnoreCase);
    private IReadOnlyList<InstalledPackage>? _installedCache;
    private DateTimeOffset _installedExpiresAt;
    private IReadOnlyList<UpgradeItem>? _upgradeCache;
    private DateTimeOffset _upgradeExpiresAt;
    private IReadOnlyList<WingetSource>? _sourceCache;
    private DateTimeOffset _sourceExpiresAt;
    private bool _comMode = true;

    public PackageService(IWingetCatalogService catalog, IWingetCliService cli, ILogService log)
    {
        _catalog = catalog;
        _cli = cli;
        _log = log;
    }

    public bool IsComMode => _comMode && _catalog.IsComAvailable;

    public event EventHandler<string>? ComFallbackOccurred;

    public async Task<IReadOnlyList<PackageSummary>> SearchAsync(string keyword, string? source, CancellationToken ct)
    {
        var trimmed = keyword.Trim();
        if (trimmed.Length == 0)
        {
            return Array.Empty<PackageSummary>();
        }

        var useSpecificSource = !string.IsNullOrWhiteSpace(source)
            && !string.Equals(source, "winget", StringComparison.OrdinalIgnoreCase)
            && !string.Equals(source, "全部源", StringComparison.OrdinalIgnoreCase);

        if (useSpecificSource)
        {
            return await _cli.SearchFallbackAsync(trimmed, source!, ct).ConfigureAwait(false);
        }

        var results = await _catalog.SearchAsync(trimmed, ct).ConfigureAwait(false);
        CheckFallback();

        if (results.Count == 0)
        {
            results = await _cli.SearchFallbackAsync(trimmed, "winget", ct).ConfigureAwait(false);
        }

        return results;
    }

    public async Task<PackageSummary?> FindByIdAsync(string id, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(id))
        {
            return null;
        }

        var result = await _catalog.FindByIdAsync(id, ct).ConfigureAwait(false);
        CheckFallback();

        if (result is not null)
        {
            return result;
        }

        // COM 不可用时用 CLI 搜索兜底，保证推荐位仍有内容。
        var fallback = await _cli.SearchFallbackAsync(id, "winget", ct).ConfigureAwait(false);
        return fallback.FirstOrDefault(item => string.Equals(item.Id, id, StringComparison.OrdinalIgnoreCase))
            ?? fallback.FirstOrDefault();
    }

    public async Task<IReadOnlyList<InstalledPackage>> GetInstalledAsync(bool forceRefresh, CancellationToken ct)
    {
        if (!forceRefresh)
        {
            lock (_sync)
            {
                if (_installedCache is not null && DateTimeOffset.Now < _installedExpiresAt)
                {
                    return _installedCache;
                }
            }
        }

        var cliItems = await _cli.ListInstalledAsync(ct).ConfigureAwait(false);
        var comItems = await _catalog.GetInstalledAsync(ct).ConfigureAwait(false);
        CheckFallback();

        IReadOnlyList<InstalledPackage> merged;
        if (comItems.Count == 0)
        {
            merged = cliItems;
        }
        else
        {
            var cliMap = new Dictionary<string, InstalledPackage>(StringComparer.OrdinalIgnoreCase);
            foreach (var item in cliItems)
            {
                cliMap[item.Id] = item;
            }

            var list = new List<InstalledPackage>(comItems.Count);
            var covered = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            foreach (var com in comItems)
            {
                covered.Add(com.Id);
                cliMap.TryGetValue(com.Id, out var cli);

                list.Add(new InstalledPackage
                {
                    Id = com.Id,
                    Name = string.IsNullOrWhiteSpace(com.Name) ? com.Id : com.Name,
                    Publisher = com.Publisher,
                    Version = cli?.Version ?? "未知",
                    Source = cli?.Source ?? "winget",
                    AvailableVersion = cli?.AvailableVersion,
                });
            }

            foreach (var cli in cliItems)
            {
                if (covered.Add(cli.Id))
                {
                    list.Add(cli);
                }
            }

            merged = list;
        }

        lock (_sync)
        {
            _installedCache = merged;
            _installedExpiresAt = DateTimeOffset.Now.Add(ListCacheDuration);
        }

        return merged;
    }

    public async Task<IReadOnlyList<UpgradeItem>> GetUpgradesAsync(bool forceRefresh, CancellationToken ct)
    {
        if (!forceRefresh)
        {
            lock (_sync)
            {
                if (_upgradeCache is not null && DateTimeOffset.Now < _upgradeExpiresAt)
                {
                    return _upgradeCache;
                }
            }
        }

        var items = await _cli.ListUpgradesAsync(ct).ConfigureAwait(false);
        lock (_sync)
        {
            _upgradeCache = items;
            _upgradeExpiresAt = DateTimeOffset.Now.Add(ListCacheDuration);
        }

        return items;
    }

    public async Task<PackageDetail?> GetDetailAsync(string id, string? source, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(id))
        {
            return null;
        }

        lock (_sync)
        {
            if (_detailCache.TryGetValue(id, out var cached) && DateTimeOffset.Now < cached.ExpiresAt)
            {
                return cached.Value;
            }
        }

        var detail = await _cli.ShowAsync(id, source, ct).ConfigureAwait(false);
        if (detail is null)
        {
            return null;
        }

        var versions = await _cli.GetVersionsAsync(id, detail.Source, ct).ConfigureAwait(false);
        var merged = new PackageDetail
        {
            Id = detail.Id,
            Name = detail.Name,
            Publisher = detail.Publisher,
            Description = detail.Description,
            License = detail.License,
            Homepage = detail.Homepage,
            InstallerType = detail.InstallerType,
            LatestVersion = detail.LatestVersion,
            Source = detail.Source,
            RawText = detail.RawText,
            Versions = versions,
        };

        lock (_sync)
        {
            _detailCache[id] = new CacheEntry<PackageDetail>
            {
                Value = merged,
                ExpiresAt = DateTimeOffset.Now.Add(DetailCacheDuration),
            };
        }

        return merged;
    }

    public Task<IReadOnlyList<string>> GetVersionsAsync(string id, CancellationToken ct)
    {
        return _cli.GetVersionsAsync(id, null, ct);
    }

    public async Task<IReadOnlyList<WingetSource>> GetSourcesAsync(bool forceRefresh, CancellationToken ct)
    {
        if (!forceRefresh)
        {
            lock (_sync)
            {
                if (_sourceCache is not null && DateTimeOffset.Now < _sourceExpiresAt)
                {
                    return _sourceCache;
                }
            }
        }

        var sources = await _cli.SourceListAsync(ct).ConfigureAwait(false);
        lock (_sync)
        {
            _sourceCache = sources;
            _sourceExpiresAt = DateTimeOffset.Now.Add(SourceCacheDuration);
        }

        return sources;
    }

    public void InvalidateCache()
    {
        lock (_sync)
        {
            _detailCache.Clear();
            _installedCache = null;
            _installedExpiresAt = DateTimeOffset.MinValue;
            _upgradeCache = null;
            _upgradeExpiresAt = DateTimeOffset.MinValue;
            _sourceCache = null;
            _sourceExpiresAt = DateTimeOffset.MinValue;
        }

        _log.Info("缓存已清空。");
    }

    private void CheckFallback()
    {
        if (_catalog.IsComAvailable || !_comMode)
        {
            return;
        }

        _comMode = false;
        var message = "COM 链路不可用，已切换到 CLI 兼容模式。";
        _log.Warn(message);
        ComFallbackOccurred?.Invoke(this, message);
    }

    private sealed class CacheEntry<T>
    {
        public T Value { get; init; } = default!;

        public DateTimeOffset ExpiresAt { get; init; }
    }
}
