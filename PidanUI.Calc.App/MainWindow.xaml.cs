using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using PidanUI.Calc.App.Services;
using PidanUI.Calc.App.Settings;
using PidanUI.Calc.Core;

namespace PidanUI.Calc.App;

/// <summary>
/// 计算器界面。所有计算委托给 F# 引擎，本类只做按键映射、显示同步、
/// 设置应用与窗口行为（置顶 / 位置记忆）。
/// </summary>
public partial class MainWindow : Window
{
    // ==== 字段

    private readonly CalculatorEngine _engine = new();
    private AngleUnit _angleUnit = AngleUnit.Degree;
    private AppSettings _settings = new();

    // ==== 编辑命令：菜单项与键盘快捷键共用同一执行入口（来自 System.Windows.Input）
    public static readonly RoutedUICommand ClearCommand = new("清除", "ClearCommand", typeof(MainWindow));
    public static readonly RoutedUICommand BackspaceCommand = new("退格", "BackspaceCommand", typeof(MainWindow));

    // 设计画布高度与底行位置：两模式都用同一套 55 行距的网格，底行紧跟最后一个内容行，
    // 因此科学模式下底行上移、画布随之收缩，不会像原来那样把 C / Bksp / = 裁在画布外。
    private const double InputDesignHeight = 370;
    private const double ScientificDesignHeight = 310;
    private const double InputActionRowTop = 310;
    private const double ScientificActionRowTop = 255;

    // 侧栏图标：奇数=常态，偶数=选中态（与原资源 1/2、3/4 对应）
    private const string InputIdleIcon = "pack://application:,,,/Assets/1.png";
    private const string InputActiveIcon = "pack://application:,,,/Assets/2.png";
    private const string ScientificIdleIcon = "pack://application:,,,/Assets/3.png";
    private const string ScientificActiveIcon = "pack://application:,,,/Assets/4.png";

    public MainWindow()
    {
        InitializeComponent();
        StylusInput.Enable(this);

        // 引擎每记入一条历史，存档到 Histories；写入失败由服务内部静默处理。
        // F# 事件以 IObservable 暴露，用 Subscribe 订阅（引擎与窗口同生命周期，无需退订）。
        _engine.HistoryEntryAdded.Subscribe(new Observer<HistoryEntry>(entry =>
        {
            HistoryStoreService.Append(entry);
            LogService.Info($"计算历史：{entry.Expression} = {entry.Result}");
        }));
        _engine.ErrorRaised.Subscribe(new Observer<string>(message => LogService.Warn($"计算错误：{message}")));

        // 启动时加载设置；若 config.json 损坏被自动重置，给出一次性提示。
        _settings = SettingsService.Load(out bool damaged);
        if (damaged)
        {
            LogService.Warn("config.json 损坏，已自动重置为默认设置。");
        }
        ApplySettingsToEngine();

        SetMode(_settings.StartInInputMode);
        ApplyWindowBehavior(startup: true);
        SyncDisplay();

        if (damaged)
        {
            MessageBox.Show(
                "配置文件已损坏，已自动重置为默认设置。\n设置已写入 " + SettingsService.ConfigPath,
                AppConstants.AppName,
                MessageBoxButton.OK,
                MessageBoxImage.Warning);
        }
    }

    // ==== 设置应用

    /// <summary>把设置中的计算相关项应用到引擎。</summary>
    private void ApplySettingsToEngine()
    {
        _engine.SetDecimalPlaces(_settings.DecimalPlaces);
        _engine.SetAngleUnit(_settings.AngleUnit);
        _engine.SetDisplayOptions(
            _settings.UseThousandsSeparator,
            _settings.UseScientificNotation,
            _settings.Precision);
        _engine.SetHistoryLimit(_settings.HistoryLimit);
        _engine.SetHistoryEnabled(_settings.HistoryEnabled);
    }

    /// <summary>应用窗口行为：置顶、启动居中或恢复记忆位置。</summary>
    private void ApplyWindowBehavior(bool startup)
    {
        Topmost = _settings.Topmost;
        if (!startup)
        {
            return;
        }

        if (_settings.RememberPosition)
        {
            WindowStartupLocation = WindowStartupLocation.Manual;
            Left = _settings.WindowLeft;
            Top = _settings.WindowTop;
            // 上次所在的显示器可能已经断开，坐标落在所有屏幕之外时回退到居中，避免窗口"消失"
            if (!IsOnAnyScreen(_settings.WindowLeft, _settings.WindowTop))
            {
                WindowStartupLocation = WindowStartupLocation.CenterScreen;
            }
        }
        else if (_settings.StartCentered)
        {
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
        }
    }

    // ==== 设置入口

    private void OpenSettings_Click(object sender, RoutedEventArgs e)
    {
        // 传入独立副本：取消时丢弃副本，运行中的设置不受污染。
        AppSettings draft = _settings.Clone();
        SettingsWindow window = new(_engine, draft)
        {
            Owner = this,
        };

        if (window.ShowDialog() == true)
        {
            // 保存：把副本提升为当前设置，并应用窗口行为（模式与引擎已在窗口内应用）。
            _settings = draft;
            ApplyWindowBehavior(startup: false);
            LogService.Info("设置已保存。");
        }
        else
        {
            // 取消：引擎可能已被窗口临时改动，用原设置还原回去。
            ApplySettingsToEngine();
            LogService.Info("设置已取消。");
        }

        SyncDisplay();
    }

    // ==== 窗口句柄初始化后启用最小化按钮（保留 NoResize 的不可缩放行为）

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        nint hwnd = new WindowInteropHelper(this).Handle;
        NativeMethods.EnableMinimizeButton(hwnd);
    }

    // ==== 菜单事件

    private void Exit_Click(object sender, RoutedEventArgs e) => Close();

    /// <summary>帮助 → 错误报告：手动打开报告窗口，反馈问题时可直接复制文本。</summary>
    private void ErrorReportMenu_Click(object sender, RoutedEventArgs e)
    {
        if (Application.Current is App app)
        {
            app.ShowManualReport();
        }
    }

    private void ClearMenu_Executed(object sender, ExecutedRoutedEventArgs e)
    {
        _engine.Clear();
        SyncDisplay();
    }

    private void BackspaceMenu_Executed(object sender, ExecutedRoutedEventArgs e)
    {
        _engine.Backspace();
        SyncDisplay();
    }

    private void InputModeMenu_Click(object sender, RoutedEventArgs e) => SetMode(true);

    private void ScientificModeMenu_Click(object sender, RoutedEventArgs e) => SetMode(false);

    // ==== 按键事件 // 数字与小数

    private void DigitButton_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button button && char.TryParse(button.Content?.ToString(), out char digit))
        {
            _engine.InputDigit(digit);
            SyncDisplay();
        }
    }

    private void DotButton_Click(object sender, RoutedEventArgs e)
    {
        _engine.InputDecimalPoint();
        SyncDisplay();
    }

    // ==== 按键事件 // 四则运算与等号

    private void OperatorButton_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button button)
        {
            return;
        }

        ArithmeticOperator op = button.Content?.ToString() switch
        {
            "+" => ArithmeticOperator.Add,
            "-" => ArithmeticOperator.Subtract,
            "×" => ArithmeticOperator.Multiply,
            "÷" => ArithmeticOperator.Divide,
            _ => ArithmeticOperator.None
        };

        if (op != ArithmeticOperator.None)
        {
            _engine.SetOperator(op);
            // 结算上一段或进入错误态时引擎会改写 Display，必须同步到界面
            SyncDisplay();
        }
    }

    private void EqualsButton_Click(object sender, RoutedEventArgs e)
    {
        _engine.Equals();
        SyncDisplay();
    }

    private void ClearButton_Click(object sender, RoutedEventArgs e)
    {
        _engine.Clear();
        SyncDisplay();
    }

    private void BackspaceButton_Click(object sender, RoutedEventArgs e)
    {
        _engine.Backspace();
        SyncDisplay();
    }

    // ==== 按键事件 // 科学计算

    private void ScientificButton_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button button)
        {
            return;
        }

        ScientificFunction? fn = button.Content?.ToString() switch
        {
            "sin" => ScientificFunction.Sine,
            "cos" => ScientificFunction.Cosine,
            "tan" => ScientificFunction.Tangent,
            "cot" => ScientificFunction.Cotangent,
            "csc" => ScientificFunction.Cosecant,
            "sec" => ScientificFunction.Secant,
            "|x|" => ScientificFunction.Absolute,
            "√" => ScientificFunction.SquareRoot,
            "x²" => ScientificFunction.Square,
            "n!" => ScientificFunction.Factorial,
            _ => null
        };

        if (fn.HasValue)
        {
            _engine.ApplyScientific(fn.Value);
            SyncDisplay();
        }
    }

    private void SwitchAngleButton_Click(object sender, RoutedEventArgs e)
    {
        _engine.ToggleAngleUnit();
        // 屏幕上的切换就是用户的最终选择：立刻写回设置并落盘。
        // 否则打开设置窗口再"取消"时，ApplySettingsToEngine 会用旧设置把这次切换抹掉。
        _settings.AngleUnit = _engine.AngleUnit;
        SettingsService.Save(_settings);
        SyncDisplay();
        LogService.Info($"角度单位切换为{(_engine.AngleUnit == AngleUnit.Degree ? "角度制" : "弧度制")}。");
    }

    // ==== 模式切换 // 输入值 / 科学计算

    private void ModeButton_Click(object sender, RoutedEventArgs e)
    {
        SetMode(ReferenceEquals(sender, BtnInputvaluemode));
    }

    /// <summary>切换面板、画布高度、底行位置与图标选中态。</summary>
    private void SetMode(bool inputMode)
    {
        NumericPad.Visibility = inputMode ? Visibility.Visible : Visibility.Collapsed;
        ScientificPanel.Visibility = inputMode ? Visibility.Collapsed : Visibility.Visible;
        DesignCanvas.Height = inputMode ? InputDesignHeight : ScientificDesignHeight;
        // 底行紧跟当前模式的最后一个内容行，两模式都完整可见
        Canvas.SetTop(ActionRow, inputMode ? InputActionRowTop : ScientificActionRowTop);
        BtnInputvaluemode.Tag = inputMode ? InputActiveIcon : InputIdleIcon;
        BtnScientificcomputingmode.Tag = inputMode ? ScientificIdleIcon : ScientificActiveIcon;
        // 「查看」菜单勾选当前面板，保证两项互斥
        InputModeMenuItem.IsChecked = inputMode;
        ScientificModeMenuItem.IsChecked = !inputMode;
        LogService.Info($"切换到{(inputMode ? "输入值" : "科学计算")}模式。");
    }

    // ==== 键盘输入 // 让物理键盘与屏幕按键等价

    // WPF 框架回调，e 由框架保证非 null（CA1062 不适用）。
    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);

        Action? keyboardAction = e.Key switch
        {
            Key.D0 or Key.NumPad0 => () => _engine.InputDigit('0'),
            Key.D1 or Key.NumPad1 => () => _engine.InputDigit('1'),
            Key.D2 or Key.NumPad2 => () => _engine.InputDigit('2'),
            Key.D3 or Key.NumPad3 => () => _engine.InputDigit('3'),
            Key.D4 or Key.NumPad4 => () => _engine.InputDigit('4'),
            Key.D5 or Key.NumPad5 => () => _engine.InputDigit('5'),
            Key.D6 or Key.NumPad6 => () => _engine.InputDigit('6'),
            Key.D7 or Key.NumPad7 => () => _engine.InputDigit('7'),
            Key.D8 or Key.NumPad8 => () => _engine.InputDigit('8'),
            Key.D9 or Key.NumPad9 => () => _engine.InputDigit('9'),
            Key.OemPeriod or Key.Decimal => _engine.InputDecimalPoint,
            Key.Add => () => _engine.SetOperator(ArithmeticOperator.Add),
            Key.OemPlus when Keyboard.IsKeyDown(Key.LeftShift) || Keyboard.IsKeyDown(Key.RightShift) =>
                () => _engine.SetOperator(ArithmeticOperator.Add),
            Key.Subtract or Key.OemMinus => () => _engine.SetOperator(ArithmeticOperator.Subtract),
            Key.Multiply => () => _engine.SetOperator(ArithmeticOperator.Multiply),
            Key.Divide => () => _engine.SetOperator(ArithmeticOperator.Divide),
            Key.Enter or Key.OemPlus => _engine.Equals,
            // 清除(Delete/Esc)与退格(Backspace)由窗口 InputBindings 走命令，不再在此直接绑定
            _ => null
        };

        if (keyboardAction is not null)
        {
            keyboardAction();
            SyncDisplay();
            e.Handled = true;
        }
    }

    // ==== 关闭时记忆位置

    protected override void OnClosing(System.ComponentModel.CancelEventArgs e)
    {
        // 只记"用户看得见的位置"：窗口最小化时 Left/Top 会变成 -32000 之类的哨兵值，
        // 直接存下来会让下次启动把窗口放到屏幕外。最小化退出时保留上一次记住的位置。
        if (_settings.RememberPosition
            && WindowState == WindowState.Normal
            && IsOnAnyScreen(Left, Top))
        {
            _settings.WindowLeft = Left;
            _settings.WindowTop = Top;
            SettingsService.Save(_settings);
        }

        base.OnClosing(e);
    }

    // ==== 显示同步

    private void SyncDisplay()
    {
        DisplayText.Text = _engine.Display;
        _angleUnit = _engine.AngleUnit;
        string angleLabel = _angleUnit == AngleUnit.Degree ? "DEG" : "RAD";
        // 标签没变就别重设 Content：每次赋值都会让内容呈现器失效重排
        if (btnAngleMode.Content as string != angleLabel)
        {
            btnAngleMode.Content = angleLabel;
        }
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
