using System.Windows;
using System.Windows.Input;
using PidanUI.Calculator.Services;
using PidanUI.Calculator.Settings;
using PidanUI.Calculator.ViewModels;
using PidanUI.Calculator.Engine;

namespace PidanUI.Calculator;

/// <summary>
/// 设置窗口。页面切换、选项读写、历史加载与保存都在 <see cref="SettingsViewModel"/>，
/// 这里只负责触摸/笔输入、关闭窗口（DialogResult）和一个纯输入过滤（条数输入框只吃数字）。
/// </summary>
public partial class SettingsWindow : Window
{
    private readonly SettingsViewModel _viewModel;

    /// <summary>
    /// 构造时传入当前设置副本与引擎。设置副本由调用方 Clone 传入，取消时不影响原对象。
    /// </summary>
    internal SettingsWindow(CalculatorEngine engine, AppSettings settings)
    {
        InitializeComponent();
        StylusInput.Enable(this);

        _viewModel = new SettingsViewModel(engine, settings, new WindowDialogService(this));
        _viewModel.CloseRequested += OnCloseRequested;
        DataContext = _viewModel;

        _viewModel.Initialize();
    }

    /// <summary>视图模型请求关闭：保存为 true、取消为 false，交给 DialogResult。</summary>
    private void OnCloseRequested(object? sender, bool saved) => DialogResult = saved;

    /// <summary>历史条数输入框只接受数字（范围在保存时钳制）。</summary>
    private void HistoryLimit_PreviewTextInput(object sender, TextCompositionEventArgs e)
    {
        foreach (char c in e.Text)
        {
            if (c < '0' || c > '9')
            {
                e.Handled = true;
                return;
            }
        }
    }
}
