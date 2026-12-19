using System.Diagnostics.CodeAnalysis;
using System.IO;

namespace PidanUI.Calculator.Services;

/// <summary>
/// 日志与历史存档的保留期清理：删除最后写入时间超过两周的文件。
/// 以文件最后写入时间（UTC 与本地统一用本地时间比较）判断，优于解析文件名，
/// 即使文件被手工改名或复制也能正确淘汰。应用启动时调用一次。
/// </summary>
internal static class RetentionService
{
    /// <summary>清理日志与历史目录中超过保留期的文件，返回删除数量。</summary>
    public static int CleanExpired()
    {
        int deleted = 0;
        deleted += CleanDirectory(LogService.LogDirectory);
        deleted += CleanDirectory(HistoryStoreService.HistoryDirectory);
        return deleted;
    }

    [SuppressMessage("Design", "CA1031:Do not catch general exception types", Justification = "A locked/unreadable file must not abort cleanup of the remaining files.")]
    private static int CleanDirectory(string directory)
    {
        int deleted = 0;
        try
        {
            if (!Directory.Exists(directory))
            {
                return 0;
            }

            DateTime cutoff = DateTime.Now.AddDays(-AppConstants.RetentionDays);
            foreach (string path in Directory.EnumerateFiles(directory))
            {
                try
                {
                    if (File.GetLastWriteTime(path) < cutoff)
                    {
                        File.Delete(path);
                        deleted++;
                    }
                }
                catch
                {
                    // 单个文件删不掉（被占用等）跳过，不影响其余文件
                }
            }
        }
        catch
        {
            // 目录枚举失败静默
        }
        return deleted;
    }
}
