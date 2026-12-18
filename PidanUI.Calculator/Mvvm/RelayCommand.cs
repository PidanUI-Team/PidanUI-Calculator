using System.Windows.Input;

namespace PidanUI.Calculator.Mvvm;

/// <summary>
/// 无参数命令：把一个方法包装成 ICommand，供按钮、菜单、快捷键绑定。
/// </summary>
internal sealed class RelayCommand(Action execute, Func<bool>? canExecute = null) : ICommand
{
    public event EventHandler? CanExecuteChanged;

    public bool CanExecute(object? parameter) => canExecute?.Invoke() ?? true;

    public void Execute(object? parameter) => execute();

    /// <summary>让绑定的控件重新询问 CanExecute。</summary>
    public void RaiseCanExecuteChanged() => CanExecuteChanged?.Invoke(this, EventArgs.Empty);
}

/// <summary>
/// 带参数命令：参数来自 XAML 的 CommandParameter（通常是字符串，如数字键的 "7"、运算符的 "×"）。
/// </summary>
internal sealed class RelayCommand<T>(Action<T?> execute, Func<T?, bool>? canExecute = null) : ICommand
{
    public event EventHandler? CanExecuteChanged;

    public bool CanExecute(object? parameter) => canExecute?.Invoke(Convert(parameter)) ?? true;

    public void Execute(object? parameter) => execute(Convert(parameter));

    public void RaiseCanExecuteChanged() => CanExecuteChanged?.Invoke(this, EventArgs.Empty);

    /// <summary>CommandParameter 是 object，这里统一转成 T（类型不符时给 null，由命令自己忽略）。</summary>
    private static T? Convert(object? parameter) => parameter is T value ? value : default;
}
