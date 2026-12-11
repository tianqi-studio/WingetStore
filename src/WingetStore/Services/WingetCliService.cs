using System.Diagnostics;
using System.Text;
using System.Text.RegularExpressions;
using WingetStore.Helpers;
using WingetStore.Models;

namespace WingetStore.Services;

/// <summary>
/// winget.exe 的命令行封装。所有命令统一走 <see cref="RunAsync"/>，
/// 保证参数逐项传递、双路异步读取、ANSI 剥离与取消语义一致。
/// </summary>
public sealed class WingetCliService : IWingetCliService
{
    private static readonly Regex SpinnerRegex = new(@"^[-\|/]$", RegexOptions.Compiled);
    private static readonly Regex PercentRegex = new(@"(\d{1,3})\s*%", RegexOptions.Compiled);
    private static readonly Regex ByteRegex = new(
        @"([\d.]+)\s*(B|KB|MB|GB)\s*/\s*([\d.]+)\s*(B|KB|MB|GB)",
        RegexOptions.Compiled | RegexOptions.IgnoreCase);
    private static readonly Regex FoundRegex = new(@"^(?:Found|已找到)\s+(.+?)\s*\[(.+?)\]\s*$", RegexOptions.Compiled);

    private readonly ILogService _log;

    public WingetCliService(ILogService log)
    {
        _log = log;
    }

    public async Task<WingetResult> RunAsync(IReadOnlyList<string> args, IProgress<WingetProgress>? progress, CancellationToken ct)
    {
        var fullArgs = BuildArguments(args);
        var commandLine = "winget " + string.Join(' ', fullArgs);

        var startInfo = new ProcessStartInfo
        {
            FileName = "winget.exe",
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
        };

        foreach (var arg in fullArgs)
        {
            startInfo.ArgumentList.Add(arg);
        }

        var stdOut = new StringBuilder();
        var stdErr = new StringBuilder();
        var state = new ProgressState();

        using var process = new Process { StartInfo = startInfo };
        if (!process.Start())
        {
            throw new InvalidOperationException("无法启动 winget.exe，请确认系统已安装“应用安装程序”。");
        }

        var outputTask = ReadStreamAsync(process.StandardOutput, stdOut, line => HandleOutputLine(line, progress, state), ct);
        var errorTask = ReadStreamAsync(process.StandardError, stdErr, line => HandleOutputLine(line, progress, state), ct);

        using var registration = ct.Register(() =>
        {
            try
            {
                if (!process.HasExited)
                {
                    process.Kill(true);
                }
            }
            catch
            {
                // 进程可能已自行退出，忽略。
            }
        });

        try
        {
            await process.WaitForExitAsync(CancellationToken.None).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            _log.Warn($"等待 winget 退出时出现异常：{ex.Message}");
        }

        await Task.WhenAll(outputTask, errorTask).ConfigureAwait(false);

        var exitCode = -1;
        try
        {
            exitCode = process.HasExited ? process.ExitCode : -1;
        }
        catch
        {
            exitCode = -1;
        }

        var canceled = ct.IsCancellationRequested;

        if (progress is not null && !canceled && exitCode == 0)
        {
            progress.Report(new WingetProgress
            {
                Percent = state.Percent is null ? null : 100,
                StatusText = state.StatusText,
                ByteText = state.ByteText,
            });
        }

        _log.Info($"执行命令：{commandLine}，退出码：{exitCode}，取消：{canceled}");

        return new WingetResult
        {
            ExitCode = exitCode,
            IsCanceled = canceled,
            StdOut = stdOut.ToString(),
            StdErr = stdErr.ToString(),
            CommandLine = commandLine,
        };
    }

    public async Task<IReadOnlyList<PackageSummary>> SearchFallbackAsync(string keyword, string source, CancellationToken ct)
    {
        var effectiveSource = string.IsNullOrWhiteSpace(source) ? "winget" : source;
        var args = new List<string> { "search", keyword, "--source", effectiveSource };
        var result = await RunAsync(args, null, ct).ConfigureAwait(false);
        if (!result.IsSuccess)
        {
            return Array.Empty<PackageSummary>();
        }

        return ParseSearchResults(result.StdOut);
    }

    public async Task<PackageDetail?> ShowAsync(string id, string? source, CancellationToken ct)
    {
        var args = new List<string> { "show", "--id", id, "--exact", "--source", ResolveSource(source) };
        var result = await RunAsync(args, null, ct).ConfigureAwait(false);
        if (!result.IsSuccess)
        {
            return null;
        }

        var fields = TextParsers.ParseShowFields(result.StdOut);
        fields.TryGetValue("version", out var version);
        fields.TryGetValue("publisher", out var publisher);
        fields.TryGetValue("description", out var description);
        fields.TryGetValue("license", out var license);
        fields.TryGetValue("homepage", out var homepage);
        fields.TryGetValue("installerType", out var installerType);

        return new PackageDetail
        {
            Id = id,
            Name = ResolveFoundName(result.StdOut) ?? id,
            Publisher = publisher ?? string.Empty,
            Description = description ?? string.Empty,
            License = license ?? string.Empty,
            Homepage = homepage ?? string.Empty,
            InstallerType = installerType ?? string.Empty,
            LatestVersion = version ?? string.Empty,
            Source = string.IsNullOrWhiteSpace(source) ? "winget" : source,
            RawText = TextParsers.StripAnsi(result.StdOut).Trim(),
        };
    }

    public async Task<IReadOnlyList<string>> GetVersionsAsync(string id, string? source, CancellationToken ct)
    {
        var args = new List<string> { "show", "--id", id, "--exact", "--versions", "--source", ResolveSource(source) };
        var result = await RunAsync(args, null, ct).ConfigureAwait(false);
        if (!result.IsSuccess)
        {
            return Array.Empty<string>();
        }

        return TextParsers.ParseVersionList(result.StdOut);
    }

    public Task<WingetResult> InstallAsync(
        string id,
        string? source,
        string? version,
        string? scope,
        bool silent,
        bool force,
        IProgress<WingetProgress>? progress,
        CancellationToken ct)
    {
        var effectiveSource = string.IsNullOrWhiteSpace(source) ? "winget" : source;
        var args = new List<string> { "install", "--id", id, "--exact", "--source", effectiveSource };

        if (!string.IsNullOrWhiteSpace(version))
        {
            args.Add("--version");
            args.Add(version);
        }

        if (!string.IsNullOrWhiteSpace(scope) && scope is "user" or "machine")
        {
            args.Add("--scope");
            args.Add(scope);
        }

        if (silent)
        {
            args.Add("--silent");
        }

        if (force)
        {
            args.Add("--force");
        }

        args.Add("--accept-package-agreements");
        args.Add("--accept-source-agreements");

        return RunAsync(args, progress, ct);
    }

    public Task<WingetResult> UpgradeAsync(
        string id,
        string? version,
        bool silent,
        bool force,
        IProgress<WingetProgress>? progress,
        CancellationToken ct)
    {
        var args = new List<string> { "upgrade", "--id", id, "--exact" };

        if (!string.IsNullOrWhiteSpace(version))
        {
            args.Add("--version");
            args.Add(version);
        }

        if (silent)
        {
            args.Add("--silent");
        }

        if (force)
        {
            args.Add("--force");
        }

        args.Add("--accept-package-agreements");
        args.Add("--accept-source-agreements");

        return RunAsync(args, progress, ct);
    }

    public Task<WingetResult> UninstallAsync(string id, IProgress<WingetProgress>? progress, CancellationToken ct)
    {
        var args = new List<string> { "uninstall", "--id", id, "--exact", "--silent" };
        return RunAsync(args, progress, ct);
    }

    public async Task<IReadOnlyList<UpgradeItem>> ListUpgradesAsync(CancellationToken ct)
    {
        var args = new List<string> { "upgrade", "--include-unknown" };
        var result = await RunAsync(args, null, ct).ConfigureAwait(false);
        if (!result.IsSuccess)
        {
            return Array.Empty<UpgradeItem>();
        }

        var rows = TextParsers.ParseTable(result.StdOut, "name", "id", "version");
        var items = new List<UpgradeItem>();

        foreach (var row in rows)
        {
            row.TryGetValue("id", out var id);

            // 可升级列表可能包含 ARP 标识（形如 ARP\Machine\X64\...），因此只做非空校验。
            if (string.IsNullOrWhiteSpace(id))
            {
                continue;
            }

            row.TryGetValue("name", out var name);
            row.TryGetValue("version", out var current);
            row.TryGetValue("available", out var available);
            row.TryGetValue("source", out var source);

            items.Add(new UpgradeItem
            {
                Id = id!.Trim(),
                Name = string.IsNullOrWhiteSpace(name) ? id!.Trim() : name!.Trim(),
                CurrentVersion = string.IsNullOrWhiteSpace(current) ? "未知" : current!.Trim(),
                AvailableVersion = string.IsNullOrWhiteSpace(available) ? "未知" : available!.Trim(),
                Source = string.IsNullOrWhiteSpace(source) ? "winget" : source!.Trim(),
            });
        }
        return items;
    }

    public async Task<IReadOnlyList<InstalledPackage>> ListInstalledAsync(CancellationToken ct)
    {
        var args = new List<string> { "list" };
        var result = await RunAsync(args, null, ct).ConfigureAwait(false);
        if (!result.IsSuccess)
        {
            return Array.Empty<InstalledPackage>();
        }

        var rows = TextParsers.ParseTable(result.StdOut, "name", "id");
        var items = new List<InstalledPackage>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var row in rows)
        {
            row.TryGetValue("id", out var id);

            // 已安装列表包含 ARP、MSIX 等非 winget 标识，不能套用包标识正则。
            if (string.IsNullOrWhiteSpace(id) || !seen.Add(id))
            {
                continue;
            }

            row.TryGetValue("name", out var name);
            row.TryGetValue("version", out var version);
            row.TryGetValue("available", out var available);
            row.TryGetValue("source", out var source);

            items.Add(new InstalledPackage
            {
                Id = id!.Trim(),
                Name = string.IsNullOrWhiteSpace(name) ? id!.Trim() : name!.Trim(),
                Version = string.IsNullOrWhiteSpace(version) ? "未知" : version!.Trim(),
                AvailableVersion = string.IsNullOrWhiteSpace(available) ? null : available!.Trim(),

                // ARP 与 MSIX 条目的源列为空，标注为“本地”以便界面区分。
                Source = string.IsNullOrWhiteSpace(source) ? "本地" : source!.Trim(),
            });
        }

        return items;
    }

    public async Task<IReadOnlyList<WingetSource>> SourceListAsync(CancellationToken ct)
    {
        var args = new List<string> { "source", "list" };
        var result = await RunAsync(args, null, ct).ConfigureAwait(false);
        if (!result.IsSuccess)
        {
            return Array.Empty<WingetSource>();
        }

        var parsed = TextParsers.ParseSourceList(result.StdOut);
        return parsed
            .Select(item => new WingetSource
            {
                Name = item.Name,
                Url = item.Url,
                Type = item.Type,
            })
            .ToList();
    }

    public Task<WingetResult> SourceAddAsync(string name, string url, CancellationToken ct)
    {
        var args = new List<string> { "source", "add", "-n", name, "-a", url };
        return RunAsync(args, null, ct);
    }

    public Task<WingetResult> SourceRemoveAsync(string name, CancellationToken ct)
    {
        var args = new List<string> { "source", "remove", "-n", name };
        return RunAsync(args, null, ct);
    }

    public Task<WingetResult> SourceUpdateAsync(string name, CancellationToken ct)
    {
        var args = new List<string> { "source", "update", name };
        return RunAsync(args, null, ct);
    }

    public Task<WingetResult> ExportAsync(string path, CancellationToken ct)
    {
        var args = new List<string> { "export", "-o", path };
        return RunAsync(args, null, ct);
    }

    public Task<WingetResult> ImportAsync(string path, CancellationToken ct)
    {
        var args = new List<string>
        {
            "import",
            "-i",
            path,
            "--accept-package-agreements",
            "--accept-source-agreements",
        };
        return RunAsync(args, null, ct);
    }

    public async Task<string?> GetWingetVersionAsync(CancellationToken ct)
    {
        var args = new List<string> { "--version" };
        var result = await RunAsync(args, null, ct).ConfigureAwait(false);
        if (!result.IsSuccess)
        {
            return null;
        }

        var text = TextParsers.StripAnsi(result.StdOut).Trim();
        return string.IsNullOrWhiteSpace(text) ? null : text;
    }

    /// <summary>补充 --disable-interactivity；--version 属于纯查询，不追加。</summary>
    private static List<string> BuildArguments(IReadOnlyList<string> args)
    {
        var list = new List<string>(args);
        if (!list.Contains("--disable-interactivity") && !list.Contains("--version"))
        {
            list.Add("--disable-interactivity");
        }

        return list;
    }

    /// <summary>
    /// 详情类查询必须落到具体源：不指定源时 winget 会遍历全部源，
    /// 一旦某个源（如 msstore）协议未接受就会直接取消操作。
    /// </summary>
    private static string ResolveSource(string? source)
    {
        if (string.IsNullOrWhiteSpace(source) ||
            string.Equals(source, "全部源", StringComparison.OrdinalIgnoreCase))
        {
            return "winget";
        }

        return source;
    }

    private static async Task ReadStreamAsync(StreamReader reader, StringBuilder buffer, Action<string> onLine, CancellationToken ct)
    {
        try
        {
            while (true)
            {
                var line = await reader.ReadLineAsync(ct).ConfigureAwait(false);
                if (line is null)
                {
                    break;
                }

                lock (buffer)
                {
                    buffer.AppendLine(line);
                }

                onLine(line);
            }
        }
        catch (OperationCanceledException)
        {
            // 取消属于预期路径。
        }
        catch (IOException)
        {
            // 进程被终止时管道可能提前关闭。
        }
        catch (ObjectDisposedException)
        {
            // 进程对象已释放。
        }
    }

    private static void HandleOutputLine(string rawLine, IProgress<WingetProgress>? progress, ProgressState state)
    {
        var line = TextParsers.StripAnsi(rawLine).Trim();
        if (line.Length == 0 || SpinnerRegex.IsMatch(line))
        {
            return;
        }

        var changed = false;

        var percentMatch = PercentRegex.Match(line);
        if (percentMatch.Success &&
            int.TryParse(percentMatch.Groups[1].Value, out var percent) &&
            percent is >= 0 and <= 100)
        {
            state.Percent = percent;
            changed = true;
        }

        var byteMatch = ByteRegex.Match(line);
        if (byteMatch.Success)
        {
            state.ByteText = $"{byteMatch.Groups[1].Value} {byteMatch.Groups[2].Value} / {byteMatch.Groups[3].Value} {byteMatch.Groups[4].Value}";
            changed = true;
        }

        if (line.Length <= 120)
        {
            state.StatusText = line;
            changed = true;
        }

        if (!changed || progress is null)
        {
            return;
        }

        var now = Environment.TickCount64;
        if (now - state.LastReportTicks < 100)
        {
            return;
        }

        state.LastReportTicks = now;
        progress.Report(new WingetProgress
        {
            Percent = state.Percent,
            StatusText = state.StatusText,
            ByteText = state.ByteText,
        });
    }

    private static IReadOnlyList<PackageSummary> ParseSearchResults(string text)
    {
        var rows = TextParsers.ParseTable(text, "name", "id");
        var results = new List<PackageSummary>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var row in rows)
        {
            row.TryGetValue("id", out var id);
            if (!TextParsers.LooksLikePackageId(id) || !seen.Add(id!))
            {
                continue;
            }

            row.TryGetValue("name", out var name);
            row.TryGetValue("source", out var source);

            results.Add(new PackageSummary
            {
                Id = id!.Trim(),
                Name = string.IsNullOrWhiteSpace(name) ? id!.Trim() : name!.Trim(),
                Source = string.IsNullOrWhiteSpace(source) ? "winget" : source!.Trim(),
            });
        }

        return results;
    }

    private static string? ResolveFoundName(string text)
    {
        foreach (var raw in TextParsers.StripAnsi(text).Split('\n'))
        {
            var match = FoundRegex.Match(raw.Trim());
            if (match.Success)
            {
                return match.Groups[1].Value.Trim();
            }
        }

        return null;
    }

    /// <summary>进度解析的可变状态，单次命令内有效。</summary>
    private sealed class ProgressState
    {
        public double? Percent;
        public string StatusText = string.Empty;
        public string ByteText = string.Empty;
        public long LastReportTicks;
    }
}
