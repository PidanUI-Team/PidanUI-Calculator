using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.IO;
using System.Text;

namespace PidanUI.Calc.App.Services;

/// <summary>
/// 运行日志记录。按天分文件（Logs/yyyy-MM-dd.log），追加写入，
/// 记录应用启动/退出、模式切换、设置变更、计算错误等关键事件。
/// 所有 IO 失败都被吞掉——日志不应影响计算器主功能。
/// </summary>
internal static class LogService
{
    private static readonly object Sync = new();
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

    [SuppressMessage("Design", "CA1031:Do not catch general exception types", Justification = "Logging must never disrupt calculator operation.")]
    private static void Write(string level, string message)
    {
        try
        {
            lock (Sync)
            {
                Directory.CreateDirectory(LogDirectory);
                string fileName = DateTime.Now.ToString("yyyy-MM-dd", invariant) + ".log";
                string path = Path.Combine(LogDirectory, fileName);
                string line = $"[{DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss", invariant)}] [{level}] {message}{Environment.NewLine}";
                File.AppendAllText(path, line, Encoding.UTF8);
            }
        }
        catch
        {
            // 日志写入失败不影响运行（磁盘只读、目录被占用等）
        }
    }
}
