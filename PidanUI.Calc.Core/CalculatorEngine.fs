namespace PidanUI.Calc.Core

open System
open System.Collections.Generic
open System.Globalization

// ==== 计算状态机 // 从原 CalcFix.vb 的字段语义平移而来，状态全部内聚在引擎中

/// 无界面依赖的计算引擎。界面只负责把按键映射为方法调用并读取 Display / History。
type CalculatorEngine() =
    let invariant = CultureInfo.InvariantCulture

    // ==== 计算状态
    let mutable display = "0"
    let mutable accumulator = 0.0
    let mutable pendingOperator = ArithmeticOperator.None
    let mutable awaitingOperand = true
    let mutable angleUnit = AngleUnit.Degree
    let mutable decimalPlaces = 2
    let mutable errorMessage = ""

    /// 数字输入位数上限：double 有效数字约 15~17 位，超过部分无意义，且逐位拼接会累积成 O(n²) 开销。
    let maxInputLength = 15

    /// IEEE 754 binary64 尾数 53 位：自 2^53 起 ULP≥2，相邻整数开始无法被准确表示。
    /// 默认 F/N 格式在该阈值以上自动切科学计数法——此时完整展开既冗长又无精度意义。
    let exactIntegerLimit = float (1L <<< 53) // 2^53 = 9007199254740992

    // ==== 显示配置 // 由设置窗口注入，默认保持原有行为
    let mutable useThousandsSeparator = false
    let mutable useScientificNotation = false
    let mutable scientificThreshold = 1e6 // |x| 达到该量级改用科学计数法
    let mutable precisionStrategy = PrecisionStrategy.Rounded

    // ==== 历史与表达式
    // history 直接以 List<HistoryEntry> 暴露给 C# 绑定；expressionTokens 累积按键 token，
    // 等号结算时拼成完整表达式（含连续运算链），再写入历史。
    let history = ResizeArray<HistoryEntry>()
    let mutable historyLimit = 50
    let mutable historyEnabled = true
    let expressionTokens = ResizeArray<string>()

    // 事件源：历史条目写入 / 计算错误发生时通知界面层（用于日志与存档）。引擎自身不依赖任何 IO。
    let historyEntryAdded = Event<HistoryEntry>()
    let errorRaised = Event<string>()

    // ==== 内部辅助

    /// 浮点残差（如 Math.Tan(π)≈-1.2e-16）会格式化成 "-0.00"，去掉负号归一为正零；
    /// 用格式化后的字符串判断而非数值阈值，只命中真正的零显示，不误伤 "-0.50" 等负值。
    /// 科学计数法形如 "-0E-06"、"-0.00E-06"，按 E 拆分后对尾数做同样判断。
    let normalizeNegativeZero (text: string) =
        let isNegativeZero (s: string) =
            s.StartsWith("-") && s.Substring(1).Trim('0', '.') = ""
        let mantissa, exponent =
            match text.IndexOfAny([| 'E'; 'e' |]) with
            | i when i >= 0 -> text.Substring(0, i), text.Substring(i)
            | _ -> text, ""
        if isNegativeZero mantissa then mantissa.Substring(1) + exponent else text

    /// 是否需要改用科学计数法：达到大数阈值，或按当前小数位显示会变成 0 的极小非零数。
    /// 小数端用 10^-小数位 作阈值，避免 1.23e-6 这类值被格式化成 0.00 而丢失信息。
    let shouldUseScientific (value: float) =
        let magnitude = Math.Abs value
        let smallThreshold = Math.Pow(10.0, -float decimalPlaces)
        useScientificNotation
        && value <> 0.0
        && (magnitude >= scientificThreshold || magnitude < smallThreshold)

    /// 按显示配置格式化结果；非有限数统一显示为 Error。
    /// 科学计数法优先于千位分隔；FullPrecision 暴露真实浮点尾差，忽略显示位数。
    let formatResult (value: float) =
        if Double.IsNaN value || Double.IsInfinity value then
            "Error"
        else
            let spec =
                if shouldUseScientific value then
                    "E" + string decimalPlaces
                else
                    match precisionStrategy with
                    | PrecisionStrategy.FullPrecision -> "R"
                    // 默认 F/N 格式会把大数完整展开成数百字符；达到 double 精确整数上限时自动切科学计数
                    | _ when Math.Abs value >= exactIntegerLimit -> "E" + string decimalPlaces
                    | _ when useThousandsSeparator -> "N" + string decimalPlaces
                    | _ -> "F" + string decimalPlaces
            normalizeNegativeZero (value.ToString(spec, invariant))

    /// 把显示文本解析为数值。千位分隔开启后显示形如 "1,234.00"，需允许千位分隔符；
    /// 科学计数 "1.23E+06" 由 Float 覆盖；非数值（含 "Error"）一律按 0 处理，避免界面崩溃。
    let parseDisplay () =
        let style = NumberStyles.Float ||| NumberStyles.AllowThousands
        match Double.TryParse(display, style, invariant) with
        | true, value -> value
        | _ -> 0.0

    /// 记录错误并把显示切换到错误态，下一次数字输入会自动重置。
    let fail (message: string) =
        errorMessage <- message
        errorRaised.Trigger message
        display <- "Error"
        awaitingOperand <- true
        // 错误态作废当前运算链：累加器与待定运算符一并复位，避免后续运算沿用旧值
        accumulator <- 0.0
        pendingOperator <- ArithmeticOperator.None
        expressionTokens.Clear()

    /// 二元运算：除数为 0 时返回错误，而不是产生 Infinity。
    let applyBinary left right operator =
        match operator with
        | ArithmeticOperator.Add -> Ok(left + right)
        | ArithmeticOperator.Subtract -> Ok(left - right)
        | ArithmeticOperator.Multiply -> Ok(left * right)
        | ArithmeticOperator.Divide when right = 0.0 -> Error "Cannot divide by zero."
        | ArithmeticOperator.Divide -> Ok(left / right)
        | _ -> Ok right

    /// 判定 tan 是否落在无定义点：角度制为 90+k*180，弧度制为 π/2+k*π。
    /// 直接对原始输入取模判断，避开 Math.Tan(π/2) 返回 1.6e16 这类伪有限大数，
    /// 也不依赖先转弧度后的 cos≈0（弧度制下用户输入的是十进制近似值，不可靠）。
    let isTangentUndefined (value: float) =
        let isOddMultiple offset period =
            let k = (value - offset) / period
            abs (k - Math.Round k) < 1e-9
        match angleUnit with
        | AngleUnit.Degree -> isOddMultiple 90.0 180.0
        | AngleUnit.Radian -> isOddMultiple (Math.PI / 2.0) Math.PI
        | _ -> false

    /// 判定 cot 是否落在无定义点：sin=0 的角度，即角度制 k*180、弧度制 k*π。
    let isCotangentUndefined (value: float) =
        let isMultiple period =
            let k = value / period
            abs (k - Math.Round k) < 1e-9
        match angleUnit with
        | AngleUnit.Degree -> isMultiple 180.0
        | AngleUnit.Radian -> isMultiple Math.PI
        | _ -> false

    /// 运算符对应的显示符号。
    let operatorSymbol operator =
        match operator with
        | ArithmeticOperator.Add -> "+"
        | ArithmeticOperator.Subtract -> "-"
        | ArithmeticOperator.Multiply -> "×"
        | ArithmeticOperator.Divide -> "÷"
        | _ -> ""

    /// 把表达式文本与结果写入历史，超过上限时丢弃最早一条。
    let recordHistory expression result =
        if historyEnabled && expression <> "" then
            let entry =
                { Expression = expression
                  Result = result
                  Timestamp = DateTime.Now.ToString("HH:mm:ss", invariant) }
            history.Add entry
            historyEntryAdded.Trigger entry
            if history.Count > historyLimit then
                history.RemoveAt(0)

    /// 表达式 token 以空格相连，读起来形如 "12 + 8"（不含 "="，等号由界面展示层拼接）。
    let joinExpression () = String.Join(" ", expressionTokens)

    /// 结算后清空 token，并把结果作为新一轮的起始操作数。
    let restartExpressionWith (text: string) =
        expressionTokens.Clear()
        expressionTokens.Add text

    /// token 链末尾是否为运算符（表示正在等待新操作数）。
    let lastTokenIsOperator () =
        expressionTokens.Count > 0
        && (match expressionTokens.[expressionTokens.Count - 1] with
            | "+" | "-" | "×" | "÷" -> true
            | _ -> false)

    /// 追加一个数字字符。刚结算完（末尾非运算符且等待输入）时替换上轮结果 token，
    /// 避免新一轮独立运算把上一次结果当作表达式前缀；运算符后则另起新 token。
    let appendDigit (text: string) =
        let count = expressionTokens.Count
        if count = 0 then
            expressionTokens.Add text
        elif awaitingOperand && not (lastTokenIsOperator ()) then
            expressionTokens.[count - 1] <- text
        elif awaitingOperand then
            expressionTokens.Add text
        elif display = "0" then
            expressionTokens.[count - 1] <- text
        else
            expressionTokens.[count - 1] <- expressionTokens.[count - 1] + text

    /// 追加小数点；新操作数从 "0." 起，其余并入当前 token（一个数值内只允许一个点）。
    let appendDecimalPoint () =
        let count = expressionTokens.Count
        if count = 0 then
            expressionTokens.Add "0."
        elif awaitingOperand && not (lastTokenIsOperator ()) then
            expressionTokens.[count - 1] <- "0."
        elif awaitingOperand then
            expressionTokens.Add "0."
        elif not (display.Contains(".")) then
            expressionTokens.[count - 1] <- expressionTokens.[count - 1] + "."

    // ==== 对外只读状态

    /// 供 C# 订阅：每当一条历史被记录时触发（用于日志/存档持久化）。
    member _.HistoryEntryAdded = historyEntryAdded.Publish
    /// 供 C# 订阅：每当进入错误态时触发，携带错误消息（用于日志）。
    member _.ErrorRaised = errorRaised.Publish

    member _.Display = display
    member _.ErrorMessage = errorMessage
    member _.AngleUnit = angleUnit
    member _.DecimalPlaces = decimalPlaces
    /// 历史记录（只读视图由界面绑定；清空请用 ClearHistory）。
    member _.History: IReadOnlyList<HistoryEntry> = history :> IReadOnlyList<HistoryEntry>

    member _.Snapshot =
        { Display = display
          ErrorMessage = errorMessage
          AngleUnit = angleUnit
          DecimalPlaces = decimalPlaces }

    // ==== 配置接口 // 设置窗口注入

    member this.SetDecimalPlaces(value: int) =
        // 配置注入不应改动计算/错误状态，错误态下保持 errorMessage 与 display="Error" 一致
        decimalPlaces <- max 0 (min 10 value)

    member this.SetAngleUnit(unit: AngleUnit) =
        angleUnit <- unit

    /// 一次性注入显示格式与精度策略（科学计数法阈值固定为 1e6）。
    member this.SetDisplayOptions(thousands: bool, scientific: bool, strategy: PrecisionStrategy) =
        useThousandsSeparator <- thousands
        useScientificNotation <- scientific
        scientificThreshold <- 1e6
        precisionStrategy <- strategy

    member this.SetHistoryLimit(value: int) =
        historyLimit <- max 1 (min 500 value)
        while history.Count > historyLimit do
            history.RemoveAt(0)

    /// 关闭记录时同时清空已有历史，避免设置切换后残留旧数据。
    member this.SetHistoryEnabled(value: bool) =
        historyEnabled <- value
        if not value then
            history.Clear()

    member this.ClearHistory() = history.Clear()

    // ==== 数字输入

    member this.InputDigit(digit: char) =
        if digit >= '0' && digit <= '9' then
            errorMessage <- ""
            let text = string digit
            if display = "Error" then
                expressionTokens.Clear()
            let isReset = display = "Error" || awaitingOperand || display = "0"
            // 达到位数上限时忽略后续输入，避免超长串与 O(n²) 拼接开销
            if isReset || display.Length < maxInputLength then
                appendDigit text
                display <- if isReset then text else display + text
                awaitingOperand <- false

    member this.InputDecimalPoint() =
        errorMessage <- ""
        if display = "Error" then
            expressionTokens.Clear()
        appendDecimalPoint ()
        if display = "Error" || awaitingOperand then
            display <- "0."
        elif not (display.Contains(".")) then
            display <- display + "."
        awaitingOperand <- false

    // ==== 四则运算

    member this.SetOperator(operator: ArithmeticOperator) =
        errorMessage <- ""
        // 错误态下按运算符：以 0 为起点重新开始。否则 "Error" 会被当作 0，
        // token 链又以运算符开头，历史的表达式会变成 " + 5" 这种畸形串。
        if display = "Error" then
            display <- "0"
            accumulator <- 0.0
            pendingOperator <- ArithmeticOperator.None
            awaitingOperand <- true
            expressionTokens.Clear()
            expressionTokens.Add "0"
        let current = parseDisplay ()

        // 连续按下运算符时先结算上一段，保证 a+b+c 能正确累计；token 链保留完整表达式。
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
        // 连续按运算符时替换末尾运算符，避免 "1 + + 2" 这类畸形表达式
        if lastTokenIsOperator () then
            expressionTokens.[expressionTokens.Count - 1] <- operatorSymbol operator
        else
            expressionTokens.Add(operatorSymbol operator)

    member this.Equals() =
        if pendingOperator <> ArithmeticOperator.None then
            let current = parseDisplay ()
            match applyBinary accumulator current pendingOperator with
            | Ok result ->
                // Expression 只保存纯表达式，"=" 由界面展示层统一拼接，避免重复。
                let expression = joinExpression ()
                display <- formatResult result
                accumulator <- result
                errorMessage <- ""
                recordHistory expression display
                restartExpressionWith display
            | Error message -> fail message
            pendingOperator <- ArithmeticOperator.None
            awaitingOperand <- true
        elif display <> "Error" then
            // 无运算符时按等号也要套用当前显示格式，让千位/科学计数对直接输入的数字生效。
            display <- formatResult (parseDisplay ())
            restartExpressionWith display
            awaitingOperand <- true

    // ==== 单目功能

    member this.Clear() =
        display <- "0"
        accumulator <- 0.0
        pendingOperator <- ArithmeticOperator.None
        awaitingOperand <- true
        errorMessage <- ""
        expressionTokens.Clear()

    member this.Backspace() =
        errorMessage <- ""
        // 科学计数法（1.00E+06）与千位分隔（1,234.00）是显示层格式，用户输入里不会出现；
        // 逐字符删除只会留下 "1.00E" 这类无法解析的半成品，因此一律按结果态整段清除。
        let isFormatted = display.IndexOfAny([| 'E'; 'e'; ',' |]) >= 0
        if display = "Error" || display.Length <= 1 || isFormatted then
            display <- "0"
            awaitingOperand <- true
            expressionTokens.Clear()
        else
            display <- display.Substring(0, display.Length - 1)
            if expressionTokens.Count > 0 then
                let last = expressionTokens.[expressionTokens.Count - 1]
                expressionTokens.[expressionTokens.Count - 1] <- last.Substring(0, last.Length - 1)

    /// 科学函数。三角函数在角度模式下先转弧度，与原 CalcFix.vb 行为一致。
    member this.ApplyScientific(fn: ScientificFunction) =
        errorMessage <- ""
        let value = parseDisplay ()
        let trigValue =
            match angleUnit, fn with
            | AngleUnit.Degree, ScientificFunction.Sine
            | AngleUnit.Degree, ScientificFunction.Cosine
            | AngleUnit.Degree, ScientificFunction.Tangent
            | AngleUnit.Degree, ScientificFunction.Cotangent
            | AngleUnit.Degree, ScientificFunction.Cosecant
            | AngleUnit.Degree, ScientificFunction.Secant -> value * Math.PI / 180.0
            | _ -> value

        let fnName =
            match fn with
            | ScientificFunction.Sine -> "sin"
            | ScientificFunction.Cosine -> "cos"
            | ScientificFunction.Tangent -> "tan"
            | ScientificFunction.Cotangent -> "cot"
            | ScientificFunction.Cosecant -> "csc"
            | ScientificFunction.Secant -> "sec"
            | ScientificFunction.Absolute -> "abs"
            | ScientificFunction.Square -> "sqr"
            | ScientificFunction.SquareRoot -> "√"
            | ScientificFunction.Factorial -> "fact"
            | _ -> ""

        match fn with
        | ScientificFunction.Sine -> display <- formatResult (Math.Sin trigValue)
        | ScientificFunction.Cosine -> display <- formatResult (Math.Cos trigValue)
        | ScientificFunction.Tangent ->
            if isTangentUndefined value then
                fail "Tangent is undefined at this angle."
            else
                display <- formatResult (Math.Tan trigValue)
        | ScientificFunction.Cotangent ->
            if isCotangentUndefined value then
                fail "Cotangent is undefined at this angle."
            else
                display <- formatResult (Math.Cos trigValue / Math.Sin trigValue)
        | ScientificFunction.Cosecant ->
            if isCotangentUndefined value then
                fail "Cosecant is undefined at this angle."
            else
                display <- formatResult (1.0 / Math.Sin trigValue)
        | ScientificFunction.Secant ->
            if isTangentUndefined value then
                fail "Secant is undefined at this angle."
            else
                display <- formatResult (1.0 / Math.Cos trigValue)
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

        // 科学函数作为单目运算写入历史；失败态（fail 已清空 token）不记录。
        if display <> "Error" then
            recordHistory (fnName + "(" + string value + ")") display
            restartExpressionWith display
        awaitingOperand <- true

    member this.ToggleAngleUnit() =
        angleUnit <-
            match angleUnit with
            | AngleUnit.Degree -> AngleUnit.Radian
            | _ -> AngleUnit.Degree
