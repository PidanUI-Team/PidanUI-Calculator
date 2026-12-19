namespace PidanUI.Calculator;

/// <summary>
/// 「关于」页的全部文案与条目，集中在这一处，界面只做绑定。
/// 改版本说明、重构覆盖点或工程信息时只动这个文件，XAML 不用跟着改；
/// 应用名、发布版本、程序集版本与仓库地址仍取自 <see cref="AppConstants"/>，避免两处各写一份。
/// </summary>
internal static class AboutSection
{
    /// <summary>页面标题。</summary>
    public const string Heading = "关于";

    /// <summary>标题行：应用名 + 对外发布版本，如“PidanUI 计算器 1.0-rc1”。</summary>
    public static string Title => $"{AppConstants.AppName} {AppConstants.ReleaseVersion}";

    /// <summary>第二行：程序集版本，和发布版本分开标，方便对着反馈定位构建。</summary>
    public static string VersionDetail => $"程序集版本 {AppConstants.ProgramVersion}";

    /// <summary>简介段：说明这个项目是原 EggyUI 计算器的重构版，以及重构的基本思路。</summary>
    public const string Intro =
        "本项目是 BSOD-MEMZ 的 EggyUI 计算器（易语言版）彻底重构而来：不是把原版逐句翻译成另一种语言，" +
        "而是把原本散落在全局变量和界面事件里的计算逻辑，重写成一份不依赖界面、可独立验证的引擎，" +
        "再按 PidanUI 的工程规范重建界面、设置、日志与历史存档。";

    /// <summary>「重构覆盖」小节标题。</summary>
    public const string CoverageHeading = "重构覆盖";

    /// <summary>「重构覆盖」条目：原版最要命的几件事各自被怎么换掉的，一条一句。</summary>
    public static IReadOnlyList<string> Coverage { get; } =
    [
        "计算状态机：六个全局变量收敛成引擎实例，不再有一个 temp 兼职累加器、暂存与阶乘循环；错误态只有一处定义",
        "计算正确性：连续运算与混合运算按左结合结算，历史里的表达式与结果自洽",
        "精度：四舍五入与完整精度两种策略，显示值与参与运算的真实值分离",
        "交互与存档：按键命中区覆盖整个键面（原版图片框 + 透明标签两层留下边缘盲区），按下态跟随真实按住过程，支持多指触摸；历史按天存档并可回看",
    ];

    /// <summary>「工程信息」小节标题。</summary>
    public const string FactsHeading = "工程信息";

    /// <summary>工程信息：技术栈、引擎位置、架构、落盘位置、许可、仓库，一行一条。</summary>
    public static IReadOnlyList<string> Facts { get; } =
    [
        "技术栈：.NET 10 + C# + WPF（x64，框架依赖发布，程序配置不写注册表）",
        "计算引擎：PidanUI.Calculator.Engine，无界面依赖的状态机，界面只做按键映射",
        "界面结构：MVVM，按键与菜单统一走命令绑定，代码后置只留键盘转发与窗口行为",
        "数据落盘：config.json 保存设置，Logs 与 Histories 按天记录，均在 exe 同目录",
        "许可：GNU General Public License v3.0（见 LICENSE，禁止商业用途）",
        "仓库：PidanUI-Team/PidanUI-Calculator",
    ];

    /// <summary>源码入口按钮文本，地址取 <see cref="AppConstants.RepositoryUrl"/>。</summary>
    public const string RepositoryButtonText = "查看项目源代码";

    /// <summary>页脚：原作者与分发许可，避免只在上面的条目里提一次。</summary>
    public const string Footer =
        "原始 EggyUI 计算器由 BSOD-MEMZ 创作；本重构版沿用其视觉设计思路，代码为独立重写，按 GPL v3 分发。";
}
