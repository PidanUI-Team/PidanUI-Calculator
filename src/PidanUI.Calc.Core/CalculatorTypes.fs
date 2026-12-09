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

/// 一次运算后对外暴露的状态快照（F# record 编译为 C# 可读的类）。
type CalculatorSnapshot =
    { Display: string
      ErrorMessage: string
      AngleUnit: AngleUnit
      DecimalPlaces: int }
