namespace PidanUI.Calculator.Engine;

// ==== 运算类型 // 供界面直接绑定

/// <summary>四则运算符。None 表示当前没有待执行的运算。</summary>
public enum ArithmeticOperator
{
    None = 0,
    Add = 1,
    Subtract = 2,
    Multiply = 3,
    Divide = 4,
}

/// <summary>三角函数的角度单位。</summary>
public enum AngleUnit
{
    Degree = 0,
    Radian = 1,
}

/// <summary>科学计算区的单目函数。</summary>
public enum ScientificFunction
{
    Sine = 0,
    Cosine = 1,
    Tangent = 2,
    Absolute = 3,
    Square = 4,
    SquareRoot = 5,
    Factorial = 6,
    Cotangent = 7,
    Cosecant = 8,
    Secant = 9,
}

/// <summary>浮点结果的精度策略。Rounded 按显示小数位四舍五入，掩盖 0.1+0.2 这类二进制尾差；
/// FullPrecision 用往返精度输出真实浮点值，便于排查精度问题。</summary>
public enum PrecisionStrategy
{
    Rounded = 0,
    FullPrecision = 1,
}

/// <summary>一次运算后对外暴露的状态快照。</summary>
/// <param name="Display">当前显示文本。</param>
/// <param name="ErrorMessage">当前错误原因，非错误态为空串。</param>
/// <param name="AngleUnit">三角函数使用的角度单位。</param>
/// <param name="DecimalPlaces">显示小数位。</param>
public sealed record CalculatorSnapshot(
    string Display,
    string ErrorMessage,
    AngleUnit AngleUnit,
    int DecimalPlaces);

/// <summary>一条历史运算记录。Timestamp 预格式化为字符串，省去界面层再处理本地化。</summary>
/// <param name="Expression">表达式，不含等号（等号由界面展示层拼接）。</param>
/// <param name="Result">结果，按当时的显示格式格式化。</param>
/// <param name="Timestamp">写入时间，HH:mm:ss。</param>
public sealed record HistoryEntry(string Expression, string Result, string Timestamp);
