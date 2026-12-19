using System.Diagnostics;
using System.Windows;
using System.Windows.Threading;
using PidanUI.Calculator.Engine;
using PidanUI.Calculator.Services;

namespace PidanUI.Calculator;

/// <summary>
/// Interaction logic for App.xaml
/// </summary>
public partial class App : Application
{
    // ==== 错误弹窗节流 // 同一处代码在事件里反复抛异常时，弹窗不能每次都抢焦点
    /// <summary>两次弹窗之间的最小间隔。</summary>
    private static readonly TimeSpan ErrorPopupCooldown = TimeSpan.FromSeconds(3);

    /// <summary>超过这段时间没有新错误，就重新开始计数，避免一次累计到上限后永久不再提示。</summary>
    private static readonly TimeSpan ErrorPopupResetWindow = TimeSpan.FromMinutes(1);

    /// <summary>单个时间窗内最多弹几次。</summary>
    private const int MaxErrorPopups = 3;

    private DateTime _lastErrorPopupAt = DateTime.MinValue;
    private int _errorPopupCount;
    private ErrorReportWindow? _reportWindow;
    private bool _handlingFatal;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        // 钩子必须在建窗之前挂上，否则启动期间的异常会直接干掉进程、什么都不留
        RegisterExceptionHooks();

        // 焦点环只在键盘导航时出现：先把输入模态的记录挂到全局输入管线
        InputModality.Attach();

        // 启动时淘汰超过保留期的日志与历史存档文件。要遍历两个目录、逐个取时间戳，
        // 放在启动路径上会拖慢第一帧，交给线程池后台跑完写日志即可。
        _ = Task.Run(() =>
        {
            int deleted = RetentionService.CleanExpired();
            LogService.Info($"应用启动，清理过期文件 {deleted} 个。");
        });
    }

    protected override void OnExit(ExitEventArgs e)
    {
        LogService.Info($"应用退出，本次写入 {FileWriteQueue.WrittenCount} 条记录，丢弃 {FileWriteQueue.DroppedCount} 条。");
        // 写盘交给后台队列：退出时只给它一个很短的窗口把缓冲刷完，
        // 不再固定等 2 秒——队列空时这一步是毫秒级，积压太多则放弃剩余条目直接退出。
        FileWriteQueue.Shutdown(TimeSpan.FromMilliseconds(500));
        base.OnExit(e);
    }

    // ==== 全局异常兜底

    /// <summary>
    /// 三个入口各管一类异常：界面线程（Dispatcher）、应用域（其它线程）、任务调度器（未 await 的 Task）。
    /// 计算引擎用 <see cref="CalculationException"/> 表示"算不出结果"，属于正常业务流，
    /// 三个入口都先把它摘出去，避免除零、域外输入这类可恢复的输入问题被当成程序崩溃。
    /// </summary>
    private void RegisterExceptionHooks()
    {
        AppDomain.CurrentDomain.UnhandledException += (_, args) =>
        {
            // 走到这里进程即将终止，能做的只有留档：日志 + 报告历史，供下次启动后排查
            if (args.ExceptionObject is Exception exception)
            {
                if (IsCalculationError(exception))
                {
                    // 计算错误本应在命令层被接住；万一漏到这里，也不该留成崩溃档案
                    LogService.Warn($"未被接住的计算错误：{CalculationMessage(exception)}");
                    return;
                }

                LogService.Error("非界面线程未处理异常", exception);
                ErrorReportService.Record("非界面线程", exception);
            }
        };

        TaskScheduler.UnobservedTaskException += (_, args) =>
        {
            // async void 之外的漏网之鱼：记录后标记已观察，不让它升级成进程终止
            if (IsCalculationError(args.Exception))
            {
                LogService.Warn($"未被接住的计算错误：{CalculationMessage(args.Exception)}");
                args.SetObserved();
                return;
            }

            LogService.Error("未观察的任务异常", args.Exception);
            ErrorReportService.Record("任务", args.Exception.InnerException ?? args.Exception);
            args.SetObserved();
        };

        DispatcherUnhandledException += (_, args) => HandleDispatcherException(args);
    }

    /// <summary>异常链里是否含计算引擎抛出的"算不出结果"。聚合异常按扁平化后的内部异常判断。</summary>
    private static bool IsCalculationError(Exception exception) => exception switch
    {
        CalculationException => true,
        AggregateException aggregate => aggregate.Flatten().InnerExceptions.Any(IsCalculationError),
        _ => exception.InnerException is not null && IsCalculationError(exception.InnerException),
    };

    /// <summary>取出异常链里计算错误的原始文案，用于日志。</summary>
    private static string CalculationMessage(Exception exception) => exception switch
    {
        CalculationException calculation => calculation.Message,
        AggregateException aggregate
            when aggregate.Flatten().InnerExceptions.FirstOrDefault(IsCalculationError) is { } inner
            => CalculationMessage(inner),
        _ when exception.InnerException is not null && IsCalculationError(exception.InnerException)
            => CalculationMessage(exception.InnerException),
        _ => exception.Message,
    };

    /// <summary>
    /// 界面线程未处理异常：先留档，再按可否恢复分两路处理。
    /// 计算器没有跨按键的长事务，单次异常不至于留下半截状态，可以记录后继续跑；
    /// 内存耗尽、访问违例这类异常无法安全恢复，必须退出。
    /// </summary>
    private void HandleDispatcherException(DispatcherUnhandledExceptionEventArgs args)
    {
        // 计算引擎的错误是给用户看的业务反馈，正常路径上由命令层接住；
        // 万一漏到这里也不能进错误报告窗口——除零不算崩溃。
        if (IsCalculationError(args.Exception))
        {
            args.Handled = true;
            LogService.Warn($"未被接住的计算错误：{CalculationMessage(args.Exception)}");
            return;
        }

        LogService.Error("界面线程未处理异常", args.Exception);
        ErrorReportService.Record("界面线程", args.Exception);

        if (IsFatal(args.Exception))
        {
            args.Handled = true;
            HandleFatalException(args.Exception);
            return;
        }

        args.Handled = true;
        ShowErrorReport(args.Exception);
    }

    /// <summary>无法安全恢复的异常：既不能吞掉继续跑，也不该让进程凭空消失。</summary>
    private static bool IsFatal(Exception exception) => exception is
        OutOfMemoryException
        or AccessViolationException
        or InsufficientExecutionStackException
        or StackOverflowException
        or System.Runtime.InteropServices.SEHException
        or BadImageFormatException;

    /// <summary>
    /// 致命异常的唯一出口：问用户是否重启，再决定重启或退出。
    /// 处理过程中任何一步都可能再次抛异常，所以整体包在 try 里，失败直接退出。
    /// </summary>
    private void HandleFatalException(Exception exception)
    {
        // 处理致命异常时又抛致命异常：不再尝试任何交互，直接收尾
        if (_handlingFatal)
        {
            LogService.Error("处理致命异常过程中再次抛出异常，直接退出", exception);
            Shutdown(-1);
            return;
        }

        _handlingFatal = true;
        try
        {
            MessageBoxResult answer = MessageBox.Show(
                "程序遇到了无法安全恢复的错误，即将退出。\n\n是否立即重启程序？\n\n是：重启程序\n否：退出程序",
                AppConstants.AppName,
                MessageBoxButton.YesNo,
                MessageBoxImage.Error,
                MessageBoxResult.Yes);

            if (answer == MessageBoxResult.Yes)
            {
                RestartApplication();
                return;
            }

            Shutdown(-1);
        }
        catch (Exception handlerFailure)
        {
            LogService.Error("致命异常处理本身失败，直接退出", handlerFailure);
            Shutdown(-1);
        }
    }

    /// <summary>拉起一个新实例，然后关掉当前进程。</summary>
    private void RestartApplication()
    {
        try
        {
            string? exePath = Environment.ProcessPath;
            if (!string.IsNullOrEmpty(exePath))
            {
                Process.Start(new ProcessStartInfo(exePath) { UseShellExecute = true });
            }
        }
        catch (Exception ex)
        {
            LogService.Error("重启程序失败", ex);
        }

        Shutdown();
    }

    // ==== 错误报告窗口

    /// <summary>带节流地展示错误报告：非致命异常反复抛时不会每次都抢焦点。</summary>
    private void ShowErrorReport(Exception? exception)
    {
        DateTime now = DateTime.UtcNow;
        if (now - _lastErrorPopupAt >= ErrorPopupResetWindow)
        {
            _errorPopupCount = 0;
        }

        if (_errorPopupCount >= MaxErrorPopups || now - _lastErrorPopupAt < ErrorPopupCooldown)
        {
            return;
        }

        _lastErrorPopupAt = now;
        _errorPopupCount++;
        ShowReportWindow(exception);
    }

    /// <summary>由菜单手动打开（「帮助 → 错误报告」）：不受节流限制，也不代表发生了异常。</summary>
    internal void ShowManualReport() => ShowReportWindow(null);

    private void ShowReportWindow(Exception? exception)
    {
        try
        {
            string text = ErrorReportService.BuildReport(exception);

            // 复用同一个窗口：IsLoaded 在 Show() 完成前为 false，用它当条件会导致同一轮里重复 new
            if (_reportWindow is null)
            {
                ErrorReportWindow window = new();
                window.Closed += (_, _) =>
                {
                    if (ReferenceEquals(_reportWindow, window))
                    {
                        _reportWindow = null;
                    }
                };
                _reportWindow = window;
            }

            _reportWindow.SetReport(text);
            if (_reportWindow.IsVisible)
            {
                _reportWindow.Activate();
                _reportWindow.Focus();
            }
            else
            {
                _reportWindow.Show();
            }

            _reportWindow.BeginTopmost();
        }
        catch (Exception ex)
        {
            // 报告窗口本身失败时退化成系统消息框，至少让用户看到出了错
            LogService.Error("显示错误报告窗口失败", ex);
            MessageBox.Show(
                exception?.Message ?? "发生未知错误。",
                AppConstants.AppName,
                MessageBoxButton.OK,
                MessageBoxImage.Error);
        }
    }
}
