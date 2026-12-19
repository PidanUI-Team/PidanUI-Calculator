using System.Windows.Input;
using PidanUI.Calculator.Services;

namespace PidanUI.Calculator.Mvvm;

/// <summary>
/// 异步命令：用于保存设置、清空历史这类要做磁盘 IO 的操作。
/// 执行期间自动禁用自身（避免连点重入），异常在这里兜底记录——async void 没有调用方能接住异常。
/// </summary>
internal sealed class AsyncRelayCommand(Func<Task> execute, Func<bool>? canExecute = null) : ICommand
{
    private bool _running;

    public event EventHandler? CanExecuteChanged;

    public bool CanExecute(object? parameter) => !_running && (canExecute?.Invoke() ?? true);

    public async void Execute(object? parameter)
    {
        if (_running)
        {
            return;
        }

        _running = true;
        RaiseCanExecuteChanged();
        try
        {
            await execute();
        }
        catch (Exception ex)
        {
            LogService.Error("异步命令执行失败", ex);
        }
        finally
        {
            _running = false;
            RaiseCanExecuteChanged();
        }
    }

    private void RaiseCanExecuteChanged() => CanExecuteChanged?.Invoke(this, EventArgs.Empty);
}
