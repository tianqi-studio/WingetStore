using System.Runtime.InteropServices;
using System.Runtime.InteropServices.WindowsRuntime;
using System.Text.Json;
using Microsoft.Win32;
using Windows.Graphics.Imaging;
using Windows.Storage.Streams;

namespace WingetStore.Services;

/// <summary>
/// 图标获取实现：
/// 1. 已安装包从注册表 Uninstall 条目的 DisplayIcon 提取可执行文件图标；
/// 2. 未安装包或本地失败时，向 winget.run 公共 API 查询 IconUrl 并下载；
/// 3. 任一环节失败都返回 null，由界面回落首字母色块。
/// </summary>
public sealed class IconService : IIconService
{
    private const int IconPixelSize = 64;
    private const int MaxDownloadBytes = 2 * 1024 * 1024;

    private static readonly HttpClient Http = CreateHttpClient();

    private readonly ILogService _log;
    private readonly string _cacheDirectory;
    private readonly SemaphoreSlim _networkGate = new(4, 4);
    private readonly object _sync = new();
    private readonly Dictionary<string, string?> _memo = new(StringComparer.OrdinalIgnoreCase);

    private Dictionary<string, string>? _registryIcons;

    public IconService(ILogService log)
    {
        _log = log;
        _cacheDirectory = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "WingetStore",
            "icons");
        Directory.CreateDirectory(_cacheDirectory);
    }

    public async Task<string?> GetIconAsync(string packageId, string displayName, bool isInstalled, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(packageId))
        {
            return null;
        }

        lock (_sync)
        {
            if (_memo.TryGetValue(packageId, out var known))
            {
                return known;
            }
        }

        var target = Path.Combine(_cacheDirectory, SanitizeFileName(packageId) + ".png");
        if (File.Exists(target))
        {
            Remember(packageId, target);
            return target;
        }

        if (isInstalled)
        {
            try
            {
                var extracted = await Task.Run(() => TryExtractLocalIcon(displayName, target), ct).ConfigureAwait(false);
                if (extracted)
                {
                    Remember(packageId, target);
                    return target;
                }
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception ex)
            {
                _log.Warn($"本地图标提取失败：{packageId}，{ex.Message}");
            }
        }

        try
        {
            var iconUrl = await FetchIconUrlAsync(packageId, ct).ConfigureAwait(false);
            if (!string.IsNullOrWhiteSpace(iconUrl) && await TryDownloadIconAsync(iconUrl, target, ct).ConfigureAwait(false))
            {
                Remember(packageId, target);
                return target;
            }
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            _log.Warn($"网络图标获取失败：{packageId}，{ex.Message}");
        }

        Remember(packageId, null);
        return null;
    }

    public void ResetCache()
    {
        lock (_sync)
        {
            _memo.Clear();
        }
    }

    private void Remember(string packageId, string? path)
    {
        lock (_sync)
        {
            _memo[packageId] = path;
        }
    }

    private static HttpClient CreateHttpClient()
    {
        var client = new HttpClient { Timeout = TimeSpan.FromSeconds(12) };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("WingetStore/1.1 (+https://github.com/tianqi-studio/WingetStore)");
        return client;
    }

    private static string SanitizeFileName(string packageId)
    {
        var invalid = Path.GetInvalidFileNameChars();
        var buffer = packageId.Select(ch => invalid.Contains(ch) ? '_' : ch).ToArray();
        var name = new string(buffer).Trim();
        return name.Length > 120 ? name[..120] : name;
    }

    // ---------- 本地提取 ----------

    private bool TryExtractLocalIcon(string displayName, string target)
    {
        var iconPath = ResolveDisplayIcon(displayName);
        if (string.IsNullOrWhiteSpace(iconPath))
        {
            return false;
        }

        return ExtractIconToPng(iconPath, target);
    }

    private string? ResolveDisplayIcon(string displayName)
    {
        if (string.IsNullOrWhiteSpace(displayName))
        {
            return null;
        }

        var index = EnsureRegistryIndex();
        return index.TryGetValue(displayName.Trim(), out var icon) && !string.IsNullOrWhiteSpace(icon)
            ? icon
            : null;
    }

    /// <summary>扫描注册表卸载条目，建立「显示名称 → DisplayIcon」索引，进程内只做一次。</summary>
    private Dictionary<string, string> EnsureRegistryIndex()
    {
        if (_registryIcons is not null)
        {
            return _registryIcons;
        }

        var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var roots = new[]
        {
            @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall",
            @"SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall",
        };

        foreach (var view in new[] { RegistryView.Registry64, RegistryView.Registry32 })
        {
            foreach (var root in roots)
            {
                try
                {
                    using var baseKey = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, view);
                    CollectUninstallIcons(baseKey, root, map);
                }
                catch
                {
                    // 忽略单个视图读取失败，继续尝试其它来源。
                }
            }
        }

        try
        {
            using var baseKey = RegistryKey.OpenBaseKey(RegistryHive.CurrentUser, RegistryView.Default);
            CollectUninstallIcons(baseKey, @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall", map);
        }
        catch
        {
            // 当前用户卸载项读取失败不影响整体。
        }

        _registryIcons = map;
        return map;
    }

    private static void CollectUninstallIcons(RegistryKey baseKey, string root, Dictionary<string, string> map)
    {
        using var uninstall = baseKey.OpenSubKey(root);
        if (uninstall is null)
        {
            return;
        }

        foreach (var subName in uninstall.GetSubKeyNames())
        {
            try
            {
                using var sub = uninstall.OpenSubKey(subName);
                if (sub is null)
                {
                    continue;
                }

                var name = sub.GetValue("DisplayName") as string;
                var icon = sub.GetValue("DisplayIcon") as string;
                if (string.IsNullOrWhiteSpace(name) || string.IsNullOrWhiteSpace(icon))
                {
                    continue;
                }

                var trimmed = name.Trim();
                if (!map.ContainsKey(trimmed))
                {
                    map[trimmed] = icon.Trim();
                }
            }
            catch
            {
                // 个别键可能访问受限，跳过即可。
            }
        }
    }

    private static bool ExtractIconToPng(string iconSpec, string target)
    {
        var (file, index) = ParseIconSpec(iconSpec);
        if (string.IsNullOrWhiteSpace(file) || !File.Exists(file))
        {
            return false;
        }

        var large = new IntPtr[1];
        var small = new IntPtr[1];
        var extracted = ExtractIconEx(file, index, large, small, 1);
        if (extracted == 0)
        {
            return false;
        }

        var hIcon = large[0] != IntPtr.Zero ? large[0] : small[0];
        if (hIcon == IntPtr.Zero)
        {
            return false;
        }

        try
        {
            return SaveIconAsPng(hIcon, target);
        }
        finally
        {
            DestroyIcon(hIcon);
            if (small[0] != IntPtr.Zero && small[0] != hIcon)
            {
                DestroyIcon(small[0]);
            }
        }
    }

    /// <summary>DisplayIcon 可能是 "app.exe" 或 "app.exe,0" 或 "app.exe,-101"。</summary>
    private static (string File, int Index) ParseIconSpec(string iconSpec)
    {
        var text = iconSpec.Trim().Trim('"');
        var comma = text.LastIndexOf(',');

        if (comma > 1 && int.TryParse(text[(comma + 1)..].Trim(), out var index))
        {
            var candidate = text[..comma].Trim().Trim('"');
            if (File.Exists(candidate))
            {
                return (candidate, Math.Abs(index));
            }
        }

        return (text, 0);
    }

    private static bool SaveIconAsPng(IntPtr hIcon, string target)
    {
        if (!GetIconInfo(hIcon, out var iconInfo))
        {
            return false;
        }

        var screenDc = GetDC(IntPtr.Zero);
        var memoryDc = CreateCompatibleDC(screenDc);

        try
        {
            var previous = SelectObject(memoryDc, iconInfo.ColorBitmap);
            try
            {
                if (GetObject(iconInfo.ColorBitmap, Marshal.SizeOf<NativeBitmap>(), out var bitmap) == 0)
                {
                    return false;
                }

                var width = bitmap.Width;
                var height = bitmap.Height;
                if (width <= 0 || height <= 0 || width > 512 || height > 512)
                {
                    return false;
                }

                var header = new BitmapInfoHeader
                {
                    Size = Marshal.SizeOf<BitmapInfoHeader>(),
                    Width = width,
                    Height = -height,
                    Planes = 1,
                    BitCount = 32,
                    Compression = 0,
                };

                var info = new BitmapInfo { Header = header };
                var pixels = new byte[width * height * 4];

                if (GetDIBits(memoryDc, iconInfo.ColorBitmap, 0, (uint)height, pixels, ref info, 0) == 0)
                {
                    return false;
                }

                EnsureAlpha(pixels);
                return WritePng(pixels, width, height, target);
            }
            finally
            {
                SelectObject(memoryDc, previous);
            }
        }
        finally
        {
            DeleteDC(memoryDc);
            ReleaseDC(IntPtr.Zero, screenDc);
            DeleteObject(iconInfo.ColorBitmap);
            DeleteObject(iconInfo.MaskBitmap);
        }
    }

    /// <summary>部分旧图标的 32 位位图 alpha 通道全为 0，此时按不透明处理。</summary>
    private static void EnsureAlpha(byte[] pixels)
    {
        for (var i = 3; i < pixels.Length; i += 4)
        {
            if (pixels[i] != 0)
            {
                return;
            }
        }

        for (var i = 3; i < pixels.Length; i += 4)
        {
            pixels[i] = 255;
        }
    }

    private static bool WritePng(byte[] bgra, int width, int height, string target)
    {
        var temp = target + ".tmp";

        try
        {
            using (var file = File.Create(temp))
            {
                using var stream = file.AsRandomAccessStream();
                var encoder = BitmapEncoder
                    .CreateAsync(BitmapEncoder.PngEncoderId, stream)
                    .AsTask()
                    .GetAwaiter()
                    .GetResult();

                encoder.SetPixelData(
                    BitmapPixelFormat.Bgra8,
                    BitmapAlphaMode.Straight,
                    (uint)width,
                    (uint)height,
                    96,
                    96,
                    bgra);

                encoder.FlushAsync().AsTask().GetAwaiter().GetResult();
            }

            File.Move(temp, target, true);
            return true;
        }
        catch
        {
            try
            {
                if (File.Exists(temp))
                {
                    File.Delete(temp);
                }
            }
            catch
            {
                // 清理失败不影响返回值。
            }

            return false;
        }
    }

    // ---------- 网络获取 ----------

    private async Task<string?> FetchIconUrlAsync(string packageId, CancellationToken ct)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(3));

        await _networkGate.WaitAsync(timeout.Token).ConfigureAwait(false);
        try
        {
            var request = $"https://api.winget.run/v2/packages/{Uri.EscapeDataString(packageId)}";
            using var response = await Http.GetAsync(request, timeout.Token).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
            {
                return null;
            }

            await using var stream = await response.Content.ReadAsStreamAsync(timeout.Token).ConfigureAwait(false);
            using var document = await JsonDocument.ParseAsync(stream, default, timeout.Token).ConfigureAwait(false);

            if (!document.RootElement.TryGetProperty("Packages", out var packages) ||
                packages.ValueKind != JsonValueKind.Array)
            {
                return null;
            }

            foreach (var item in packages.EnumerateArray())
            {
                if (!item.TryGetProperty("Id", out var idProperty) ||
                    !string.Equals(idProperty.GetString(), packageId, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                if (item.TryGetProperty("IconUrl", out var iconProperty) &&
                    iconProperty.ValueKind == JsonValueKind.String)
                {
                    var value = iconProperty.GetString();
                    if (!string.IsNullOrWhiteSpace(value))
                    {
                        return value;
                    }
                }

                return null;
            }

            return null;
        }
        finally
        {
            _networkGate.Release();
        }
    }

    private async Task<bool> TryDownloadIconAsync(string iconUrl, string target, CancellationToken ct)
    {
        if (!Uri.TryCreate(iconUrl, UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps)
        {
            return false;
        }

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(8));

        await _networkGate.WaitAsync(timeout.Token).ConfigureAwait(false);
        try
        {
            using var response = await Http.GetAsync(uri, timeout.Token).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
            {
                return false;
            }

            if (response.Content.Headers.ContentLength is > MaxDownloadBytes)
            {
                return false;
            }

            var bytes = await response.Content.ReadAsByteArrayAsync(timeout.Token).ConfigureAwait(false);
            return bytes.Length > 0 && await SaveRemoteImageAsPngAsync(bytes, target).ConfigureAwait(false);
        }
        finally
        {
            _networkGate.Release();
        }
    }

    /// <summary>远端可能是 png、jpg、ico 或 svg；前三者由 WIC 解码，SVG 直接放弃。</summary>
    private static async Task<bool> SaveRemoteImageAsPngAsync(byte[] bytes, string target)
    {
        if (bytes.Length > 8 && bytes[0] == 0x3C && bytes[1] == 0x73)
        {
            // 以 "<s" 开头，判定为 SVG，WIC 不支持解码。
            return false;
        }

        try
        {
            using var input = new MemoryStream(bytes, writable: false);
            using var randomAccess = input.AsRandomAccessStream();

            var decoder = await BitmapDecoder.CreateAsync(randomAccess).AsTask().ConfigureAwait(false);
            var transform = new BitmapTransform
            {
                ScaledWidth = IconPixelSize,
                ScaledHeight = IconPixelSize,
                InterpolationMode = BitmapInterpolationMode.Fant,
            };

            var pixelData = await decoder
                .GetPixelDataAsync(
                    BitmapPixelFormat.Bgra8,
                    BitmapAlphaMode.Premultiplied,
                    transform,
                    ExifOrientationMode.IgnoreExifOrientation,
                    ColorManagementMode.DoNotColorManage)
                .AsTask()
                .ConfigureAwait(false);

            var pixels = pixelData.DetachPixelData();
            return WritePng(pixels, IconPixelSize, IconPixelSize, target);
        }
        catch
        {
            return false;
        }
    }

    // ---------- Win32 ----------

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern uint ExtractIconEx(string file, int index, IntPtr[] largeIcons, IntPtr[] smallIcons, uint count);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DestroyIcon(IntPtr hIcon);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetIconInfo(IntPtr hIcon, out IconInfo info);

    [DllImport("user32.dll")]
    private static extern IntPtr GetDC(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern int ReleaseDC(IntPtr hWnd, IntPtr hDc);

    [DllImport("gdi32.dll")]
    private static extern IntPtr CreateCompatibleDC(IntPtr hDc);

    [DllImport("gdi32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DeleteDC(IntPtr hDc);

    [DllImport("gdi32.dll")]
    private static extern IntPtr SelectObject(IntPtr hDc, IntPtr hObject);

    [DllImport("gdi32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DeleteObject(IntPtr hObject);

    [DllImport("gdi32.dll")]
    private static extern int GetObject(IntPtr hObject, int size, out NativeBitmap bitmap);

    [DllImport("gdi32.dll")]
    private static extern int GetDIBits(IntPtr hDc, IntPtr hBitmap, uint start, uint lines, byte[] bits, ref BitmapInfo info, uint usage);

    [StructLayout(LayoutKind.Sequential)]
    private struct IconInfo
    {
        public int IsIcon;
        public int XHotspot;
        public int YHotspot;
        public IntPtr MaskBitmap;
        public IntPtr ColorBitmap;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct NativeBitmap
    {
        public int Type;
        public int Width;
        public int Height;
        public int WidthBytes;
        public ushort Planes;
        public ushort BitsPixel;
        public IntPtr Bits;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct BitmapInfoHeader
    {
        public int Size;
        public int Width;
        public int Height;
        public ushort Planes;
        public ushort BitCount;
        public int Compression;
        public int SizeImage;
        public int XPelsPerMeter;
        public int YPelsPerMeter;
        public int ClrUsed;
        public int ClrImportant;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct BitmapInfo
    {
        public BitmapInfoHeader Header;
        public uint Colors;
    }
}
