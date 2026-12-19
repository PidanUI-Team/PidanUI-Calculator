using System.Diagnostics;
using System.Windows;
using System.Windows.Threading;
using PidanUI.Calculator.Services;

namespace PidanUI.Calculator;

/// <summary>
/// 错误报告窗口：展示 ErrorReportService 生成的纯文本，支持一键复制与打开日志目录。
/// 非模态；显示后临时置顶 1.8 秒再取消，既不挡用户操作，也不会一出现就被主窗口盖住。
/// </summary>
public partial class ErrorReportWindow : Window
{
    private readonly DispatcherTimer _topmostTimer;

    public ErrorReportWindow()
    {
        InitializeComponent();
        _topmostTimer = new DispatcherTimer(TimeSpan.FromSeconds(1.8), DispatcherPriority.Normal, OnTopmostTick, Dispatcher);
        Closed += (_, _) => _topmostTimer.Stop();
    }

    /// <summary>填入报告文本（窗口可复用，每次崩溃都覆盖为新报告）。</summary>
    public void SetReport(string text) => ReportText.Text = text;

    /// <summary>短暂置顶，让报告窗口立刻出现在最前面。</summary>
    public void BeginTopmost()
    {
        Topmost = true;
        _topmostTimer.Stop();
        _topmostTimer.Start();
    }

    private void OnTopmostTick(object? sender, EventArgs e)
    {
        _topmostTimer.Stop();
        Topmost = false;
    }

    private void Copy_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            Clipboard.SetText(ReportText.Text);
            StatusText.Text = "已复制到剪贴板";
        }
        catch (Exception ex)
        {
            // 剪贴板可能被其它进程占用：不弹窗打断，只在状态栏说明
            LogService.Warn($"复制错误报告失败：{ex.Message}");
            StatusText.Text = "复制失败，请手动选择文本";
        }
    }

    private void OpenLogs_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            Process.Start(new ProcessStartInfo(LogService.LogDirectory) { UseShellExecute = true });
            StatusText.Text = "已打开日志目录";
        }
        catch (Exception ex)
        {
            LogService.Warn($"打开日志目录失败：{ex.Message}");
            StatusText.Text = "无法打开日志目录";
        }
    }

    private void Close_Click(object sender, RoutedEventArgs e) => Close();

    private void Close_Executed(object sender, RoutedEventArgs e) => Close();
}
