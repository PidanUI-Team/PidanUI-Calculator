namespace PidanUI.Calculator;

/// <summary>
/// 应用程序级常量：名称、窗口标题、配置文件名等集中于此，避免散落在 XAML 与代码中。
/// 需要改应用名时只改这一处，XAML 通过 x:Static 引用。
/// </summary>
internal static class AppConstants
{
    /// <summary>应用名称，用于主窗口标题与系统提示框标题。</summary>
    public const string AppName = "PidanUI 计算器";

    /// <summary>程序版本号（取自程序集），错误报告里用它标明出错的构建。</summary>
    public static string ProgramVersion { get; } =
        typeof(AppConstants).Assembly.GetName().Version?.ToString() ?? "unknown";

    /// <summary>设置窗口标题。</summary>
    public const string SettingsWindowTitle = "设置 - " + AppName;

    /// <summary>项目源码仓库地址，关于页的「查看项目源代码」按钮用它。</summary>
    public const string RepositoryUrl = "https://github.com/PidanUI-Team/PidanUI-Calculator";

    /// <summary>
    /// 当前发布版本号（对应分支 feat/v1.0-rc1），关于页显示它。
    /// 与程序集版本分开：程序集版本由 csproj 决定（1.0.0.1），这里表示对外发布的版本。
    /// </summary>
    public const string ReleaseVersion = "1.0-rc1";

    /// <summary>设置文件名，位于可执行文件同目录。</summary>
    public const string ConfigFileName = "config.json";

    /// <summary>运行日志文件夹名，位于可执行文件同目录。</summary>
    public const string LogsFolderName = "Logs";

    /// <summary>计算历史存档文件夹名，位于可执行文件同目录。</summary>
    public const string HistoriesFolderName = "Histories";

    /// <summary>日志与历史文件的保留天数（两周），超过期限的文件在启动时删除。</summary>
    public const int RetentionDays = 14;
}
