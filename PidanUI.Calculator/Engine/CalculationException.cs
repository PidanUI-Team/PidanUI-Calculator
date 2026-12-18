namespace PidanUI.Calculator.Engine;

/// <summary>
/// 计算无法得出有效结果时由引擎抛出。引擎在抛出前已把自身状态整理好
/// （要么处于错误态、要么复位成初始状态），调用方负责把异常变成用户可见的反馈，
/// 例如记一条警告日志、刷新显示。
/// </summary>
/// <param name="message">用户可读的错误原因，与历史上 ErrorMessage 的文案一致。</param>
public sealed class CalculationException(string message) : Exception(message);
