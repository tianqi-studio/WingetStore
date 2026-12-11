using System.Text;

namespace WingetStore.Services;

/// <summary>
/// 按天滚动的文件日志实现，线程安全，自动清理 7 天前的日志。
/// </summary>
public sealed class LogService : ILogService
{
    private readonly object _sync = new();
    private readonly string _directory;
    private bool _initialized;

    public LogService()
    {
        _directory = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "WingetStore",
            "logs");
    }

    public string LogDirectory
    {
        get
        {
            EnsureInitialized();
            return _directory;
        }
    }

    public void Info(string message) => Write("INFO", message);

    public void Warn(string message) => Write("WARN", message);

    public void Error(string message, Exception? exception = null)
    {
        var text = exception is null
            ? message
            : $"{message}{Environment.NewLine}{exception}";
        Write("ERROR", text);
    }

    private void Write(string level, string message)
    {
        try
        {
            EnsureInitialized();
            lock (_sync)
            {
                var path = Path.Combine(_directory, $"app-{DateTime.Now:yyyyMMdd}.log");
                var line = $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff}] [{level}] {message}{Environment.NewLine}";
                File.AppendAllText(path, line, Encoding.UTF8);
            }
        }
        catch
        {
            // 日志写入失败属于可容忍故障，不得影响主流程。
        }
    }

    private void EnsureInitialized()
    {
        if (_initialized)
        {
            return;
        }

        lock (_sync)
        {
            if (_initialized)
            {
                return;
            }

            Directory.CreateDirectory(_directory);
            CleanupExpiredLogs();
            _initialized = true;
        }
    }

    private void CleanupExpiredLogs()
    {
        try
        {
            var threshold = DateTime.Now.AddDays(-7);
            foreach (var file in Directory.EnumerateFiles(_directory, "app-*.log"))
            {
                if (File.GetLastWriteTime(file) < threshold)
                {
                    File.Delete(file);
                }
            }
        }
        catch
        {
            // 清理失败不影响日志功能。
        }
    }
}
