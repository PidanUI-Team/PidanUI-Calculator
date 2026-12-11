namespace PidanUI.Calc.App;

/// <summary>
/// 应用程序级常量：名称、窗口标题、配置文件名等集中于此，避免散落在 XAML 与代码中。
/// 需要改应用名时只改这一处，XAML 通过 x:Static 引用。
/// </summary>
public static class AppConstants
{
    /// <summary>应用名称，用于主窗口标题与系统提示框标题。</summary>
    public const string AppName = "PidanUI 计算器";

    /// <summary>设置窗口标题。</summary>
    public const string SettingsWindowTitle = "设置 - " + AppName;

    /// <summary>设置文件名，位于可执行文件同目录。</summary>
    public const string ConfigFileName = "config.json";
}
