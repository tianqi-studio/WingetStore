namespace WingetStore.Services;

/// <summary>
/// 应用日志服务，日志按天写入 %LOCALAPPDATA%\WingetStore\logs。
/// </summary>
public interface ILogService
{
    /// <summary>日志目录绝对路径。</summary>
    string LogDirectory { get; }

    /// <summary>记录普通信息。</summary>
    void Info(string message);

    /// <summary>记录警告。</summary>
    void Warn(string message);

    /// <summary>记录错误，可附带异常堆栈。</summary>
    void Error(string message, Exception? exception = null);
}
