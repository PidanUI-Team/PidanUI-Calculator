using System.Globalization;

namespace PidanUI.Calculator.Engine;

// ==== 计算状态机 // 从 F# 原型平移而来，状态全部内聚在引擎中

/// <summary>
/// 无界面依赖的计算引擎。界面只负责把按键映射为方法调用并读取 <see cref="Display"/> / <see cref="History"/>。
/// 算不出有效结果（除零、溢出、函数无定义…）时抛出 <see cref="CalculationException"/>，
/// 由调用方决定怎么呈现；引擎在抛出前已把状态整理成错误态或初始态，可以继续接收下一次输入。
/// </summary>
public sealed class CalculatorEngine
{
    private static readonly CultureInfo Invariant = CultureInfo.InvariantCulture;

    /// <summary>非有限结果（溢出 / NaN）统一使用的错误消息。</summary>
    private const string OutOfRangeMessage = "Result is out of range.";

    /// <summary>数字输入位数上限：double 有效数字约 15~17 位，超过部分无意义，且逐位拼接会累积成 O(n²) 开销。</summary>
    private const int MaxInputLength = 15;

    /// <summary>IEEE 754 binary64 尾数 53 位：自 2^53 起 ULP≥2，相邻整数开始无法被准确表示。
    /// 默认 F/N 格式在该阈值以上自动切科学计数法——此时完整展开既冗长又无精度意义。</summary>
    private const double ExactIntegerLimit = 9007199254740992.0; // 2^53

    /// <summary>|x| 达到该量级改用科学计数法。</summary>
    private const double ScientificThreshold = 1e6;

    /// <summary>表达式与历史里的圆周率常量写法。</summary>
    private const string PiToken = "π";

    // ==== 计算状态
    private string _display = "0";
    private double _accumulator;
    private ArithmeticOperator _pendingOperator = ArithmeticOperator.None;
    private bool _awaitingOperand = true;
    private AngleUnit _angleUnit = AngleUnit.Degree;
    private int _decimalPlaces = 2;
    private string _errorMessage = string.Empty;

    /// <summary>上一次结算用到的运算符与右操作数。连按等号时按它重复运算（5 + 3 = 得 8，再按 = 得 11），
    /// 任何新的数字 / 小数点 / 运算符 / 科学函数 / 清除都会作废它。</summary>
    private ArithmeticOperator _repeatOperator = ArithmeticOperator.None;
    private double _repeatOperand;

    /// <summary>错误态标志。_display 只是它的呈现，"Error" 这个字符串不再承担状态语义：
    /// 所有错误经由 EnterError 抛出、经由 LeaveErrorState / ResetToInitial 离开，
    /// 因此 _hasError 与 _display == "Error" 始终一一对应。</summary>
    private bool _hasError;

    // ==== 显示配置 // 由设置窗口注入，默认保持原有行为
    private bool _useThousandsSeparator;
    private bool _useScientificNotation;
    private PrecisionStrategy _precisionStrategy = PrecisionStrategy.Rounded;

    // ==== 历史与表达式
    // _history 直接以 IReadOnlyList 暴露给视图绑定；_expressionTokens 累积按键 token，
    // 等号结算时拼成完整表达式（含连续运算链），再写入历史。
    private readonly List<HistoryEntry> _history = [];
    private int _historyLimit = 50;
    private bool _historyEnabled = true;
    private readonly List<string> _expressionTokens = [];

    // 显示是四舍五入后的短文本，直接拿它继续算会逐级丢精度（√2 再平方得 1.99、
    // 1÷3= 再 ×3 得 0.99）。引擎自己写进显示的数值在这里留一份原值；用户逐位编辑
    // 显示（数字 / 小数点 / 退格）时清掉，回到"以显示为准"的语义。
    private double _exactDisplay;
    private bool _hasExactDisplay;

    /// <summary>当前显示是否为刚插入的 π 常量。历史与表达式里要写成 "π" 而不是 3.14159265358979，
    /// 下一个数字 / 小数点 / 退格把它当普通操作数改写时清掉。</summary>
    private bool _displayIsPi;

    /// <summary>每当一条历史被记录时触发（用于日志 / 存档持久化）。</summary>
    public event Action<HistoryEntry>? HistoryEntryAdded;

    /// <summary>当前显示文本。</summary>
    public string Display => _display;

    /// <summary>当前错误原因，非错误态为空串。</summary>
    public string ErrorMessage => _errorMessage;

    /// <summary>三角函数使用的角度单位。</summary>
    public AngleUnit AngleUnit => _angleUnit;

    /// <summary>显示小数位。</summary>
    public int DecimalPlaces => _decimalPlaces;

    /// <summary>历史记录（只读视图，供界面绑定；清空请用 <see cref="ClearHistory"/>）。</summary>
    public IReadOnlyList<HistoryEntry> History => _history;

    /// <summary>当前状态快照。</summary>
    public CalculatorSnapshot Snapshot => new(_display, _errorMessage, _angleUnit, _decimalPlaces);

    // ==== 配置接口 // 设置窗口注入

    /// <summary>设置显示小数位。只改显示参数，不碰计算状态；已显示的结果按新位数重排。</summary>
    public void SetDecimalPlaces(int value)
    {
        _decimalPlaces = Math.Max(0, Math.Min(10, value));
        ReformatDisplay();
    }

    /// <summary>设置三角函数角度单位。</summary>
    public void SetAngleUnit(AngleUnit unit) => _angleUnit = unit;

    /// <summary>一次性注入显示格式与精度策略（科学计数法阈值固定为 1e6）。</summary>
    public void SetDisplayOptions(bool thousands, bool scientific, PrecisionStrategy strategy)
    {
        _useThousandsSeparator = thousands;
        _useScientificNotation = scientific;
        _precisionStrategy = strategy;
        ReformatDisplay();
    }

    /// <summary>设置历史条数上限，超出部分丢弃最早的记录。</summary>
    public void SetHistoryLimit(int value)
    {
        _historyLimit = Math.Max(1, Math.Min(500, value));
        while (_history.Count > _historyLimit)
        {
            _history.RemoveAt(0);
        }
    }

    /// <summary>开关记录历史。关闭时同时清空已有历史，避免设置切换后残留旧数据。</summary>
    public void SetHistoryEnabled(bool value)
    {
        _historyEnabled = value;
        if (!value)
        {
            _history.Clear();
        }
    }

    /// <summary>清空历史记录。</summary>
    public void ClearHistory() => _history.Clear();

    // ==== 数字输入

    /// <summary>输入一位数字。</summary>
    public void InputDigit(char digit)
    {
        if (digit is < '0' or > '9')
        {
            return;
        }

        // 错误态当作"尚未输入操作数"：清掉错误标记与旧表达式，这一位数字即新的起点
        bool wasError = _hasError;
        if (wasError)
        {
            LeaveErrorState();
            _expressionTokens.Clear();
        }

        ClearRepeat();
        string text = digit.ToString();
        // π 常量与"刚结算完的结果"一样属于现成操作数：再敲数字就是从头输入新操作数
        bool isReset = wasError || _awaitingOperand || _display == "0" || _displayIsPi;

        // 达到位数上限时忽略后续输入，避免超长串与 O(n²) 拼接开销。
        // 只数数字：显示里的负号 / 小数点 / 千位分隔符不占位数。
        if (isReset || DigitCount(_display) < MaxInputLength)
        {
            AppendDigit(text);
            _display = isReset ? text : _display + text;
            _awaitingOperand = false;
            // 显示已被用户改写，不再代表上一次的精确结果
            ClearDisplayValue();
        }
    }

    /// <summary>输入小数点。</summary>
    public void InputDecimalPoint()
    {
        // 同上：错误态按小数点等于重新输入一个 "0."，不沿用错误态里的任何状态
        bool wasError = _hasError;
        if (wasError)
        {
            LeaveErrorState();
            _expressionTokens.Clear();
        }

        ClearRepeat();
        bool startsNewOperand = wasError || _awaitingOperand || _displayIsPi;

        // 数字已经到上限时不再补小数点：那只会留下一个点不到任何数字的尾巴
        if (startsNewOperand || DigitCount(_display) < MaxInputLength)
        {
            AppendDecimalPoint();
            if (startsNewOperand)
            {
                _display = "0.";
            }
            else if (!_display.Contains('.'))
            {
                _display += ".";
            }

            _awaitingOperand = false;
            ClearDisplayValue();
        }
    }

    /// <summary>输入圆周率常量 π，作为当前操作数落地：显示按当前位数格式化，
    /// 参与后续运算的仍是双精度完整值。错误态视为"尚未输入操作数"，链上正等右操作数时接在运算符之后，
    /// 否则顶掉正在编辑的那个操作数（链结构不变）。</summary>
    public void InputPi()
    {
        bool wasError = _hasError;
        if (wasError)
        {
            LeaveErrorState();
            _expressionTokens.Clear();
        }

        // 常量本身即一段完整操作数，"连按等号重复上次运算"到此为止
        ClearRepeat();
        ShowResult(Math.PI);
        // 记录里写 "π" 而不是 3.14159265358979：这是用户按下的键，不是算出来的数
        _displayIsPi = true;
        _awaitingOperand = false;

        if (_expressionTokens.Count == 0 || LastTokenIsOperator())
        {
            _expressionTokens.Add(PiToken);
        }
        else
        {
            _expressionTokens[^1] = PiToken;
        }
    }

    // ==== 四则运算

    /// <summary>按下四则运算符。</summary>
    /// <exception cref="CalculationException">结算上一段运算时除零或溢出。</exception>
    public void SetOperator(ArithmeticOperator op)
    {
        // 错误态视为"尚未输入操作数"：没有可用操作数，直接复位到初始状态再开始新表达式，
        // 而不是把 "Error" 解析成 0 继续算。
        if (_hasError)
        {
            ResetToInitial();
        }

        // 按运算符即开新一段运算，上一段的"连按等号重复"到此为止
        ClearRepeat();

        // 连续按下运算符时先结算上一段，保证 a+b+c 能正确累计；token 链保留完整表达式。
        if (_pendingOperator != ArithmeticOperator.None && !_awaitingOperand)
        {
            string? error = ApplyBinary(_accumulator, CurrentValue(), _pendingOperator, out double result);
            if (error is null)
            {
                // 溢出等非有限结果：和除零一样进错误态再抛给调用方，
                // 而不是悄悄把显示清成 0 让用户以为上一次运算没发生过。
                if (!double.IsFinite(result))
                {
                    throw EnterError(OutOfRangeMessage);
                }

                _accumulator = result;
                ShowResult(result);
            }
            else
            {
                // 结算中途失败（如 5 ÷ 0 +）：进入错误态并抛出。EnterError 已作废运算链，
                // 不会在复位后仍往后追加运算符而写出 "+ 5" 这类没有前项的表达式。
                throw EnterError(error);
            }
        }
        else if (_pendingOperator == ArithmeticOperator.None)
        {
            // 没有待执行运算：当前显示值即左操作数。连按运算符时累加器保持不变，仅替换末尾符号。
            _accumulator = CurrentValue();
        }

        // 链首还没有左操作数（错误复位 / 退格清空 / 冷启动）：按"未输入操作数"补 0，
        // 否则表达式会以运算符开头（"+ 5"），历史里看不出真实运算。
        if (_expressionTokens.Count == 0)
        {
            _expressionTokens.Add("0");
        }

        _pendingOperator = op;
        _awaitingOperand = true;

        // 连续按运算符时替换末尾运算符，避免 "1 + + 2" 这类畸形表达式
        if (LastTokenIsOperator())
        {
            _expressionTokens[^1] = OperatorSymbol(op);
        }
        else
        {
            // 先前是加减、这次是乘除：已有链整体括起来，否则记录会被读成先乘除后加减
            if (NeedsParentheses(op))
            {
                WrapTokensInParentheses();
            }

            _expressionTokens.Add(OperatorSymbol(op));
        }
    }

    /// <summary>按下等号。</summary>
    /// <exception cref="CalculationException">除数为 0 或结果溢出。</exception>
    public void Equals()
    {
        // 错误态下等号无意义：保持 Error 与原因，等用户清除或输入新数字
        if (_hasError)
        {
            return;
        }

        if (_pendingOperator != ArithmeticOperator.None)
        {
            // 链尾还停在运算符上（没输入右操作数就按等号）：按"尚未输入操作数"当作 0，
            // 5 + = 得 5.00，而不是把左操作数再当右操作数算一遍（曾经得 10.00）。
            double current;
            if (LastTokenIsOperator())
            {
                _expressionTokens.Add("0");
                current = 0.0;
            }
            else
            {
                current = CurrentValue();
            }

            ArithmeticOperator op = _pendingOperator;
            string? error = ApplyBinary(_accumulator, current, op, out double result);
            if (error is null)
            {
                // Expression 只保存纯表达式，"=" 由界面展示层统一拼接，避免重复。
                string expression = JoinExpression();
                _pendingOperator = ArithmeticOperator.None;
                _awaitingOperand = true;
                // 结果非有限（溢出）时这里会直接抛出，历史与运算链都不再改动
                ShowResult(result);
                _accumulator = result;
                RecordHistory(expression, _display);
                // 新起点用真实结果，而不是四舍五入后的显示文本，避免下一段运算接着丢精度
                RestartExpressionWith(ValueText(result));
                // 记下这一段运算，连按等号时重复它
                _repeatOperator = op;
                _repeatOperand = current;
            }
            else
            {
                throw EnterError(error);
            }
        }
        else if (_repeatOperator != ArithmeticOperator.None)
        {
            // 连按等号：重复上一次的运算（5 + 3 = 得 8，再按 = 得 8 + 3 = 11）。
            // 表达式按"当前值 运算符 右操作数"重建，记录与结果始终自洽。
            _expressionTokens.Clear();
            _expressionTokens.Add(ValueText(_accumulator));
            _expressionTokens.Add(OperatorSymbol(_repeatOperator));
            _expressionTokens.Add(ValueText(_repeatOperand));
            string expression = JoinExpression();
            string? error = ApplyBinary(_accumulator, _repeatOperand, _repeatOperator, out double result);
            if (error is null)
            {
                _awaitingOperand = true;
                ShowResult(result);
                _accumulator = result;
                RecordHistory(expression, _display);
                RestartExpressionWith(ValueText(result));
            }
            else
            {
                throw EnterError(error);
            }
        }
        else
        {
            // 无运算符时按等号也要套用当前显示格式，让千位 / 科学计数对直接输入的数字生效。
            // 显示串反解析后可能超出 double 范围（如 1.80E+308），此时 ShowResult 会抛出 CalculationException。
            double value = CurrentValue();
            ShowResult(value);
            RestartExpressionWith(ValueText(value));
            _awaitingOperand = true;
        }
    }

    // ==== 单目功能

    /// <summary>清除：回到初始状态，同时清掉错误态与错误原因。</summary>
    public void Clear() => ResetToInitial();

    /// <summary>退格：删掉当前操作数的最后一位。</summary>
    public void Backspace()
    {
        // 退格是"重新编辑操作数"，上一段的重复运算不再成立
        ClearRepeat();
        if (_hasError)
        {
            // 错误态下没有可删的字符：按退格等于清除错误，回到初始状态
            ResetToInitial();
            return;
        }

        // 科学计数法（1.00E+06）与千位分隔（1,234.00）是显示层格式，用户输入里不会出现；
        // 逐字符删除只会留下 "1.00E" 这类无法解析的半成品，因此一律按结果态整段清除操作数。
        bool isFormatted = _display.IndexOfAny(['E', 'e', ',']) >= 0;
        if (_display.Length <= 1 || isFormatted)
        {
            // 操作数被删空：只摘掉这一段的操作数 token，运算链（"12 +"）保留下来。
            // 否则 12 + 34 连退两格后链已清空、累加器仍是 12，按 5 = 会记成 "5 = 17.00"。
            if (_expressionTokens.Count > 0 && !LastTokenIsOperator())
            {
                _expressionTokens.RemoveAt(_expressionTokens.Count - 1);
            }

            _display = "0";
            _awaitingOperand = true;
        }
        else
        {
            _display = _display[..^1];
            // token 与显示不再逐字符对应（结果 token 写的是精确值、显示是格式化文本），
            // 按删掉一位后的显示文本重建这一段操作数，避免两者越缩越短、最后缩成空串。
            if (_expressionTokens.Count > 0)
            {
                if (LastTokenIsOperator())
                {
                    // 正在等右操作数时，显示上的数字就是左操作数：退格等于改左操作数
                    if (_expressionTokens.Count >= 2)
                    {
                        _expressionTokens[^2] = _display;
                    }

                    _accumulator = ParseDisplay();
                }
                else
                {
                    _expressionTokens[^1] = _display;
                }
            }
        }

        ClearDisplayValue();
    }

    /// <summary>科学函数。三角函数在角度模式下先转弧度，与原 CalcFix.vb 行为一致。
    /// 结果作为当前操作数：已有待执行运算时只替换右操作数，不打断运算链。</summary>
    /// <exception cref="CalculationException">函数在这些位置无定义（tan/cot/csc/sec）或输入超出定义域（负数开方、阶乘越界）。</exception>
    public void ApplyScientific(ScientificFunction function)
    {
        // 错误态视为"尚未输入操作数"：没有可作用的值，保持错误显示与原因，不计算也不写历史。
        if (!_hasError)
        {
            ApplyScientificCore(function);
        }
    }

    /// <summary>切换角度制 / 弧度制。</summary>
    public void ToggleAngleUnit() =>
        _angleUnit = _angleUnit == AngleUnit.Degree ? AngleUnit.Radian : AngleUnit.Degree;

    /// <summary>科学函数的计算与历史记录。调用前须确保不处于错误态。</summary>
    private void ApplyScientificCore(ScientificFunction function)
    {
        // 科学函数改写当前操作数，上一段的重复运算不再成立
        ClearRepeat();
        double value = CurrentValue();
        // 记录里要写的是参与运算的那个值：用户敲的文本原样保留（"5"、"2.5"），
        // 引擎算出的值则写成精确文本，不能被显示位数抹掉（√2 的记录要能读回 2.00）；
        // 常量 π 写成 "π"（sqr(π) 比 sqr(3.14159265358979) 更接近用户按下的东西）。
        string operandValueText = _displayIsPi
            ? PiToken
            : _hasExactDisplay ? ValueText(value) : _display;
        double trigValue = _angleUnit == AngleUnit.Degree && IsTrigonometric(function)
            ? value * Math.PI / 180.0
            : value;
        string functionName = FunctionName(function);

        switch (function)
        {
            case ScientificFunction.Sine:
                ShowResult(Math.Sin(trigValue));
                break;
            case ScientificFunction.Cosine:
                ShowResult(Math.Cos(trigValue));
                break;
            case ScientificFunction.Tangent:
                if (IsTangentUndefined(value))
                {
                    throw EnterError("Tangent is undefined at this angle.");
                }
                else
                {
                    ShowResult(Math.Tan(trigValue));
                }

                break;
            case ScientificFunction.Cotangent:
                if (IsCotangentUndefined(value))
                {
                    throw EnterError("Cotangent is undefined at this angle.");
                }
                else
                {
                    ShowResult(Math.Cos(trigValue) / Math.Sin(trigValue));
                }

                break;
            case ScientificFunction.Cosecant:
                if (IsCotangentUndefined(value))
                {
                    throw EnterError("Cosecant is undefined at this angle.");
                }
                else
                {
                    ShowResult(1.0 / Math.Sin(trigValue));
                }

                break;
            case ScientificFunction.Secant:
                if (IsTangentUndefined(value))
                {
                    throw EnterError("Secant is undefined at this angle.");
                }
                else
                {
                    ShowResult(1.0 / Math.Cos(trigValue));
                }

                break;
            case ScientificFunction.Absolute:
                ShowResult(Math.Abs(value));
                break;
            case ScientificFunction.Square:
                ShowResult(value * value);
                break;
            case ScientificFunction.SquareRoot:
                if (value < 0.0)
                {
                    throw EnterError("Square root requires a non-negative number.");
                }
                else
                {
                    ShowResult(Math.Sqrt(value));
                }

                break;
            case ScientificFunction.Factorial:
                bool isInteger = value == Math.Floor(value);
                if (value < 0.0 || value > 170.0 || !isInteger)
                {
                    throw EnterError("Factorial requires an integer between 0 and 170.");
                }
                else
                {
                    double result = 1.0;
                    for (int i = 1; i <= (int)value; i++)
                    {
                        result *= i;
                    }

                    ShowResult(result);
                }

                break;
            default:
                // 未知枚举值：保持显示不变
                break;
        }

        // 科学函数作为单目运算写入历史。函数无定义时上面已经抛出异常，
        // 走到这里说明结果是有效的，可以安全地改运算链并记录。
        string operandText = functionName + "(" + operandValueText + ")";
        if (_pendingOperator == ArithmeticOperator.None)
        {
            // 没有待执行运算：函数结果就是本轮起点，token 链以它重新开始。
            RestartExpressionWith(ValueText(CurrentValue()));
        }
        else if (_expressionTokens.Count == 0 || LastTokenIsOperator())
        {
            // 正在等待右操作数：函数结果即该操作数，接在运算符后面，累加器与运算符保持不变。
            _expressionTokens.Add(operandText);
        }
        else
        {
            // 右操作数已存在（连续施用两次科学函数）：用新结果替换它，不改变运算链结构。
            _expressionTokens[^1] = operandText;
        }

        RecordHistory(operandText, _display);

        _awaitingOperand = true;
    }

    // ==== 内部辅助

    /// <summary>是否为需要按角度换算的三角函数。</summary>
    private static bool IsTrigonometric(ScientificFunction function) =>
        function is ScientificFunction.Sine
            or ScientificFunction.Cosine
            or ScientificFunction.Tangent
            or ScientificFunction.Cotangent
            or ScientificFunction.Cosecant
            or ScientificFunction.Secant;

    /// <summary>科学函数在表达式与历史里的名字。</summary>
    private static string FunctionName(ScientificFunction function) => function switch
    {
        ScientificFunction.Sine => "sin",
        ScientificFunction.Cosine => "cos",
        ScientificFunction.Tangent => "tan",
        ScientificFunction.Cotangent => "cot",
        ScientificFunction.Cosecant => "csc",
        ScientificFunction.Secant => "sec",
        ScientificFunction.Absolute => "abs",
        ScientificFunction.Square => "sqr",
        ScientificFunction.SquareRoot => "√",
        ScientificFunction.Factorial => "fact",
        _ => string.Empty,
    };

    /// <summary>浮点残差（如 Math.Tan(π)≈-1.2e-16）会格式化成 "-0.00"，去掉负号归一为正零；
    /// 用格式化后的字符串判断而非数值阈值，只命中真正的零显示，不误伤 "-0.50" 等负值。
    /// 科学计数法形如 "-0E-06"、"-0.00E-06"，按 E 拆分后对尾数做同样判断。</summary>
    private static string NormalizeNegativeZero(string text)
    {
        int exponentIndex = text.IndexOfAny(['E', 'e']);
        string mantissa = exponentIndex >= 0 ? text[..exponentIndex] : text;
        string exponent = exponentIndex >= 0 ? text[exponentIndex..] : string.Empty;

        bool isNegativeZero = mantissa.StartsWith('-') && mantissa[1..].Trim('0', '.').Length == 0;
        return isNegativeZero ? mantissa[1..] + exponent : text;
    }

    /// <summary>是否需要改用科学计数法：达到大数阈值，或按当前小数位显示会变成 0 的极小非零数。
    /// 小数端用 10^-小数位 作阈值，避免 1.23e-6 这类值被格式化成 0.00 而丢失信息。
    /// 0 位小数时这个阈值会退化成 1，0.4 也会被写成 4E-001——此时"保留小数"已不成立，
    /// 关掉小数端的科学计数，让 0.4 老老实实显示成 0。</summary>
    private bool ShouldUseScientific(double value)
    {
        double magnitude = Math.Abs(value);
        double smallThreshold = Math.Pow(10.0, -_decimalPlaces);
        return _useScientificNotation
            && value != 0.0
            && (magnitude >= ScientificThreshold || (_decimalPlaces >= 1 && magnitude < smallThreshold));
    }

    /// <summary>按显示配置格式化结果。非有限数由 ShowResult 拦截，这里的 Error 分支只作兜底，
    /// 正常流程下不会产生"没有错误态的 Error 显示"。
    /// 科学计数法优先于千位分隔；FullPrecision 暴露真实浮点尾差，忽略显示位数。</summary>
    private string FormatResult(double value)
    {
        if (double.IsNaN(value) || double.IsInfinity(value))
        {
            return "Error";
        }

        string spec;
        if (ShouldUseScientific(value))
        {
            spec = "E" + _decimalPlaces.ToString(Invariant);
        }
        else if (_precisionStrategy == PrecisionStrategy.FullPrecision)
        {
            spec = "R";
        }
        else if (Math.Abs(value) >= ExactIntegerLimit)
        {
            // 默认 F/N 格式会把大数完整展开成数百字符；达到 double 精确整数上限时自动切科学计数
            spec = "E" + _decimalPlaces.ToString(Invariant);
        }
        else if (_useThousandsSeparator)
        {
            spec = "N" + _decimalPlaces.ToString(Invariant);
        }
        else
        {
            spec = "F" + _decimalPlaces.ToString(Invariant);
        }

        return NormalizeNegativeZero(value.ToString(spec, Invariant));
    }

    /// <summary>把显示文本解析为数值。千位分隔开启后显示形如 "1,234.00"，需允许千位分隔符；
    /// 科学计数 "1.23E+06" 由 Float 覆盖。调用前须确认不在错误态（错误态由调用方先行处理），
    /// 万一解析不出来也按 0 处理，避免界面崩溃。</summary>
    private double ParseDisplay() =>
        double.TryParse(_display, NumberStyles.Float | NumberStyles.AllowThousands, Invariant, out double value)
            ? value
            : 0.0;

    /// <summary>记下当前显示对应的精确数值。</summary>
    private void SetDisplayValue(double value)
    {
        _exactDisplay = value;
        _hasExactDisplay = true;
    }

    /// <summary>显示被用户改动过：此后以显示文本为准。</summary>
    private void ClearDisplayValue()
    {
        _hasExactDisplay = false;
        // 显示一旦被改写，"这是刚插入的 π" 就不再成立
        _displayIsPi = false;
    }

    /// <summary>当前操作数的真实数值：显示由引擎写入时取精确值，否则解析显示文本。</summary>
    private double CurrentValue() => _hasExactDisplay ? _exactDisplay : ParseDisplay();

    /// <summary>记录里表示一个由引擎算出的数值：15 位有效数字足以还原 double 结果，
    /// 又能把 0.1+0.2 这类二进制尾差收敛成读得懂的 "0.3"。
    /// 用它而不是显示文本，历史才不会出现 "0.33 × 3 = 1.00" 这种自相矛盾的记录。</summary>
    private static string ValueText(double value) =>
        NormalizeNegativeZero(value.ToString("G15", Invariant));

    /// <summary>作废"连按等号重复上次运算"的记忆。</summary>
    private void ClearRepeat() => _repeatOperator = ArithmeticOperator.None;

    /// <summary>显示配置变更后重排当前显示：只重排引擎自己算出的结果（持有精确值），
    /// 用户正在逐位敲的操作数保持原样，否则改一次设置就会把 typed 的输入抹掉。</summary>
    private void ReformatDisplay()
    {
        if (!_hasError && _hasExactDisplay)
        {
            _display = FormatResult(_exactDisplay);
        }
    }

    /// <summary>进入错误态并返回待抛出的异常：显示 Error、记录原因、作废当前运算链。
    /// 之后的数字 / 小数点 / 运算符都会把错误态当作"尚未输入操作数"重新开始。
    /// 错误以异常形式交给调用方，引擎自身不吞掉它、也不再广播事件。</summary>
    private CalculationException EnterError(string message)
    {
        _hasError = true;
        _errorMessage = message;
        _display = "Error";
        _awaitingOperand = true;
        ClearDisplayValue();
        // 错误态作废当前运算链：累加器与待定运算符一并复位，避免后续运算沿用旧值
        _accumulator = 0.0;
        _pendingOperator = ArithmeticOperator.None;
        ClearRepeat();
        _expressionTokens.Clear();
        return new CalculationException(message);
    }

    /// <summary>清除错误标记与原因，不改动显示。数字 / 小数点这类"用新输入顶掉错误"的操作走这里。</summary>
    private void LeaveErrorState()
    {
        _hasError = false;
        _errorMessage = string.Empty;
    }

    /// <summary>复位为初始状态（尚未输入任何操作数）：清错误、显示归零、运算链作废。
    /// Clear 与错误恢复共用这一处定义，避免两份复位逻辑各自漂移。</summary>
    private void ResetToInitial()
    {
        LeaveErrorState();
        _display = "0";
        _accumulator = 0.0;
        _pendingOperator = ArithmeticOperator.None;
        _awaitingOperand = true;
        ClearRepeat();
        ClearDisplayValue();
        _expressionTokens.Clear();
    }

    /// <summary>写入一次计算结果。非有限数（溢出、NaN）统一转成错误态并抛出，
    /// 而不是只把显示改成 "Error" 却留着正常运算状态，还往历史里写一条 "= Error"。</summary>
    /// <exception cref="CalculationException">结果非有限时抛出。</exception>
    private void ShowResult(double value)
    {
        if (!double.IsFinite(value))
        {
            throw EnterError(OutOfRangeMessage);
        }

        _display = FormatResult(value);
        SetDisplayValue(value);
        _displayIsPi = false;
    }

    /// <summary>二元运算：除数为 0 时返回错误消息，而不是产生 Infinity。成功时返回 null。</summary>
    private static string? ApplyBinary(
        double left,
        double right,
        ArithmeticOperator op,
        out double result)
    {
        switch (op)
        {
            case ArithmeticOperator.Add:
                result = left + right;
                return null;
            case ArithmeticOperator.Subtract:
                result = left - right;
                return null;
            case ArithmeticOperator.Multiply:
                result = left * right;
                return null;
            case ArithmeticOperator.Divide when right == 0.0:
                result = 0.0;
                return "Cannot divide by zero.";
            case ArithmeticOperator.Divide:
                result = left / right;
                return null;
            default:
                // None 等未知值：结果即右操作数
                result = right;
                return null;
        }
    }

    /// <summary>判定 tan 是否落在无定义点：角度制为 90+k*180，弧度制为 π/2+k*π。
    /// 直接对原始输入取模判断，避开 Math.Tan(π/2) 返回 1.6e16 这类伪有限大数，
    /// 也不依赖先转弧度后的 cos≈0（弧度制下用户输入的是十进制近似值，不可靠）。</summary>
    private bool IsTangentUndefined(double value) => _angleUnit switch
    {
        AngleUnit.Degree => IsOddMultiple(value, 90.0, 180.0),
        AngleUnit.Radian => IsOddMultiple(value, Math.PI / 2.0, Math.PI),
        _ => false,
    };

    /// <summary>判定 cot 是否落在无定义点：sin=0 的角度，即角度制 k*180、弧度制 k*π。</summary>
    private bool IsCotangentUndefined(double value) => _angleUnit switch
    {
        AngleUnit.Degree => IsMultiple(value, 180.0),
        AngleUnit.Radian => IsMultiple(value, Math.PI),
        _ => false,
    };

    private static bool IsOddMultiple(double value, double offset, double period)
    {
        double k = (value - offset) / period;
        return Math.Abs(k - Math.Round(k)) < 1e-9;
    }

    private static bool IsMultiple(double value, double period)
    {
        double k = value / period;
        return Math.Abs(k - Math.Round(k)) < 1e-9;
    }

    /// <summary>运算符对应的显示符号。</summary>
    private static string OperatorSymbol(ArithmeticOperator op) => op switch
    {
        ArithmeticOperator.Add => "+",
        ArithmeticOperator.Subtract => "-",
        ArithmeticOperator.Multiply => "×",
        ArithmeticOperator.Divide => "÷",
        _ => string.Empty,
    };

    /// <summary>把表达式文本与结果写入历史，超过上限时丢弃最早一条。</summary>
    private void RecordHistory(string expression, string result)
    {
        if (!_historyEnabled || expression.Length == 0)
        {
            return;
        }

        HistoryEntry entry = new(expression, result, DateTime.Now.ToString("HH:mm:ss", Invariant));
        _history.Add(entry);
        HistoryEntryAdded?.Invoke(entry);
        if (_history.Count > _historyLimit)
        {
            _history.RemoveAt(0);
        }
    }

    /// <summary>表达式 token 以空格相连，读起来形如 "12 + 8"（不含 "="，等号由界面展示层拼接）。
    /// 括号 token 与相邻 token 之间不留空格："( 5 + 3 )" → "(5 + 3)"。</summary>
    private string JoinExpression() =>
        string.Join(" ", _expressionTokens).Replace("( ", "(").Replace(" )", ")");

    /// <summary>结算后清空 token，并把结果作为新一轮的起始操作数。</summary>
    private void RestartExpressionWith(string text)
    {
        _expressionTokens.Clear();
        _expressionTokens.Add(text);
    }

    /// <summary>token 链末尾是否为运算符（表示正在等待新操作数）。</summary>
    private bool LastTokenIsOperator() =>
        _expressionTokens.Count > 0 && IsOperatorToken(_expressionTokens[^1]);

    /// <summary>链上最后一个运算符 token（即正在等待右操作数的那个），链上还没有运算符时为 null。</summary>
    private string? LastOperatorToken()
    {
        for (int i = _expressionTokens.Count - 1; i >= 0; i--)
        {
            if (IsOperatorToken(_expressionTokens[i]))
            {
                return _expressionTokens[i];
            }
        }

        return null;
    }

    private static bool IsOperatorToken(string token) => token is "+" or "-" or "×" or "÷";

    /// <summary>左结合结算时，链上已有 +/− 又追加 ×/÷，表达式会被读成"先乘除后加减"，
    /// 与真实结果对不上（5 + 3 × 2 得 16，记录却读作 11）。这种情况下需要把已有链整体括起来。</summary>
    private bool NeedsParentheses(ArithmeticOperator op)
    {
        bool chainIsAddSub = LastOperatorToken() is "+" or "-";
        bool appendedIsMulDiv = op is ArithmeticOperator.Multiply or ArithmeticOperator.Divide;
        return chainIsAddSub && appendedIsMulDiv;
    }

    /// <summary>把已有 token 整体包进一对括号，让记录与左结合结果保持一致。</summary>
    private void WrapTokensInParentheses()
    {
        string[] inner = [.. _expressionTokens];
        _expressionTokens.Clear();
        _expressionTokens.Add("(");
        _expressionTokens.AddRange(inner);
        _expressionTokens.Add(")");
    }

    /// <summary>追加一个数字字符。刚结算完（末尾非运算符且等待输入）时替换上轮结果 token，
    /// 避免新一轮独立运算把上一次结果当作表达式前缀；运算符后则另起新 token。</summary>
    private void AppendDigit(string text)
    {
        int count = _expressionTokens.Count;
        if (count == 0)
        {
            _expressionTokens.Add(text);
        }
        else if (_awaitingOperand && !LastTokenIsOperator())
        {
            _expressionTokens[count - 1] = text;
        }
        else if (_awaitingOperand)
        {
            _expressionTokens.Add(text);
        }
        else if (_display == "0")
        {
            _expressionTokens[count - 1] = text;
        }
        else
        {
            _expressionTokens[count - 1] += text;
        }
    }

    /// <summary>追加小数点；新操作数从 "0." 起，其余并入当前 token（一个数值内只允许一个点）。</summary>
    private void AppendDecimalPoint()
    {
        int count = _expressionTokens.Count;
        if (count == 0)
        {
            _expressionTokens.Add("0.");
        }
        else if (_awaitingOperand && !LastTokenIsOperator())
        {
            _expressionTokens[count - 1] = "0.";
        }
        else if (_awaitingOperand)
        {
            _expressionTokens.Add("0.");
        }
        else if (!_display.Contains('.'))
        {
            _expressionTokens[count - 1] += ".";
        }
    }

    /// <summary>显示里的数字个数。位数上限只数数字，不数负号、小数点与格式符，
    /// 否则在 15 位后按一次小数点就能把上限顶到 16 位（显示成 "...345." 且再无数字可输入）。</summary>
    private static int DigitCount(string text)
    {
        int count = 0;
        foreach (char c in text)
        {
            if (c is >= '0' and <= '9')
            {
                count++;
            }
        }

        return count;
    }
}
