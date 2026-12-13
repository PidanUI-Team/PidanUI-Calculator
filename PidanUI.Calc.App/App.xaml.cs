using System.Windows;
using PidanUI.Calc.App.Services;

namespace PidanUI.Calc.App;

/// <summary>
/// Interaction logic for App.xaml
/// </summary>
public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        // 启动时淘汰超过保留期的日志与历史存档文件。
        int deleted = RetentionService.CleanExpired();
        LogService.Info($"应用启动，清理过期文件 {deleted} 个。");
    }

    protected override void OnExit(ExitEventArgs e)
    {
        LogService.Info("应用退出。");
        // 日志与历史都交给后台队列写盘，退出前等它写空，避免丢掉最后几条记录
        FileWriteQueue.Flush(TimeSpan.FromSeconds(2));
        base.OnExit(e);
    }
}
