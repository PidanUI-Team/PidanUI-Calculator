namespace PidanUI.Calc.Core

open System
open System.Globalization

// ==== 计算状态机 // 从原 CalcFix.vb 的字段语义平移而来，状态全部内聚在引擎中

/// 无界面依赖的计算引擎。界面只负责把按键映射为方法调用并读取 Display / Snapshot。
type CalculatorEngine() =
    let invariant = CultureInfo.InvariantCulture

    let mutable display = "0"
    let mutable accumulator = 0.0
    let mutable pendingOperator = ArithmeticOperator.None
    let mutable awaitingOperand = true
    let mutable angleUnit = AngleUnit.Degree
    let mutable decimalPlaces = 2
    let mutable errorMessage = ""

    // ==== 内部辅助

    /// 判定 tan 是否落在无定义点：角度制为 90+k*180，弧度制为 π/2+k*π。
    /// 直接对原始输入取模判断，避开 Math.Tan(π/2) 返回 1.6e16 这类伪有限大数，
    /// 也不依赖先转弧度后的 cos≈0（弧度制下用户输入的是十进制近似值，不可靠）。
    let isTangentUndefined (value: float) =
        // 用「到最近整数倍的距离」判定，容差只吸收浮点误差，不误伤真正的邻近角度。
        let isOddMultiple offset period =
            let k = (value - offset) / period
            abs (k - Math.Round k) < 1e-9
        match angleUnit with
        | AngleUnit.Degree -> isOddMultiple 90.0 180.0
        | AngleUnit.Radian -> isOddMultiple (Math.PI / 2.0) Math.PI
        | _ -> false

    /// 把显示文本解析为数值；非数值（含 "Error"）一律按 0 处理，避免界面崩溃。
    let parseDisplay () =
        match Double.TryParse(display, NumberStyles.Float, invariant) with
        | true, value -> value
        | _ -> 0.0

    /// 按「保留 N 位小数」设置格式化结果；非有限数统一显示为 Error。
    let formatResult (value: float) =
        if Double.IsNaN value || Double.IsInfinity value then
            "Error"
        else
            let text = value.ToString("F" + string decimalPlaces, invariant)
            // 浮点残差（如 Math.Tan(π)≈-1.2e-16）会格式化成 "-0.00"，去掉负号归一为正零；
            // 用格式化后的字符串判断而非数值阈值，只命中真正的零显示，不误伤 "-0.50" 等负值。
            if text.StartsWith("-0") && text.Substring(1).Trim('0', '.') = "" then
                text.Substring(1)
            else
                text

    /// 记录错误并把显示切换到错误态，下一次数字输入会自动重置。
    let fail (message: string) =
        errorMessage <- message
        display <- "Error"
        awaitingOperand <- true

    /// 二元运算：除数为 0 时返回错误，而不是产生 Infinity。
    let applyBinary left right operator =
        match operator with
        | ArithmeticOperator.Add -> Ok(left + right)
        | ArithmeticOperator.Subtract -> Ok(left - right)
        | ArithmeticOperator.Multiply -> Ok(left * right)
        | ArithmeticOperator.Divide when right = 0.0 -> Error "Cannot divide by zero."
        | ArithmeticOperator.Divide -> Ok(left / right)
        | _ -> Ok right

    // ==== 对外只读状态

    member _.Display = display
    member _.ErrorMessage = errorMessage
    member _.AngleUnit = angleUnit
    member _.DecimalPlaces = decimalPlaces

    member _.Snapshot =
        { Display = display
          ErrorMessage = errorMessage
          AngleUnit = angleUnit
          DecimalPlaces = decimalPlaces }

    // ==== 数字输入

    member this.InputDigit(digit: char) =
        if digit >= '0' && digit <= '9' then
            errorMessage <- ""
            let text = string digit
            if display = "Error" || awaitingOperand then
                display <- text
                awaitingOperand <- false
            elif display = "0" then
                display <- text
            else
                display <- display + text

    member this.InputDecimalPoint() =
        errorMessage <- ""
        if display = "Error" || awaitingOperand then
            display <- "0."
            awaitingOperand <- false
        elif not (display.Contains(".")) then
            display <- display + "."

    // ==== 四则运算

    member this.SetOperator(operator: ArithmeticOperator) =
        errorMessage <- ""
        let current = parseDisplay ()

        // 连续按下运算符时先结算上一段，保证 a+b+c 能正确累计。
        if pendingOperator <> ArithmeticOperator.None && not awaitingOperand then
            match applyBinary accumulator current pendingOperator with
            | Ok result ->
                accumulator <- result
                display <- formatResult result
            | Error message -> fail message
        else
            accumulator <- current

        pendingOperator <- operator
        awaitingOperand <- true

    member this.Equals() =
        if pendingOperator <> ArithmeticOperator.None then
            let current = parseDisplay ()
            match applyBinary accumulator current pendingOperator with
            | Ok result ->
                display <- formatResult result
                accumulator <- result
                errorMessage <- ""
            | Error message -> fail message
            pendingOperator <- ArithmeticOperator.None
            awaitingOperand <- true

    // ==== 单目功能

    member this.Clear() =
        display <- "0"
        accumulator <- 0.0
        pendingOperator <- ArithmeticOperator.None
        awaitingOperand <- true
        errorMessage <- ""

    member this.Backspace() =
        errorMessage <- ""
        if display = "Error" || display.Length <= 1 then
            display <- "0"
            awaitingOperand <- true
        else
            display <- display.Substring(0, display.Length - 1)

    /// 科学函数。三角函数在角度模式下先转弧度，与原 CalcFix.vb 行为一致。
    member this.ApplyScientific(fn: ScientificFunction) =
        errorMessage <- ""
        let value = parseDisplay ()
        let trigValue =
            match angleUnit, fn with
            | AngleUnit.Degree, ScientificFunction.Sine
            | AngleUnit.Degree, ScientificFunction.Cosine
            | AngleUnit.Degree, ScientificFunction.Tangent -> value * Math.PI / 180.0
            | _ -> value

        match fn with
        | ScientificFunction.Sine -> display <- formatResult (Math.Sin trigValue)
        | ScientificFunction.Cosine -> display <- formatResult (Math.Cos trigValue)
        | ScientificFunction.Tangent ->
            if isTangentUndefined value then
                fail "Tangent is undefined at this angle."
            else
                display <- formatResult (Math.Tan trigValue)
        | ScientificFunction.Absolute -> display <- formatResult (Math.Abs value)
        | ScientificFunction.Square -> display <- formatResult (value * value)
        | ScientificFunction.SquareRoot ->
            if value < 0.0 then fail "Square root requires a non-negative number."
            else display <- formatResult (Math.Sqrt value)
        | ScientificFunction.Factorial ->
            let isInteger = value = Math.Floor value
            if value < 0.0 || value > 170.0 || not isInteger then
                fail "Factorial requires an integer between 0 and 170."
            else
                let mutable result = 1.0
                for i in 1 .. int value do
                    result <- result * float i
                display <- formatResult result
        | _ -> () // 未知枚举值：保持显示不变

        awaitingOperand <- true

    member this.ToggleAngleUnit() =
        angleUnit <-
            match angleUnit with
            | AngleUnit.Degree -> AngleUnit.Radian
            | _ -> AngleUnit.Degree
        errorMessage <- ""

    /// 保留小数位，限定在 0..10，与原 CalcFix.vb 一致。
    member this.SetDecimalPlaces(value: int) =
        decimalPlaces <- max 0 (min 10 value)
        errorMessage <- ""
