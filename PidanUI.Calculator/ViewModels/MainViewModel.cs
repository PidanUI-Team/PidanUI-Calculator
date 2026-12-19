using System.Windows;
using System.Windows.Input;
using PidanUI.Calculator.Mvvm;
using PidanUI.Calculator.Services;
using PidanUI.Calculator.Settings;
using PidanUI.Calculator.Engine;

namespace PidanUI.Calculator.ViewModels;

/// <summary>
/// 主窗口视图模型：持有计算引擎，把按键、菜单、快捷键统一成命令与属性，
/// 视图层只负责绑定与窗口行为（置顶、位置记忆、最小化按钮）。
/// </summary>
internal sealed class MainViewModel : ObservableObject
{
    // 设计画布高度与底行位置：两模式都用同一套 55 行距的网格，底行紧跟最后一个内容行，
    // 因此科学模式下底行上移、画布随之收缩，不会像原来那样把 C / Bksp / = 裁在画布外。
    private const double InputDesignHeight = 370;
    private const double ScientificDesignHeight = 310;
    private const double InputActionRowTop = 310;
    private const double ScientificActionRowTop = 255;

    // 侧栏图标
    private const string InputIdleIcon = "pack://application:,,,/Assets/inputvalue_inactive.png";
    private const string InputActiveIcon = "pack://application:,,,/Assets/inputvalue_active.png";
    private const string ScientificIdleIcon = "pack://application:,,,/Assets/scientificcomputing_inactive.png";
    private const string ScientificActiveIcon = "pack://application:,,,/Assets/scientificcomputing_active.png";

    private readonly CalculatorEngine _engine = new();
    private readonly IAppDialogService _dialogs;

    private AppSettings _settings = new();
    private bool _isInputMode = true;
    private string _display = "0";
    private string _angleLabel = "DEG";

    public MainViewModel(IAppDialogService dialogs)
    {
        _dialogs = dialogs;

        // 引擎每记入一条历史，存档到 Histories；写入失败由队列内部静默处理。
        // 引擎与视图模型同生命周期，无需退订。
        _engine.HistoryEntryAdded += entry =>
        {
            HistoryStoreService.Append(entry);
            LogService.Info($"计算历史：{entry.Expression} = {entry.Result}");
        };

        // ==== 按键命令 // 数字、小数点、运算符、等号
        DigitCommand = new RelayCommand<string>(digit =>
        {
            if (!string.IsNullOrEmpty(digit))
            {
                Run(() => _engine.InputDigit(digit[0]));
            }
        });
        DecimalPointCommand = new RelayCommand(() => Run(_engine.InputDecimalPoint));
        OperatorCommand = new RelayCommand<string>(symbol =>
        {
            ArithmeticOperator op = ToOperator(symbol);
            if (op != ArithmeticOperator.None)
            {
                Run(() => _engine.SetOperator(op));
            }
        });
        EqualsCommand = new RelayCommand(() => Run(_engine.Equals));
        ClearCommand = new RelayCommand(() => Run(_engine.Clear));
        BackspaceCommand = new RelayCommand(() => Run(_engine.Backspace));

        // ==== 按键命令 // 科学计算与角度
        ScientificCommand = new RelayCommand<string>(name =>
        {
            // π 是常量而不是函数：直接作为当前操作数插入，链上已有运算符时接在右操作数位置
            if (name == "π")
            {
                Run(_engine.InputPi);
                return;
            }

            ScientificFunction? fn = ToScientificFunction(name);
            if (fn.HasValue)
            {
                Run(() => _engine.ApplyScientific(fn.Value));
            }
        });
        ToggleAngleCommand = new RelayCommand(ToggleAngleUnit);

        // ==== 模式、设置与窗口
        SwitchToInputModeCommand = new RelayCommand(() => SetMode(inputMode: true));
        SwitchToScientificModeCommand = new RelayCommand(() => SetMode(inputMode: false));
        OpenSettingsCommand = new RelayCommand(OpenSettings);
        ExitCommand = new RelayCommand(RequestExit);
        ShowErrorReportCommand = new RelayCommand(_dialogs.ShowErrorReport);
    }

    /// <summary>设置被保存后触发：视图层据此更新置顶等窗口属性。</summary>
    public event EventHandler? SettingsApplied;

    /// <summary>请求关闭主窗口（退出菜单）。</summary>
    public event EventHandler? ExitRequested;

    // ==== 展示状态

    /// <summary>显示区文本。</summary>
    public string Display
    {
        get => _display;
        private set => SetProperty(ref _display, value);
    }

    /// <summary>角度单位标签（DEG / RAD），只在真的变化时通知，避免内容呈现器反复重排。</summary>
    public string AngleLabel
    {
        get => _angleLabel;
        private set => SetProperty(ref _angleLabel, value);
    }

    /// <summary>当前是否为输入值面板。</summary>
    public bool IsInputMode
    {
        get => _isInputMode;
        private set
        {
            if (!SetProperty(ref _isInputMode, value))
            {
                return;
            }

            // 面板切换会牵动可见性、画布高度、底行位置与两个图标，一次性通知完
            OnPropertyChanged(nameof(IsScientificMode));
            OnPropertyChanged(nameof(NumericPadVisibility));
            OnPropertyChanged(nameof(ScientificPanelVisibility));
            OnPropertyChanged(nameof(CanvasHeight));
            OnPropertyChanged(nameof(ActionRowTop));
            OnPropertyChanged(nameof(InputIcon));
            OnPropertyChanged(nameof(ScientificIcon));
        }
    }

    /// <summary>供「查看」菜单勾选状态使用。</summary>
    public bool IsScientificMode => !_isInputMode;

    public Visibility NumericPadVisibility => _isInputMode ? Visibility.Visible : Visibility.Collapsed;

    public Visibility ScientificPanelVisibility => _isInputMode ? Visibility.Collapsed : Visibility.Visible;

    /// <summary>设计画布高度：输入值 370、科学 310，Window 用 SizeToContent 自适应。</summary>
    public double CanvasHeight => _isInputMode ? InputDesignHeight : ScientificDesignHeight;

    /// <summary>底行在画布上的纵坐标。</summary>
    public double ActionRowTop => _isInputMode ? InputActionRowTop : ScientificActionRowTop;

    public string InputIcon => _isInputMode ? InputActiveIcon : InputIdleIcon;

    public string ScientificIcon => _isInputMode ? ScientificIdleIcon : ScientificActiveIcon;

    /// <summary>当前设置（窗口位置记忆等窗口行为要用）。</summary>
    public AppSettings Settings => _settings;

    // ==== 命令

    public RelayCommand<string> DigitCommand { get; }

    public RelayCommand DecimalPointCommand { get; }

    public RelayCommand<string> OperatorCommand { get; }

    public RelayCommand EqualsCommand { get; }

    public RelayCommand ClearCommand { get; }

    public RelayCommand BackspaceCommand { get; }

    public RelayCommand<string> ScientificCommand { get; }

    public RelayCommand ToggleAngleCommand { get; }

    public RelayCommand SwitchToInputModeCommand { get; }

    public RelayCommand SwitchToScientificModeCommand { get; }

    public RelayCommand OpenSettingsCommand { get; }

    public RelayCommand ExitCommand { get; }

    public RelayCommand ShowErrorReportCommand { get; }

    // ==== 生命周期

    /// <summary>读设置、注入引擎、确定启动面板与初始显示。窗口构造后调用一次。</summary>
    public void Initialize()
    {
        _settings = SettingsService.Load(out bool damaged);
        if (damaged)
        {
            LogService.Warn("config.json 损坏，已自动重置为默认设置。");
        }

        ApplySettingsToEngine();
        IsInputMode = _settings.StartInInputMode;
        LogService.Info($"切换到{ModeName(_isInputMode)}模式。");
        SyncFromEngine();

        if (damaged)
        {
            _dialogs.ShowWarning("配置文件已损坏，已自动重置为默认设置。\n设置已写入 " + SettingsService.ConfigPath);
        }
    }

    /// <summary>把设置中的计算相关项应用到引擎。</summary>
    public void ApplySettingsToEngine()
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

    /// <summary>关闭时记住窗口位置（是否记录由设置决定，视图只负责判断位置是否可见）。</summary>
    public void SaveWindowPosition(double left, double top)
    {
        if (!_settings.RememberPosition)
        {
            return;
        }

        _settings.WindowLeft = left;
        _settings.WindowTop = top;
        SettingsService.Save(_settings);
    }

    // ==== 键盘：与屏幕按键等价，映射集中在这里，视图只做一次转发

    /// <summary>处理一次物理按键，返回是否已被消费。</summary>
    public bool HandleKey(Key key, bool shiftPressed)
    {
        Action? action = key switch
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
            Key.OemPlus when shiftPressed => () => _engine.SetOperator(ArithmeticOperator.Add),
            Key.Subtract or Key.OemMinus => () => _engine.SetOperator(ArithmeticOperator.Subtract),
            Key.Multiply => () => _engine.SetOperator(ArithmeticOperator.Multiply),
            Key.Divide => () => _engine.SetOperator(ArithmeticOperator.Divide),
            Key.Enter or Key.OemPlus => _engine.Equals,
            Key.Delete or Key.Escape => _engine.Clear,
            Key.Back => _engine.Backspace,
            _ => null
        };

        if (action is null)
        {
            return false;
        }

        Run(action);
        return true;
    }

    // ==== 内部实现

    /// <summary>执行一次引擎操作并把结果同步到显示。引擎算不出结果时抛
    /// <see cref="CalculationException"/>，这里接住并落日志——显示区已经由引擎置成错误态。</summary>
    private void Run(Action action)
    {
        try
        {
            action();
        }
        catch (CalculationException ex)
        {
            LogService.Warn($"计算错误：{ex.Message}");
        }

        SyncFromEngine();
    }

    /// <summary>引擎状态没有通知机制，任何改动之后都要主动拉一次。</summary>
    private void SyncFromEngine()
    {
        Display = _engine.Display;
        AngleLabel = _engine.AngleUnit == AngleUnit.Degree ? "DEG" : "RAD";
    }

    private void SetMode(bool inputMode)
    {
        bool changed = _isInputMode != inputMode;
        IsInputMode = inputMode;

        // 菜单项点了会自己切换勾选状态，即使没换模式（点的就是当前模式）也要把绑定值重新推回去，
        // 否则勾选会和实际面板对不上。
        OnPropertyChanged(nameof(IsInputMode));
        OnPropertyChanged(nameof(IsScientificMode));

        if (changed)
        {
            LogService.Info($"切换到{ModeName(inputMode)}模式。");
        }
    }

    private static string ModeName(bool inputMode) => inputMode ? "输入值" : "科学计算";

    private void ToggleAngleUnit()
    {
        _engine.ToggleAngleUnit();
        // 屏幕上的切换就是用户的最终选择：立刻写回设置并落盘。
        // 否则打开设置窗口再"取消"时，ApplySettingsToEngine 会用旧设置把这次切换抹掉。
        _settings.AngleUnit = _engine.AngleUnit;
        SettingsService.Save(_settings);
        SyncFromEngine();
        LogService.Info($"角度单位切换为{(_engine.AngleUnit == AngleUnit.Degree ? "角度制" : "弧度制")}。");
    }

    private void OpenSettings()
    {
        // 传入独立副本：取消时丢弃副本，运行中的设置不受污染。
        AppSettings draft = _settings.Clone();
        if (_dialogs.ShowSettings(_engine, draft))
        {
            // 保存：把副本提升为当前设置（模式与引擎已在窗口内应用）
            _settings = draft;
            SettingsApplied?.Invoke(this, EventArgs.Empty);
            LogService.Info("设置已保存。");
        }
        else
        {
            // 取消：引擎可能已被窗口临时改动，用原设置还原回去
            ApplySettingsToEngine();
            LogService.Info("设置已取消。");
        }

        SyncFromEngine();
    }

    private void RequestExit() => ExitRequested?.Invoke(this, EventArgs.Empty);

    private static ArithmeticOperator ToOperator(string? symbol) => symbol switch
    {
        "+" => ArithmeticOperator.Add,
        "-" => ArithmeticOperator.Subtract,
        "×" => ArithmeticOperator.Multiply,
        "÷" => ArithmeticOperator.Divide,
        _ => ArithmeticOperator.None
    };

    private static ScientificFunction? ToScientificFunction(string? name) => name switch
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
}
