using Microsoft.Management.Deployment;
using WingetStore.Models;

namespace WingetStore.Services;

/// <summary>
/// 基于 winget COM API 的目录服务。只使用 PackageManager / PackageCatalog 的官方成员，
/// 版本号一律不从 COM 读取。任何异常都会切换到 CLI 兼容模式。
/// </summary>
public sealed class WingetCatalogService : IWingetCatalogService
{
    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly ILogService _log;
    private readonly IWingetCliService _cli;
    private volatile bool _comAvailable = true;

    public WingetCatalogService(ILogService log, IWingetCliService cli)
    {
        _log = log;
        _cli = cli;
    }

    public bool IsComAvailable => _comAvailable;

    public async Task<IReadOnlyList<PackageSummary>> SearchAsync(string keyword, CancellationToken ct)
    {
        if (!_comAvailable)
        {
            return await _cli.SearchFallbackAsync(keyword, "winget", ct).ConfigureAwait(false);
        }

        Exception? failure = null;
        IReadOnlyList<PackageSummary>? results = null;

        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            var catalog = await ConnectWindowsCatalogAsync().ConfigureAwait(false);
            var options = new FindPackagesOptions { ResultLimit = 100 };
            options.Filters.Add(new PackageMatchFilter
            {
                Field = PackageMatchField.Name,
                Option = PackageFieldMatchOption.ContainsCaseInsensitive,
                Value = keyword,
            });

            var found = await catalog.FindPackagesAsync(options);
            results = MapMatches(found);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            failure = ex;
        }
        finally
        {
            _gate.Release();
        }

        if (failure is not null)
        {
            MarkComFailed(failure);
            return await _cli.SearchFallbackAsync(keyword, "winget", ct).ConfigureAwait(false);
        }

        return results ?? Array.Empty<PackageSummary>();
    }

    public async Task<IReadOnlyList<PackageSummary>> GetInstalledAsync(CancellationToken ct)
    {
        if (!_comAvailable)
        {
            return Array.Empty<PackageSummary>();
        }

        Exception? failure = null;
        IReadOnlyList<PackageSummary>? results = null;

        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            var manager = new PackageManager();
            var reference = manager.GetLocalPackageCatalog(LocalPackageCatalog.InstalledPackages);
            var connect = await reference.ConnectAsync();
            var installedCatalog = connect.PackageCatalog;
            if (installedCatalog is null)
            {
                throw new InvalidOperationException("catalog connect failed: PackageCatalog unavailable");
            }

            var options = new FindPackagesOptions { ResultLimit = 1000 };
            var found = await installedCatalog.FindPackagesAsync(options);
            results = MapMatches(found);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            failure = ex;
        }
        finally
        {
            _gate.Release();
        }

        if (failure is not null)
        {
            MarkComFailed(failure);
            return Array.Empty<PackageSummary>();
        }

        return results ?? Array.Empty<PackageSummary>();
    }

    public async Task<PackageSummary?> FindByIdAsync(string id, CancellationToken ct)
    {
        if (!_comAvailable)
        {
            return null;
        }

        Exception? failure = null;
        PackageSummary? result = null;

        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            var catalog = await ConnectWindowsCatalogAsync().ConfigureAwait(false);
            var options = new FindPackagesOptions { ResultLimit = 5 };
            options.Filters.Add(new PackageMatchFilter
            {
                Field = PackageMatchField.Id,
                Option = PackageFieldMatchOption.Equals,
                Value = id,
            });

            var found = await catalog.FindPackagesAsync(options);
            var matches = MapMatches(found);
            result = matches.FirstOrDefault(item => string.Equals(item.Id, id, StringComparison.OrdinalIgnoreCase))
                ?? matches.FirstOrDefault();
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            failure = ex;
        }
        finally
        {
            _gate.Release();
        }

        if (failure is not null)
        {
            MarkComFailed(failure);
            return null;
        }

        return result;
    }

    private static async Task<PackageCatalog> ConnectWindowsCatalogAsync()
    {
        var manager = new PackageManager();
        var reference = manager.GetPredefinedPackageCatalog(PredefinedPackageCatalog.OpenWindowsCatalog);
        var connect = await reference.ConnectAsync();
        var catalog = connect.PackageCatalog;
        if (catalog is null)
        {
            throw new InvalidOperationException("catalog connect failed: PackageCatalog unavailable");
        }

        return catalog;
    }

    private static IReadOnlyList<PackageSummary> MapMatches(FindPackagesResult found)
    {
        var results = new List<PackageSummary>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var match in found.Matches)
        {
            var package = match.CatalogPackage;
            if (package is null)
            {
                continue;
            }

            var id = package.Id;
            if (string.IsNullOrWhiteSpace(id) || !seen.Add(id))
            {
                continue;
            }

            var publisher = string.Empty;
            try
            {
                publisher = package.DefaultInstallVersion?.Publisher ?? string.Empty;
            }
            catch
            {
                // 个别包没有可用的安装版本，发布者留空即可。
            }

            results.Add(new PackageSummary
            {
                Id = id,
                Name = package.Name ?? id,
                Publisher = publisher,
                Description = string.Empty,
                Source = "winget",
            });
        }

        return results;
    }

    private void MarkComFailed(Exception exception)
    {
        if (_comAvailable)
        {
            _comAvailable = false;
            _log.Error("winget COM 调用失败，已切换到 CLI 兼容模式", exception);
        }
    }
}
