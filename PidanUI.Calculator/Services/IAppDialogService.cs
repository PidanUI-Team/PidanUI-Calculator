using PidanUI.Calculator.Settings;
using PidanUI.Calculator.Engine;

namespace PidanUI.Calculator.Services;

/// <summary>
/// 视图模型需要的窗口级交互（打开设置、确认、提示）。
/// 视图模型不直接 new 窗口/消息框，由视图层实现本接口，这样 ViewModel 可以脱离窗口单独构造。
/// </summary>
internal interface IAppDialogService
{
    /// <summary>以模态方式打开设置窗口。返回 true 表示用户点了保存（<paramref name="draft"/> 已就地更新）。</summary>
    bool ShowSettings(CalculatorEngine engine, AppSettings draft);

    /// <summary>是/否确认，默认选中"否"。返回 true 表示用户点了"是"。</summary>
    bool Confirm(string message);

    /// <summary>一条警告提示。</summary>
    void ShowWarning(string message);

    /// <summary>打开错误报告窗口（帮助 → 错误报告）。</summary>
    void ShowErrorReport();

    /// <summary>用系统默认浏览器打开网址；打不开时给出提示。</summary>
    void OpenUrl(string url);
}
