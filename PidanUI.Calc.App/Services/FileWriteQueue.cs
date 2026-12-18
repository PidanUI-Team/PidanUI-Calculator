using System.Collections.Concurrent;
using System.Diagnostics.CodeAnalysis;
using System.IO;
using System.Text;
using System.Threading;

namespace PidanUI.Calc.App.Services;

/// <summary>
/// 后台文件追加队列。日志与历史存档的写盘都走这里，避免在 UI 线程做同步磁盘 IO：
/// 计算、切换模式等操作只负责入队，真正的建目录/打开/写入/关闭由单一线程按入队顺序完成。
/// 应用退出时调用 Flush 等待队列写空。
/// </summary>
internal static class FileWriteQueue
{
    /// <summary>
    /// 不带 BOM 的 UTF-8。用 Encoding.UTF8 时 AppendAllText 会在新建文件时写入 EF BB BF，
    /// 日志与历史存档开头就会多三个字节，用普通文本工具看是一个乱码字符。
    /// </summary>
    private static readonly Encoding Utf8NoBom = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);

    /// <summary>待写入的条目，无界队列；单线程消费保证同一天内的行序与调用顺序一致。</summary>
    private static readonly BlockingCollection<Entry> Pending = new();

    /// <summary>队列全部写空时置位，供 Drain 等待。</summary>
    private static readonly ManualResetEventSlim Idle = new(true);

    /// <summary>保护 outstanding 与 Idle 的配对，避免 Enqueue 与消费线程之间的竞态。</summary>
    private static readonly Lock Gate = new();

    /// <summary>已入队但尚未写完的条目数。</summary>
    private static int outstanding;

    /// <summary>消费线程，随进程存活，不占用前台。</summary>
    private static readonly Thread Worker = new(Consume)
    {
        IsBackground = true,
        Name = "PidanUI.FileWrite",
    };

    static FileWriteQueue()
    {
        Worker.Start();
    }

    /// <summary>入队一条待追加的文本；目标目录不存在时由消费线程创建。</summary>
    public static void Enqueue(string path, string text)
    {
        lock (Gate)
        {
            outstanding++;
            Idle.Reset();
        }

        if (!Pending.TryAdd(new Entry(path, text)))
        {
            // 队列已关闭（应用退出中），撤销计数
            Complete();
        }
    }

    /// <summary>等待队列写空但不关闭队列，用于"删除存档前确保已落盘"这类操作。返回是否在超时内写空。</summary>
    public static bool Drain(TimeSpan timeout) => Idle.Wait(timeout);

    /// <summary>停止接收新条目并等待写空；超过 timeout 后放弃剩余条目（进程即将退出）。</summary>
    public static void Flush(TimeSpan timeout)
    {
        Pending.CompleteAdding();
        Worker.Join(timeout);
    }

    [SuppressMessage("Design", "CA1031:Do not catch general exception types", Justification = "A single unwritable file must not abort the queue for all other files.")]
    private static void Consume()
    {
        foreach (Entry entry in Pending.GetConsumingEnumerable())
        {
            try
            {
                string? directory = Path.GetDirectoryName(entry.Path);
                if (!string.IsNullOrEmpty(directory))
                {
                    Directory.CreateDirectory(directory);
                }
                File.AppendAllText(entry.Path, entry.Text, Utf8NoBom);
            }
            catch
            {
                // 目录只读、文件被占用等：丢弃该条，继续处理后面的条目
            }

            Complete();
        }
    }

    /// <summary>完成一条：减计数，归零时置位 Idle。</summary>
    private static void Complete()
    {
        lock (Gate)
        {
            outstanding--;
            if (outstanding <= 0)
            {
                outstanding = 0;
                Idle.Set();
            }
        }
    }

    /// <summary>一条待追加的写入请求。</summary>
    private readonly record struct Entry(string Path, string Text);
}
