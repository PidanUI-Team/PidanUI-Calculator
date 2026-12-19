using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.Json;
using PidanUI.Calculator.Engine;

namespace PidanUI.Calculator.Services;

/// <summary>
/// 计算历史持久化：以 JSON Lines 形式按天存档到 Histories/yyyy-MM-dd.jsonl，
/// 每条历史一行，追加写入。只在引擎成功记入一条历史时调用一次。
/// IO 失败静默，不影响计算。
/// </summary>
internal static class HistoryStoreService
{
    private static readonly CultureInfo invariant = CultureInfo.InvariantCulture;
    private static readonly JsonSerializerOptions Options = new() { WriteIndented = false };

    /// <summary>历史存档目录绝对路径（exe 同目录下的 Histories）。</summary>
    public static string HistoryDirectory { get; } =
        Path.Combine(AppContext.BaseDirectory, AppConstants.HistoriesFolderName);

    /// <summary>把一条历史追加到当天的存档文件。</summary>
    public static void Append(HistoryEntry entry)
    {
        // 只取一次当前时间：文件名与 SavedAt 必须落在同一天
        DateTime now = DateTime.Now;
        string fileName = now.ToString("yyyy-MM-dd", invariant) + ".jsonl";
        string line = JsonSerializer.Serialize(
            new
            {
                entry.Timestamp,
                entry.Expression,
                entry.Result,
                SavedAt = now.ToString("HH:mm:ss", invariant)
            }, Options);

        // 写盘由后台队列完成，计算与触摸操作不会被磁盘 IO 拖慢
        FileWriteQueue.Enqueue(Path.Combine(HistoryDirectory, fileName), line + Environment.NewLine);
    }

    /// <summary>存档里的一条历史（字段名与 Append 写出的 JSON 一致，SavedAt 等冗余字段会被忽略）。</summary>
    internal sealed record ArchivedEntry(string Timestamp, string Expression, string Result);

    /// <summary>某一天的历史分组：日期（yyyy-MM-dd）+ 当天记录。</summary>
    internal sealed record DailyHistory(string Date, IReadOnlyList<ArchivedEntry> Entries);

    /// <summary>
    /// 读取全部历史存档，按日期倒序（最新一天在前）、天内按记录先后分组返回。
    /// 单条损坏的 JSON 行会被跳过；IO 失败时返回已读到的部分，不影响界面显示。
    /// </summary>
    public static IReadOnlyList<DailyHistory> LoadAll()
    {
        List<DailyHistory> groups = [];
        try
        {
            if (!Directory.Exists(HistoryDirectory))
            {
                return groups;
            }

            string[] files = Directory.GetFiles(HistoryDirectory, "*.jsonl");
            // 文件名形如 yyyy-MM-dd.jsonl，字典序倒序即日期倒序
            Array.Sort(files, (a, b) => string.CompareOrdinal(Path.GetFileName(b), Path.GetFileName(a)));

            foreach (string file in files)
            {
                List<ArchivedEntry> entries = [];
                foreach (string line in ReadLinesShared(file))
                {
                    if (string.IsNullOrWhiteSpace(line))
                    {
                        continue;
                    }
                    try
                    {
                        ArchivedEntry? entry = JsonSerializer.Deserialize<ArchivedEntry>(line, Options);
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

    /// <summary>在后台线程读取全部历史，界面线程只等结果（历史页不再同步读盘）。</summary>
    public static Task<IReadOnlyList<DailyHistory>> LoadAllAsync() => Task.Run(LoadAll);

    /// <summary>
    /// 以共享读方式逐行读一个存档：写队列此刻可能还开着同一个文件的写句柄，
    /// 独占读会直接 IOException。缓冲刷盘是按整行写入的，万一读到半行，
    /// JSON 解析会失败并被上面的 catch 跳过，不会污染当天其它记录。
    /// </summary>
    private static IEnumerable<string> ReadLinesShared(string path)
    {
        using FileStream stream = new(
            path,
            FileMode.Open,
            FileAccess.Read,
            FileShare.ReadWrite | FileShare.Delete,
            bufferSize: 4096,
            FileOptions.SequentialScan);
        using StreamReader reader = new(stream, Encoding.UTF8, detectEncodingFromByteOrderMarks: true);

        string? line;
        while ((line = reader.ReadLine()) is not null)
        {
            yield return line;
        }
    }

    /// <summary>存档目录里是否还有历史文件（关闭"记录历史"前判断要不要提示会一并删除）。</summary>
    public static bool HasArchives()
    {
        try
        {
            return Directory.Exists(HistoryDirectory)
                && Directory.GetFiles(HistoryDirectory, "*.jsonl").Length > 0;
        }
        catch
        {
            // 目录读不了就当作没有，不因为一次探测失败挡住设置保存
            return false;
        }
    }

    /// <summary>删除所有历史存档文件（供"清空历史"使用）。</summary>
    public static void ClearAll()
    {
        // 先等队列里没写完的历史落盘，否则刚算完的几条可能在删除之后又被追加进新文件
        FileWriteQueue.Drain(TimeSpan.FromMilliseconds(500));
        try
        {
            if (!Directory.Exists(HistoryDirectory))
            {
                return;
            }
            foreach (string file in Directory.GetFiles(HistoryDirectory, "*.jsonl"))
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
