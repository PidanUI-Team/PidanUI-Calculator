namespace PidanUI.Calc.Core

// ==== 运算类型 // 编译为普通 .NET 枚举，供 C# 界面直接绑定

/// 四则运算符。None 表示当前没有待执行的运算。
type ArithmeticOperator =
    | None = 0
    | Add = 1
    | Subtract = 2
    | Multiply = 3
    | Divide = 4

/// 三角函数的角度单位。
type AngleUnit =
    | Degree = 0
    | Radian = 1

/// 科学计算区的单目函数。
type ScientificFunction =
    | Sine = 0
    | Cosine = 1
    | Tangent = 2
    | Absolute = 3
    | Square = 4
    | SquareRoot = 5
    | Factorial = 6
    | Cotangent = 7
    | Cosecant = 8
    | Secant = 9

/// 一次运算后对外暴露的状态快照（F# record 编译为 C# 可读的类）。
type CalculatorSnapshot =
    { Display: string
      ErrorMessage: string
      AngleUnit: AngleUnit
      DecimalPlaces: int }

/// 浮点结果的精度策略。Rounded 按显示小数位四舍五入，掩盖 0.1+0.2 这类二进制尾差；
/// FullPrecision 用往返精度输出真实浮点值，便于排查精度问题。
type PrecisionStrategy =
    | Rounded = 0
    | FullPrecision = 1

/// 一条历史运算记录。Timestamp 预格式化为字符串，省去界面层再处理本地化。
type HistoryEntry =
    { Expression: string
      Result: string
      Timestamp: string }
