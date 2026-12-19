using System.IO;
using System.Text;
using System.Threading.Channels;

namespace PidanUI.Calculator.Services;

/// <summary>
/// 后台文件追加队列。日志与历史存档的写盘都走这里，UI 线程只负责入队，
/// 真正的建目录 / 打开 / 写入 / 刷新由单一后台线程完成。
/// 队列有界（<see cref="Capacity"/> 条），满了直接丢弃并计数，绝不把调用方（含 UI 线程）堵在磁盘上。
/// </summary>
internal static class FileWriteQueue
{
    /// <summary>队列容量。单条日志百字节量级，4096 条约为数百 KB，足够吸收任何短时爆发。</summary>
    public const int Capacity = 4096;

    /// <summary>一次批量取多少条：同一批写同一个文件只开一次句柄、只刷一次缓冲。</summary>
    private const int MaxBatch = 256;

    /// <summary>文件空闲多久后关闭句柄，避免长期占着不再写入的文件。</summary>
    private static readonly TimeSpan IdleCloseDelay = TimeSpan.FromSeconds(30);

    /// <summary>
    /// 不带 BOM 的 UTF-8。用 Encoding.UTF8 时新建文件会被写入 EF BB BF，
    /// 日志与历史存档开头就会多三个字节，用普通文本工具看是一个乱码字符。
    /// </summary>
    private static readonly Encoding Utf8NoBom = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);

    /// <summary>
    /// 有界通道，单消费者。FullMode 用 Wait 是为了让 TryWrite 在满时立刻返回 false（而不是阻塞调用方），
    /// 丢弃由 <see cref="Enqueue"/> 自己计数处理。
    /// </summary>
    private static readonly Channel<Entry> Pending = Channel.CreateBounded<Entry>(new BoundedChannelOptions(Capacity)
    {
        SingleReader = true,
        SingleWriter = false,
        FullMode = BoundedChannelFullMode.Wait,
        AllowSynchronousContinuations = false,
    });

    /// <summary>按路径缓存已打开的文件，写一条不需要重新开关文件。</summary>
    private static readonly Dictionary<string, OpenFile> Files = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>保护 <see cref="Files"/>；与入队计数分开，避免 UI 入队等刷盘。</summary>
    private static readonly Lock FilesGate = new();

    /// <summary>保护 <see cref="outstanding"/> 与 <see cref="Idle"/> 的配对。</summary>
    private static readonly Lock CountGate = new();

    /// <summary>已入队但还没落盘的条目数，归零时置位 <see cref="Idle"/>。</summary>
    private static int outstanding;

    /// <summary>队列满被丢弃的条目数。</summary>
    private static int dropped;

    /// <summary>累计成功写入的条目数，供退出日志与诊断使用。</summary>
    private static long written;

    /// <summary>队列全部写空时置位，供 Drain 等待。</summary>
    private static readonly ManualResetEventSlim Idle = new(true);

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

    /// <summary>累计写入条数。</summary>
    public static long WrittenCount => Interlocked.Read(ref written);

    /// <summary>因队列满被丢弃的条数。</summary>
    public static int DroppedCount => Volatile.Read(ref dropped);

    /// <summary>
    /// 入队一条待追加的文本；目标目录不存在时由消费线程创建。
    /// 返回 false 表示队列已关闭或已满：本次内容没进队列，调用方可以据此记一条诊断。
    /// </summary>
    public static bool Enqueue(string path, string text)
    {
        lock (CountGate)
        {
            outstanding++;
            Idle.Reset();
        }

        if (Pending.Writer.TryWrite(new Entry(path, text)))
        {
            return true;
        }

        // 队列已满或已关闭：不阻塞调用方，计数后丢弃
        Interlocked.Increment(ref dropped);
        Complete(1);
        return false;
    }

    /// <summary>等待队列写空但不关闭队列，用于"删除存档前确保已落盘"这类操作。返回是否在超时内写空。</summary>
    public static bool Drain(TimeSpan timeout) => Idle.Wait(timeout);

    /// <summary>在后台等待队列写空，不占用调用方线程。</summary>
    public static Task<bool> DrainAsync(TimeSpan timeout) => Task.Run(() => Drain(timeout));

    /// <summary>
    /// 停止接收新条目并等待写空；超过 timeout 就带着未写的缓冲直接收尾（进程即将退出，不再等磁盘）。
    /// </summary>
    public static void Shutdown(TimeSpan timeout)
    {
        Pending.Writer.TryComplete();
        if (!Worker.Join(timeout))
        {
            // 消费线程还卡在某次写盘上：本次由收尾方把已进缓冲的内容刷出去
            FlushAndCloseAll();
            MarkIdle();
        }
    }

    // ==== 消费线程

    /// <summary>批量取条目 → 写入各自的常开句柄 → 统一刷新；空闲文件顺手关掉。</summary>
    private static void Consume()
    {
        Entry[] batch = new Entry[MaxBatch];
        try
        {
            while (WaitForData())
            {
                int count = 0;
                while (count < MaxBatch && Pending.Reader.TryRead(out Entry entry))
                {
                    batch[count++] = entry;
                }

                if (count > 0)
                {
                    Append(batch, count);
                    FlushBuffers(closeIdle: true);
                    Complete(count);
                }
                else
                {
                    // 只有完成信号没有数据：把可能残留的缓冲刷掉
                    FlushBuffers(closeIdle: true);
                }
            }
        }
        finally
        {
            // 关闭信号之后可能还有已入队的条目，尽量写完再关句柄
            while (Pending.Reader.TryRead(out Entry entry))
            {
                Append([entry], 1);
            }

            FlushAndCloseAll();
            MarkIdle();
        }
    }

    /// <summary>阻塞等待下一条；通道关闭时返回 false。</summary>
    private static bool WaitForData()
    {
        try
        {
            return Pending.Reader.WaitToReadAsync().AsTask().GetAwaiter().GetResult();
        }
        catch
        {
            return false;
        }
    }

    /// <summary>把一批条目写进各自的文件；单条失败只丢这一条，不影响同批其它文件。</summary>
    private static void Append(Entry[] batch, int count)
    {
        for (int i = 0; i < count; i++)
        {
            Entry entry = batch[i];
            try
            {
                OpenFile file = GetOrOpen(entry.Path);
                file.Writer.Write(entry.Text);
                file.LastWriteUtc = DateTime.UtcNow;
                Interlocked.Increment(ref written);
            }
            catch
            {
                // 目录只读、磁盘满、文件被独占等：丢掉这一条，继续处理后面的条目
                Close(entry.Path);
            }
        }
    }

    /// <summary>取已打开的文件，没有就建目录、开句柄。句柄共享读，历史页可以同时读同一个文件。</summary>
    private static OpenFile GetOrOpen(string path)
    {
        lock (FilesGate)
        {
            if (Files.TryGetValue(path, out OpenFile? existing))
            {
                return existing;
            }

            string? directory = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(directory))
            {
                Directory.CreateDirectory(directory);
            }

            // FileShare.Read：别的读者能同时打开同一文件（#24 写读争抢的根因是独占句柄）
            FileStream stream = new(
                path,
                FileMode.Append,
                FileAccess.Write,
                FileShare.Read,
                bufferSize: 4096,
                FileOptions.SequentialScan);
            OpenFile opened = new(stream, new StreamWriter(stream, Utf8NoBom, 4096));
            Files[path] = opened;
            return opened;
        }
    }

    /// <summary>把缓冲刷到磁盘；closeIdle 时顺手关掉长时间没写的文件。</summary>
    private static void FlushBuffers(bool closeIdle)
    {
        lock (FilesGate)
        {
            if (Files.Count == 0)
            {
                return;
            }

            DateTime now = DateTime.UtcNow;
            List<string>? idle = null;
            foreach ((string path, OpenFile file) in Files)
            {
                try
                {
                    file.Writer.Flush();
                }
                catch
                {
                    // 刷新失败：关掉句柄，下次写入重新打开
                    (idle ??= []).Add(path);
                    continue;
                }

                if (closeIdle && now - file.LastWriteUtc >= IdleCloseDelay)
                {
                    (idle ??= []).Add(path);
                }
            }

            if (idle is null)
            {
                return;
            }

            foreach (string path in idle)
            {
                CloseLocked(path);
            }
        }
    }

    /// <summary>刷新并关闭全部句柄（退出 / 兜底用）。</summary>
    private static void FlushAndCloseAll()
    {
        lock (FilesGate)
        {
            foreach (OpenFile file in Files.Values)
            {
                try
                {
                    file.Writer.Flush();
                }
                catch
                {
                    // 关闭阶段刷不动也没别的办法，直接丢句柄
                }

                file.Dispose();
            }

            Files.Clear();
        }
    }

    /// <summary>关掉某个文件的句柄（需要自己持有 <see cref="FilesGate"/>）。</summary>
    private static void CloseLocked(string path)
    {
        if (Files.Remove(path, out OpenFile? file))
        {
            file.Dispose();
        }
    }

    /// <summary>关掉某个文件的句柄。</summary>
    private static void Close(string path)
    {
        lock (FilesGate)
        {
            CloseLocked(path);
        }
    }

    /// <summary>完成 count 条：减计数，归零时置位 Idle。</summary>
    private static void Complete(int count)
    {
        lock (CountGate)
        {
            outstanding -= count;
            if (outstanding <= 0)
            {
                outstanding = 0;
                Idle.Set();
            }
        }
    }

    /// <summary>把计数归零并置位 Idle（线程收尾用）。</summary>
    private static void MarkIdle()
    {
        lock (CountGate)
        {
            outstanding = 0;
            Idle.Set();
        }
    }

    /// <summary>一条待追加的写入请求。</summary>
    private readonly record struct Entry(string Path, string Text);

    /// <summary>一个已打开的追加文件：句柄 + 文本写入器 + 最后写入时间。</summary>
    private sealed class OpenFile(FileStream stream, StreamWriter writer) : IDisposable
    {
        public FileStream Stream { get; } = stream;

        public StreamWriter Writer { get; } = writer;

        public DateTime LastWriteUtc { get; set; } = DateTime.UtcNow;

        public void Dispose()
        {
            try
            {
                Writer.Dispose();
            }
            catch
            {
                // 关闭时的异常没有补救手段
            }

            try
            {
                Stream.Dispose();
            }
            catch
            {
                // Writer 通常已经关掉底层流，这里只兜底
            }
        }
    }
}
