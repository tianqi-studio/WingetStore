using System.Text.RegularExpressions;

namespace WingetStore.Helpers;

/// <summary>
/// winget CLI 文本输出的解析工具：剥离控制字符、按表头定位列、解析键值详情。
/// 所有解析均以“可见文本”为准，不猜测被截断的内容。
/// </summary>
public static class TextParsers
{
    private static readonly Regex AnsiRegex = new(@"\x1B\[[0-9;?]*[ -/]*[@-~]", RegexOptions.Compiled);
    private static readonly Regex ColumnSplitRegex = new(@"[ \t]{2,}", RegexOptions.Compiled);
    private static readonly Regex SeparatorRegex = new(@"^[\s\-─—=_]+$", RegexOptions.Compiled);
    private static readonly Regex PackageIdRegex = new(@"^[A-Za-z0-9][A-Za-z0-9._\-+]*$", RegexOptions.Compiled);

    /// <summary>去掉 ANSI/VT 控制符与回车符，只保留可读文本。</summary>
    public static string StripAnsi(string? text)
    {
        if (string.IsNullOrEmpty(text))
        {
            return string.Empty;
        }

        return AnsiRegex.Replace(text, string.Empty).Replace("\r", string.Empty);
    }

    /// <summary>判断字符串是否像一个 winget 包标识。</summary>
    public static bool LooksLikePackageId(string? value)
    {
        return !string.IsNullOrWhiteSpace(value) && PackageIdRegex.IsMatch(value.Trim());
    }

    /// <summary>
    /// 解析 winget 表格输出。按“连续两个及以上空格”切列，用表头行确定列序号。
    /// </summary>
    /// <param name="text">CLI 原始输出。</param>
    /// <param name="requiredKeys">表头必须包含的规范化列名。</param>
    public static IReadOnlyList<IReadOnlyDictionary<string, string>> ParseTable(string? text, params string[] requiredKeys)
    {
        var result = new List<IReadOnlyDictionary<string, string>>();
        var lines = StripAnsi(text).Split('\n');

        var headerIndex = -1;
        var headerKeys = Array.Empty<string>();

        for (var i = 0; i < lines.Length; i++)
        {
            var line = lines[i].TrimEnd();
            if (string.IsNullOrWhiteSpace(line) || SeparatorRegex.IsMatch(line))
            {
                continue;
            }

            var cells = ColumnSplitRegex.Split(line.Trim());
            var keys = cells.Select(NormalizeColumn).ToArray();
            if (requiredKeys.Length > 0 && requiredKeys.All(k => keys.Contains(k, StringComparer.OrdinalIgnoreCase)))
            {
                headerIndex = i;
                headerKeys = keys;
                break;
            }
        }

        if (headerIndex < 0)
        {
            return result;
        }

        for (var i = headerIndex + 1; i < lines.Length; i++)
        {
            var line = lines[i].TrimEnd();
            if (string.IsNullOrWhiteSpace(line) || SeparatorRegex.IsMatch(line) || IsNoiseLine(line))
            {
                continue;
            }

            var cells = ColumnSplitRegex.Split(line.Trim());
            var row = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            for (var c = 0; c < headerKeys.Length; c++)
            {
                var key = headerKeys[c];
                if (string.IsNullOrEmpty(key) || key.StartsWith('#'))
                {
                    continue;
                }

                row[key] = c < cells.Length ? cells[c].Trim() : string.Empty;
            }

            if (row.Count > 0)
            {
                result.Add(row);
            }
        }

        return result;
    }

    /// <summary>
    /// 解析 winget show 的 “键: 值” 输出，支持全角/半角冒号与多行续写（例如描述段落）。
    /// 仅识别已知键，避免把描述里的冒号误判为字段。
    /// </summary>
    public static IReadOnlyDictionary<string, string> ParseShowFields(string? text)
    {
        var fields = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        string? currentKey = null;

        foreach (var raw in StripAnsi(text).Split('\n'))
        {
            var line = raw.TrimEnd();
            if (string.IsNullOrWhiteSpace(line))
            {
                currentKey = null;
                continue;
            }

            var trimmed = line.Trim();
            var separatorIndex = FindKeySeparator(trimmed);
            if (separatorIndex > 0)
            {
                var rawKey = trimmed.Substring(0, separatorIndex).Trim();
                var mapped = MapShowKey(rawKey);
                if (mapped is not null)
                {
                    var value = trimmed.Substring(separatorIndex + 1).Trim();
                    fields[mapped] = value;
                    currentKey = mapped;
                    continue;
                }

                // 未知但形似字段名的行：终止上一条字段的续写，避免把别的段落拼进来。
                if (IsLikelyFieldKey(rawKey))
                {
                    currentKey = null;
                    continue;
                }
            }

            if (currentKey is not null &&
                !trimmed.StartsWith("Found ", StringComparison.OrdinalIgnoreCase) &&
                !trimmed.StartsWith("已找到", StringComparison.Ordinal))
            {
                fields[currentKey] = string.IsNullOrEmpty(fields[currentKey])
                    ? trimmed
                    : $"{fields[currentKey]} {trimmed}";
            }
        }

        return fields;
    }

    /// <summary>取半角或全角冒号中更靠前的一个作为键值分隔符。</summary>
    private static int FindKeySeparator(string text)
    {
        var halfWidth = text.IndexOf(':');
        var fullWidth = text.IndexOf('：');
        if (halfWidth < 0)
        {
            return fullWidth;
        }

        if (fullWidth < 0)
        {
            return halfWidth;
        }

        return Math.Min(halfWidth, fullWidth);
    }

    /// <summary>判断冒号前的文本是否像一个字段名，用于切断无效的续写。</summary>
    private static bool IsLikelyFieldKey(string key)
    {
        if (key.Length is 0 or > 20)
        {
            return false;
        }

        if (key.StartsWith('-') || key.StartsWith('•'))
        {
            return false;
        }

        foreach (var ch in key)
        {
            if (!char.IsLetterOrDigit(ch) && !char.IsWhiteSpace(ch) && ch is not ('_' or '/' or '(' or ')' or '（' or '）'))
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>
    /// 解析 winget show --versions 的版本列表，返回按输出顺序排列的版本号。
    /// </summary>
    public static IReadOnlyList<string> ParseVersionList(string? text)
    {
        var versions = new List<string>();
        var lines = StripAnsi(text).Split('\n');
        var headerIndex = -1;

        for (var i = 0; i < lines.Length; i++)
        {
            var line = lines[i].Trim();
            if (string.IsNullOrWhiteSpace(line) || SeparatorRegex.IsMatch(line))
            {
                continue;
            }

            var cells = ColumnSplitRegex.Split(line);
            if (cells.Length > 0 && NormalizeColumn(cells[0]) == "version")
            {
                headerIndex = i;
                break;
            }
        }

        var start = headerIndex >= 0 ? headerIndex + 1 : 0;
        for (var i = start; i < lines.Length; i++)
        {
            var line = lines[i].Trim();
            if (string.IsNullOrWhiteSpace(line) || SeparatorRegex.IsMatch(line))
            {
                continue;
            }

            if (line.StartsWith("Found ", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var cells = ColumnSplitRegex.Split(line);
            var candidate = cells[0].Trim();
            if (string.IsNullOrEmpty(candidate) || NormalizeColumn(candidate) == "version")
            {
                continue;
            }

            if (!versions.Contains(candidate, StringComparer.OrdinalIgnoreCase))
            {
                versions.Add(candidate);
            }
        }

        return versions;
    }

    /// <summary>
    /// 解析 source list 的表格，映射为名称、地址与类型。
    /// winget 在地址过长时会把显式列挤到同一单元格，这里做一次尾部修正。
    /// </summary>
    public static IReadOnlyList<(string Name, string Url, string Type)> ParseSourceList(string? text)
    {
        var rows = ParseTable(text, "name", "argument");
        var sources = new List<(string, string, string)>();

        foreach (var row in rows)
        {
            if (!row.TryGetValue("name", out var name) || string.IsNullOrWhiteSpace(name))
            {
                continue;
            }

            if (name.StartsWith("--", StringComparison.Ordinal))
            {
                continue;
            }

            row.TryGetValue("argument", out var url);
            row.TryGetValue("explicit", out var explicitValue);

            var nameText = name.Trim();
            var urlText = (url ?? string.Empty).Trim();
            var explicitText = (explicitValue ?? string.Empty).Trim();

            // 名称或地址过长时，winget 的列宽会把相邻列挤进同一单元格，这里逐种情况还原。
            if (urlText.Equals("true", StringComparison.OrdinalIgnoreCase) ||
                urlText.Equals("false", StringComparison.OrdinalIgnoreCase))
            {
                explicitText = urlText;
                urlText = string.Empty;
            }

            if (urlText.Length == 0)
            {
                var httpIndex = nameText.IndexOf("http", StringComparison.OrdinalIgnoreCase);
                if (httpIndex > 0)
                {
                    urlText = nameText.Substring(httpIndex).Trim();
                    nameText = nameText.Substring(0, httpIndex).Trim();
                }
            }

            if (explicitText.Length == 0)
            {
                if (urlText.EndsWith(" false", StringComparison.OrdinalIgnoreCase))
                {
                    urlText = urlText.Substring(0, urlText.Length - 6).TrimEnd();
                    explicitText = "false";
                }
                else if (urlText.EndsWith(" true", StringComparison.OrdinalIgnoreCase))
                {
                    urlText = urlText.Substring(0, urlText.Length - 5).TrimEnd();
                    explicitText = "true";
                }
            }

            var type = string.Equals(explicitText, "true", StringComparison.OrdinalIgnoreCase)
                ? "显式添加"
                : "系统默认";

            sources.Add((nameText, urlText, type));
        }

        return sources;
    }

    /// <summary>把表头单元格规范化为统一的列键。</summary>
    public static string NormalizeColumn(string? header)
    {
        if (string.IsNullOrWhiteSpace(header))
        {
            return string.Empty;
        }

        var key = header.Trim().ToLowerInvariant().Replace(" ", string.Empty);
        return key switch
        {
            "name" or "名称" or "名字" => "name",
            "id" or "标识" or "标识符" or "包id" or "包标识" => "id",
            "version" or "版本" => "version",
            "available" or "可用" or "可用版本" => "available",
            "source" or "源" or "来源" => "source",
            "argument" or "参数" or "地址" => "argument",
            "explicit" or "显式" => "explicit",
            "match" or "匹配" => "match",
            _ => key,
        };
    }

    /// <summary>把 show 输出的原始键映射为内部字段名，未知键返回 null。</summary>
    private static string? MapShowKey(string rawKey)
    {
        var key = rawKey.Trim().ToLowerInvariant().Replace(" ", string.Empty);
        var mapped = key switch
        {
            "version" or "版本" => "version",
            "publisher" or "发布者" => "publisher",
            "description" or "描述" => "description",
            "license" or "许可证" => "license",
            "homepageurl" or "主页url" or "主页" => "homepage",
            "installertype" or "安装程序类型" or "安装类型" => "installerType",
            "installer" or "安装程序" => "installerSection",
            "author" or "作者" => "author",
            "copyright" or "版权" or "版权所有" => "copyright",
            "moniker" or "别名" or "绰号" => "moniker",
            "tags" or "标签" => "tags",
            "releasenotesurl" or "发行说明url" => "releaseNotesUrl",
            "releasenotes" or "发行说明" => "releaseNotes",
            "packageurl" or "包url" => "packageUrl",
            "publisherurl" or "发布者url" => "publisherUrl",
            "manifestversion" or "清单版本" => "manifestVersion",
            _ => null,
        };

        if (mapped is not null)
        {
            return mapped;
        }

        // URL 类字段单独归档，绝不能覆盖同名的文本字段。
        if (key.Contains("url") || key.Contains("链接"))
        {
            if (key.Contains("安装程序") || key.Contains("installer"))
            {
                return "installerUrl";
            }

            if (key.Contains("发布") || key.Contains("publisher"))
            {
                return "publisherUrl";
            }

            if (key.Contains("许可证") || key.Contains("license"))
            {
                return "licenseUrl";
            }

            return "otherUrl";
        }

        // “发行说明”必须先于“发行/发布”判断，否则会被误判成发布者。
        if (key.Contains("说明"))
        {
            return "releaseNotes";
        }

        // 哈希、校验值等不属于需要展示的字段。
        if (key.Contains("sha") || key.Contains("哈希") || key.Contains("校验"))
        {
            return null;
        }

        if (key.Contains("绰号") || key.Contains("别名") || key.Contains("moniker"))
        {
            return "moniker";
        }

        if (key.Contains("版本"))
        {
            return "version";
        }

        if (key.Contains("发布者") || key.Contains("发布商") || key.Contains("发行者") ||
            key.Contains("出版商") || key.Contains("发布服务器"))
        {
            return "publisher";
        }

        if (key.Contains("描述") || key.Contains("简介"))
        {
            return "description";
        }

        if (key.Contains("许可"))
        {
            return "license";
        }

        if (key.Contains("主页") || key.Contains("网站"))
        {
            return "homepage";
        }

        if (key.Contains("安装程序") || key.Contains("安装类型"))
        {
            return "installerType";
        }

        if (key.Contains("作者"))
        {
            return "author";
        }

        if (key.Contains("版权"))
        {
            return "copyright";
        }

        return null;
    }

    /// <summary>判断是否为汇总提示行（例如 “3 upgrades available”），这类行不是数据行。</summary>
    private static bool IsNoiseLine(string line)
    {
        var lower = line.ToLowerInvariant();
        if (lower.Contains("upgrades available") || lower.Contains("upgrade available"))
        {
            return true;
        }

        if (line.Contains("升级可用") || line.Contains("个升级") || line.Contains("项升级"))
        {
            return true;
        }

        if (lower.Contains("no installed package") || line.Contains("未找到已安装"))
        {
            return true;
        }

        if (lower.Contains("no applicable update") || lower.Contains("no available upgrade"))
        {
            return true;
        }

        if (lower.StartsWith("the following") || line.StartsWith("以下"))
        {
            return true;
        }

        return false;
    }
}
