using System.ComponentModel;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using PidanUI.Calculator.Services;
using PidanUI.Calculator.ViewModels;

namespace PidanUI.Calculator;

/// <summary>
/// 计算器主窗口。界面状态与按键逻辑都在 <see cref="MainViewModel"/>，
/// 这里只保留必须由窗口本身处理的部分：触摸/笔输入、最小化按钮、键盘转发、窗口位置记忆与退出。
/// </summary>
public partial class MainWindow : Window
{
    private readonly MainViewModel _viewModel;

    public MainWindow()
    {
        InitializeComponent();
        StylusInput.Enable(this);

        _viewModel = new MainViewModel(new WindowDialogService(this));
        _viewModel.SettingsApplied += OnSettingsApplied;
        _viewModel.ExitRequested += (_, _) => Close();
        DataContext = _viewModel;

        _viewModel.Initialize();
        ApplyWindowPlacement();
    }

    private MainViewModel ViewModel => _viewModel;

    /// <summary>设置保存后同步窗口级属性（置顶）；模式与引擎已在设置窗口内应用。</summary>
    private void OnSettingsApplied(object? sender, EventArgs e) => Topmost = ViewModel.Settings.Topmost;

    // ==== 窗口句柄初始化后启用最小化按钮（保留 NoResize 的不可缩放行为）

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        nint hwnd = new WindowInteropHelper(this).Handle;
        NativeMethods.EnableMinimizeButton(hwnd);
    }

    // ==== 键盘：映射集中在 ViewModel，这里只做一次转发

    // WPF 框架回调，e 由框架保证非 null（CA1062 不适用）。
    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);

        bool shiftPressed = Keyboard.IsKeyDown(Key.LeftShift) || Keyboard.IsKeyDown(Key.RightShift);
        if (ViewModel.HandleKey(e.Key, shiftPressed))
        {
            e.Handled = true;
        }
    }

    // ==== 启动位置与关闭时记忆位置

    /// <summary>置顶与启动位置：记住位置优先，其次居中；上次所在显示器可能已断开，落在屏幕外时回退居中。</summary>
    private void ApplyWindowPlacement()
    {
        Topmost = ViewModel.Settings.Topmost;

        if (ViewModel.Settings.RememberPosition)
        {
            WindowStartupLocation = WindowStartupLocation.Manual;
            Left = ViewModel.Settings.WindowLeft;
            Top = ViewModel.Settings.WindowTop;
            if (!IsOnAnyScreen(Left, Top))
            {
                WindowStartupLocation = WindowStartupLocation.CenterScreen;
            }
        }
        else if (ViewModel.Settings.StartCentered)
        {
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
        }
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        // 只记"用户看得见的位置"：窗口最小化时 Left/Top 会变成 -32000 之类的哨兵值，
        // 直接存下来会让下次启动把窗口放到屏幕外。最小化退出时保留上一次记住的位置。
        if (WindowState == WindowState.Normal && IsOnAnyScreen(Left, Top))
        {
            ViewModel.SaveWindowPosition(Left, Top);
        }

        base.OnClosing(e);
    }

    /// <summary>判断窗口左上角是否落在虚拟屏幕范围内（留 40px 余量，保证标题栏能被抓取）。</summary>
    private static bool IsOnAnyScreen(double left, double top)
    {
        const double margin = 40;
        return left >= SystemParameters.VirtualScreenLeft
            && left < SystemParameters.VirtualScreenLeft + SystemParameters.VirtualScreenWidth - margin
            && top >= SystemParameters.VirtualScreenTop
            && top < SystemParameters.VirtualScreenTop + SystemParameters.VirtualScreenHeight - margin;
    }
}
