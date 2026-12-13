using System.Collections.Generic;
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

    /// <summary>存档里的一条历史（字段名与 Append 写出的 JSON 一致，SavedAt 等冗余字段会被忽略）。</summary>
    [SuppressMessage("Performance", "CA1812:Internal class that is apparently never instantiated", Justification = "Instantiated by System.Text.Json during deserialization.")]
    internal sealed record ArchivedEntry(string Timestamp, string Expression, string Result);

    /// <summary>某一天的历史分组：日期（yyyy-MM-dd）+ 当天记录。</summary>
    internal sealed record DailyHistory(string Date, IReadOnlyList<ArchivedEntry> Entries);

    /// <summary>
    /// 读取全部历史存档，按日期倒序（最新一天在前）、天内按记录先后分组返回。
    /// 单条损坏的 JSON 行会被跳过；IO 失败时返回已读到的部分，不影响界面显示。
    /// </summary>
    [SuppressMessage("Design", "CA1031:Do not catch general exception types", Justification = "Reading archival files must never disrupt the settings UI.")]
    public static IReadOnlyList<DailyHistory> LoadAll()
    {
        var groups = new List<DailyHistory>();
        try
        {
            if (!Directory.Exists(HistoryDirectory))
            {
                return groups;
            }

            var files = Directory.GetFiles(HistoryDirectory, "*.jsonl");
            // 文件名形如 yyyy-MM-dd.jsonl，字典序倒序即日期倒序
            Array.Sort(files, (a, b) => string.CompareOrdinal(Path.GetFileName(b), Path.GetFileName(a)));

            foreach (var file in files)
            {
                var entries = new List<ArchivedEntry>();
                foreach (var line in File.ReadLines(file))
                {
                    if (string.IsNullOrWhiteSpace(line))
                    {
                        continue;
                    }
                    try
                    {
                        var entry = JsonSerializer.Deserialize<ArchivedEntry>(line, Options);
                        if (entry is not null)
                        {
                            entries.Add(entry);
                        }
                    }
                    catch (JsonException)
                    {
                        // 跳过损坏的单行，不影响当天其余记录
                    }
                }

                if (entries.Count > 0)
                {
                    groups.Add(new DailyHistory(Path.GetFileNameWithoutExtension(file), entries));
                }
            }
        }
        catch
        {
            // 读取失败返回已读到的部分，不打断设置界面
        }
        return groups;
    }

    /// <summary>删除所有历史存档文件（供"清空历史"使用）。</summary>
    [SuppressMessage("Design", "CA1031:Do not catch general exception types", Justification = "History archival must never disrupt calculator operation.")]
    public static void ClearAll()
    {
        try
        {
            if (!Directory.Exists(HistoryDirectory))
            {
                return;
            }
            foreach (var file in Directory.GetFiles(HistoryDirectory, "*.jsonl"))
            {
                File.Delete(file);
            }
        }
        catch
        {
            // 清空存档失败不影响计算运行
        }
    }
}
