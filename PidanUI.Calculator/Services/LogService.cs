using System.Globalization;
using System.IO;

namespace PidanUI.Calculator.Services;

/// <summary>
/// 运行日志记录。按天分文件（Logs/yyyy-MM-dd.log），追加写入，
/// 记录应用启动/退出、模式切换、设置变更、计算错误等关键事件。
/// 写盘交给 <see cref="FileWriteQueue"/> 的后台线程，调用方（含 UI 线程）不会被磁盘 IO 阻塞；
/// 日志失败也不影响计算器主功能。
/// </summary>
internal static class LogService
{
    private static readonly CultureInfo invariant = CultureInfo.InvariantCulture;

    /// <summary>日志目录绝对路径（exe 同目录下的 Logs）。</summary>
    public static string LogDirectory { get; } =
        Path.Combine(AppContext.BaseDirectory, AppConstants.LogsFolderName);

    /// <summary>写入一条 INFO 日志。</summary>
    public static void Info(string message) => Write("INFO", message);

    /// <summary>写入一条 WARN 日志。</summary>
    public static void Warn(string message) => Write("WARN", message);

    /// <summary>写入一条 ERROR 日志。</summary>
    public static void Error(string message) => Write("ERROR", message);

    /// <summary>写入一条 ERROR 日志，并附上异常类型与完整堆栈（未处理异常排查用）。</summary>
    public static void Error(string message, Exception exception) =>
        Write("ERROR", message + Environment.NewLine + exception);

    private static void Write(string level, string message)
    {
        // 只取一次当前时间，避免跨零点时文件名与行内时间戳不一致
        DateTime now = DateTime.Now;
        string fileName = now.ToString("yyyy-MM-dd", invariant) + ".log";
        string line = $"[{now.ToString("yyyy-MM-dd HH:mm:ss", invariant)}] [{level}] {message}{Environment.NewLine}";
        FileWriteQueue.Enqueue(Path.Combine(LogDirectory, fileName), line);
    }
}
