using System.Diagnostics;
using System.Windows;
using PidanUI.Calculator.Settings;
using PidanUI.Calculator.Engine;

namespace PidanUI.Calculator.Services;

/// <summary>
/// <see cref="IAppDialogService"/> 的窗口实现：所有对话框都以主窗口为 Owner，
/// 保证模态对话框居中于主窗口、不出现在任务栏。
/// </summary>
internal sealed class WindowDialogService(Window owner) : IAppDialogService
{
    public bool ShowSettings(CalculatorEngine engine, AppSettings draft)
    {
        SettingsWindow window = new(engine, draft)
        {
            Owner = owner,
        };
        return window.ShowDialog() == true;
    }

    public bool Confirm(string message) =>
        MessageBox.Show(
            owner,
            message,
            AppConstants.AppName,
            MessageBoxButton.YesNo,
            MessageBoxImage.Warning,
            MessageBoxResult.No) == MessageBoxResult.Yes;

    public void ShowWarning(string message) =>
        MessageBox.Show(owner, message, AppConstants.AppName, MessageBoxButton.OK, MessageBoxImage.Warning);

    public void ShowErrorReport()
    {
        if (Application.Current is App app)
        {
            app.ShowManualReport();
        }
    }

    public void OpenUrl(string url)
    {
        try
        {
            // UseShellExecute 交给系统决定用哪个浏览器，不依赖具体浏览器路径。
            Process.Start(new ProcessStartInfo(url) { UseShellExecute = true })?.Dispose();
        }
        catch (Exception ex)
        {
            LogService.Warn($"打开链接失败（{url}）：{ex.Message}");
            MessageBox.Show(
                owner,
                "无法打开浏览器，请手动访问：\n" + url,
                AppConstants.AppName,
                MessageBoxButton.OK,
                MessageBoxImage.Warning);
        }
    }
}
