using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;

namespace PidanUI.Calculator.Services;

/// <summary>
/// 未处理异常的报告：保留最近若干条错误，拼成一份可直接复制的纯文本，
/// 供错误窗口展示。进程内静态单例，任何线程都可写入；加锁保证多线程崩溃时不会写坏队列。
/// </summary>
internal static class ErrorReportService
{
    /// <summary>保留的近期错误条数：够看出"同一个异常反复抛"，又不至于把窗口撑爆。</summary>
    private const int MaxRecent = 12;

    private static readonly Lock Gate = new();
    private static readonly Queue<RecentError> Recent = new();

    /// <summary>记下一条错误。由异常钩子调用，本身不再抛异常。</summary>
    public static void Record(string source, Exception exception)
    {
        lock (Gate)
        {
            Recent.Enqueue(new RecentError(DateTimeOffset.Now, source, exception.ToString()));
            while (Recent.Count > MaxRecent)
            {
                Recent.Dequeue();
            }
        }
    }

    /// <summary>
    /// 生成报告文本。current 为本次触发的异常；从菜单手动打开时为 null。
    /// 这里不写历史，记录由调用方负责，避免同一条异常被记两次。
    /// </summary>
    public static string BuildReport(Exception? current = null)
    {
        StringBuilder sb = new();
        sb.AppendLine(AppConstants.AppName + " 错误报告");
        sb.AppendLine($"版本：{AppConstants.ProgramVersion}");
        sb.AppendLine($"时间：{DateTimeOffset.Now.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture)}");
        sb.AppendLine($"系统：{RuntimeInformation.OSDescription} / {(Environment.Is64BitProcess ? "x64" : "x86")}");
        sb.AppendLine($".NET：{Environment.Version}");
        sb.AppendLine($"程序目录：{AppContext.BaseDirectory}");
        sb.AppendLine($"日志目录：{LogService.LogDirectory}");
        sb.AppendLine();
        sb.AppendLine("=== 本次错误 ===");
        sb.AppendLine(current?.ToString() ?? "（手动生成，无未处理异常）");
        sb.AppendLine();
        sb.AppendLine("=== 近期错误 ===");

        lock (Gate)
        {
            if (Recent.Count == 0)
            {
                sb.AppendLine("（无）");
            }
            else
            {
                foreach (RecentError item in Recent.Reverse())
                {
                    sb.AppendLine($"[{item.At:HH:mm:ss}] {item.Source}");
                    sb.AppendLine(item.Text);
                }
            }
        }

        sb.AppendLine();
        sb.AppendLine("=== 问题说明 ===");
        sb.AppendLine("（请简述出错前做了什么操作，方便定位问题）");
        return sb.ToString();
    }

    /// <summary>一条近期错误：发生时间、来源与完整异常文本。</summary>
    private readonly record struct RecentError(DateTimeOffset At, string Source, string Text);
}
