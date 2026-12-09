using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using PidanUI.Calc.Core;

namespace PidanUI.Calc.App;

/// <summary>
/// 计算器界面。所有计算委托给 F# 引擎，本类只做按键映射与显示同步。
/// </summary>
public partial class MainWindow : Window
{
    // ==== 字段

    private readonly CalculatorEngine _engine = new();
    private AngleUnit _angleUnit = AngleUnit.Degree;

    // 设计画布高度：输入值模式含底行按钮，科学模式到底部 Panel4 为止（裁掉底行多余按钮）
    private const double InputDesignHeight = 370;
    private const double ScientificDesignHeight = 285;

    // 侧栏图标：奇数=常态，偶数=选中态（与原资源 1/2、3/4 对应）
    private const string InputIdleIcon = "pack://application:,,,/Assets/1.png";
    private const string InputActiveIcon = "pack://application:,,,/Assets/2.png";
    private const string ScientificIdleIcon = "pack://application:,,,/Assets/3.png";
    private const string ScientificActiveIcon = "pack://application:,,,/Assets/4.png";

    public MainWindow()
    {
        InitializeComponent();
        SetInputMode();
        SyncDisplay();
    }

    // ==== 按键事件 // 数字与小数

    private void DigitButton_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button button && char.TryParse(button.Content?.ToString(), out var digit))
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

        var op = button.Content?.ToString() switch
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

        var fn = button.Content?.ToString() switch
        {
            "sin" => ScientificFunction.Sine,
            "cos" => ScientificFunction.Cosine,
            "tan" => ScientificFunction.Tangent,
            "绝对值" => ScientificFunction.Absolute,
            "√" => ScientificFunction.SquareRoot,
            "x²" => ScientificFunction.Square,
            "n!" => ScientificFunction.Factorial,
            _ => (ScientificFunction?)null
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
        SyncDisplay();
    }

    private void SetButton_Click(object sender, RoutedEventArgs e)
    {
        if (int.TryParse(DecimalPlacesBox.Text, out var places))
        {
            _engine.SetDecimalPlaces(places);
            DecimalPlacesBox.Text = _engine.DecimalPlaces.ToString();
        }
    }

    // ==== 模式切换 // 输入值 / 科学计算

    private void ModeButton_Click(object sender, RoutedEventArgs e)
    {
        if (ReferenceEquals(sender, BtnInputvaluemode))
        {
            SetInputMode();
        }
        else
        {
            SetScientificMode();
        }
    }

    private void SetInputMode()
    {
        NumericPad.Visibility = Visibility.Visible;
        ScientificPanel.Visibility = Visibility.Collapsed;
        DesignCanvas.Height = InputDesignHeight;
        BtnInputvaluemode.Tag = InputActiveIcon;
        BtnScientificcomputingmode.Tag = ScientificIdleIcon;
    }

    private void SetScientificMode()
    {
        NumericPad.Visibility = Visibility.Collapsed;
        ScientificPanel.Visibility = Visibility.Visible;
        DesignCanvas.Height = ScientificDesignHeight;
        BtnInputvaluemode.Tag = InputIdleIcon;
        BtnScientificcomputingmode.Tag = ScientificActiveIcon;
    }

    // ==== 键盘输入 // 让物理键盘与屏幕按键等价

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);

        var handled = true;
        switch (e.Key)
        {
            case Key.D0 or Key.NumPad0: _engine.InputDigit('0'); break;
            case Key.D1 or Key.NumPad1: _engine.InputDigit('1'); break;
            case Key.D2 or Key.NumPad2: _engine.InputDigit('2'); break;
            case Key.D3 or Key.NumPad3: _engine.InputDigit('3'); break;
            case Key.D4 or Key.NumPad4: _engine.InputDigit('4'); break;
            case Key.D5 or Key.NumPad5: _engine.InputDigit('5'); break;
            case Key.D6 or Key.NumPad6: _engine.InputDigit('6'); break;
            case Key.D7 or Key.NumPad7: _engine.InputDigit('7'); break;
            case Key.D8 or Key.NumPad8: _engine.InputDigit('8'); break;
            case Key.D9 or Key.NumPad9: _engine.InputDigit('9'); break;
            case Key.OemPeriod or Key.Decimal: _engine.InputDecimalPoint(); break;
            case Key.Add: _engine.SetOperator(ArithmeticOperator.Add); break;
            case Key.Subtract: _engine.SetOperator(ArithmeticOperator.Subtract); break;
            case Key.Multiply: _engine.SetOperator(ArithmeticOperator.Multiply); break;
            case Key.Divide: _engine.SetOperator(ArithmeticOperator.Divide); break;
            case Key.OemPlus: _engine.SetOperator(ArithmeticOperator.Add); break;
            case Key.OemMinus: _engine.SetOperator(ArithmeticOperator.Subtract); break;
            case Key.Enter: _engine.Equals(); break;
            case Key.Back: _engine.Backspace(); break;
            case Key.Escape or Key.Delete: _engine.Clear(); break;
            default: handled = false; break;
        }

        if (handled)
        {
            SyncDisplay();
            e.Handled = true;
        }
    }

    // ==== 显示同步

    private void SyncDisplay()
    {
        DisplayText.Text = _engine.Display;
        _angleUnit = _engine.AngleUnit;
        var angleLabel = _angleUnit == AngleUnit.Degree ? "DEG" : "RAD";
        btnSwitchDegreeRadian.Content = angleLabel;
        btnAngleMode.Content = angleLabel;
    }
}
