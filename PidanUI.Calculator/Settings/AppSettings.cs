using PidanUI.Calculator.Engine;

namespace PidanUI.Calculator.Settings;

/// <summary>
/// 应用设置。所有字段都有可序列化的默认值，config.json 缺失或损坏时
/// 由 SettingsService 回退到 new AppSettings() 并重写文件。
/// </summary>
internal sealed class AppSettings
{
    // ==== 计算
    /// <summary>启动时保留的小数位，0..10。</summary>
    public int DecimalPlaces { get; set; } = 2;

    /// <summary>启动时的角度单位（Degree / Radian）。</summary>
    public AngleUnit AngleUnit { get; set; } = AngleUnit.Degree;

    /// <summary>启动时的面板：true 为输入值，false 为科学计算。</summary>
    public bool StartInInputMode { get; set; } = true;

    /// <summary>浮点结果显示策略。</summary>
    public PrecisionStrategy Precision { get; set; } = PrecisionStrategy.Rounded;

    // ==== 显示格式
    /// <summary>是否用千位分隔符显示大数（如 1,234.00）。</summary>
    public bool UseThousandsSeparator { get; set; }

    /// <summary>是否对超大/极小值自动使用科学计数法。</summary>
    public bool UseScientificNotation { get; set; }

    // ==== 历史
    /// <summary>是否记录运算历史。</summary>
    public bool HistoryEnabled { get; set; } = true;

    /// <summary>历史最大条数，1..500。</summary>
    public int HistoryLimit { get; set; } = 50;

    // ==== 窗口行为
    /// <summary>窗口是否置顶。</summary>
    public bool Topmost { get; set; }

    /// <summary>启动时居中显示；关闭时记住位置为 false 时此项生效。</summary>
    public bool StartCentered { get; set; } = true;

    /// <summary>是否记住窗口位置，覆盖 StartCentered。</summary>
    public bool RememberPosition { get; set; }

    /// <summary>记住的窗口左上角 X。</summary>
    public double WindowLeft { get; set; }

    /// <summary>记住的窗口左上角 Y。</summary>
    public double WindowTop { get; set; }

    /// <summary>
    /// 创建一份独立副本，供设置窗口编辑；取消时丢弃副本即可，不污染运行中的设置。
    /// </summary>
    public AppSettings Clone() => (AppSettings)MemberwiseClone();
}
