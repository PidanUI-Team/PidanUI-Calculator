using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.Json;
using PidanUI.Calc.Core;

namespace PidanUI.Calc.App.Services;

/// <summary>
/// 计算历史持久化：以 JSON Lines 形式按天存档到 Histories/yyyy-MM-dd.jsonl，
/// 每条历史一行，追加写入。只在引擎成功记入一条历史时调用一次。
/// IO 失败静默，不影响计算。
/// </summary>
internal static class HistoryStoreService
{
    private static readonly object Sync = new();
    private static readonly CultureInfo invariant = CultureInfo.InvariantCulture;
    private static readonly JsonSerializerOptions Options = new() { WriteIndented = false };

    /// <summary>历史存档目录绝对路径（exe 同目录下的 Histories）。</summary>
    public static string HistoryDirectory { get; } =
        Path.Combine(AppContext.BaseDirectory, AppConstants.HistoriesFolderName);

    /// <summary>把一条历史追加到当天的存档文件。</summary>
    [SuppressMessage("Design", "CA1031:Do not catch general exception types", Justification = "History archival must never disrupt calculator operation.")]
    public static void Append(HistoryEntry entry)
    {
        try
        {
            lock (Sync)
            {
                Directory.CreateDirectory(HistoryDirectory);
                var fileName = DateTime.Now.ToString("yyyy-MM-dd", invariant) + ".jsonl";
                var path = Path.Combine(HistoryDirectory, fileName);
                var line = JsonSerializer.Serialize(
                    new
                    {
                        entry.Timestamp,
                        entry.Expression,
                        entry.Result,
                        SavedAt = DateTime.Now.ToString("HH:mm:ss", invariant)
                    }, Options);
                File.AppendAllText(path, line + Environment.NewLine, Encoding.UTF8);
            }
        }
        catch
        {
            // 历史落盘失败不影响计算运行
        }
    }
}
