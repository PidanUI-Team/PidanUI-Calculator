namespace PidanUI.Calculator.ViewModels;

/// <summary>历史记录的一个日期分组：可折叠标题为日期，展开内容为当天记录行。</summary>
internal sealed class HistoryGroupViewModel(string date, IReadOnlyList<string> lines)
{
    /// <summary>分组标题，形如 2026-12-18。</summary>
    public string Date { get; } = date;

    /// <summary>当天各条记录（已按 "时间  表达式  =  结果" 排好版）。</summary>
    public IReadOnlyList<string> Lines { get; } = lines;
}
