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
    /// 上一次结算用到的运算符与右操作数。连按等号时按它重复运算（5 + 3 = 得 8，再按 = 得 11），
    /// 任何新的数字 / 小数点 / 运算符 / 科学函数 / 清除都会作废它。
    let mutable repeatOperator = ArithmeticOperator.None
    let mutable repeatOperand = 0.0
    /// 错误态标志。display 只是它的呈现，"Error" 这个字符串不再承担状态语义：
    /// 所有错误经由 fail 进入、经由 leaveErrorState / resetToInitial 离开，
    /// 因此 hasError = true 与 display = "Error" 始终一一对应。
    let mutable hasError = false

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
    /// 0 位小数时这个阈值会退化成 1，0.4 也会被写成 4E-001——此时"保留小数"已不成立，
    /// 关掉小数端的科学计数，让 0.4 老老实实显示成 0。
    let shouldUseScientific (value: float) =
        let magnitude = Math.Abs value
        let smallThreshold = Math.Pow(10.0, -float decimalPlaces)
        useScientificNotation
        && value <> 0.0
        && (magnitude >= scientificThreshold
            || (decimalPlaces >= 1 && magnitude < smallThreshold))

    /// 按显示配置格式化结果。非有限数由 showResult 拦截，这里的 Error 分支只作兜底，
    /// 正常流程下不会产生"没有错误态的 Error 显示"。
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
    /// 科学计数 "1.23E+06" 由 Float 覆盖。调用前须确认不在错误态（错误态由调用方先行处理），
    /// 万一解析不出来也按 0 处理，避免界面崩溃。
    let parseDisplay () =
        let style = NumberStyles.Float ||| NumberStyles.AllowThousands
        match Double.TryParse(display, style, invariant) with
        | true, value -> value
        | _ -> 0.0

    // 显示是四舍五入后的短文本，直接拿它继续算会逐级丢精度（√2 再平方得 1.99、
    // 1÷3= 再 ×3 得 0.99）。引擎自己写进显示的数值在这里留一份原值；用户逐位编辑
    // 显示（数字 / 小数点 / 退格）时清掉，回到"以显示为准"的语义。
    let mutable exactDisplay = 0.0
    let mutable hasExactDisplay = false

    /// 记下当前显示对应的精确数值。
    let setDisplayValue (value: float) =
        exactDisplay <- value
        hasExactDisplay <- true

    /// 显示被用户改动过：此后以显示文本为准。
    let clearDisplayValue () = hasExactDisplay <- false

    /// 当前操作数的真实数值：显示由引擎写入时取精确值，否则解析显示文本。
    let currentValue () =
        if hasExactDisplay then exactDisplay else parseDisplay ()

    /// 记录里表示一个由引擎算出的数值：15 位有效数字足以还原 double 结果，
    /// 又能把 0.1+0.2 这类二进制尾差收敛成读得懂的 "0.3"。
    /// 用它而不是显示文本，历史才不会出现 "0.33 × 3 = 1.00" 这种自相矛盾的记录。
    let valueText (value: float) =
        normalizeNegativeZero (value.ToString("G15", invariant))

    /// 作废"连按等号重复上次运算"的记忆。
    let clearRepeat () = repeatOperator <- ArithmeticOperator.None

    /// 显示配置变更后重排当前显示：只重排引擎自己算出的结果（持有精确值），
    /// 用户正在逐位敲的操作数保持原样，否则改一次设置就会把 typed 的输入抹掉。
    let reformatDisplay () =
        if not hasError && hasExactDisplay then
            display <- formatResult exactDisplay

    /// 进入错误态：显示 Error、记录原因、作废当前运算链。
    /// 之后的数字 / 小数点 / 运算符都会把错误态当作"尚未输入操作数"重新开始。
    let fail (message: string) =
        hasError <- true
        errorMessage <- message
        errorRaised.Trigger message
        display <- "Error"
        awaitingOperand <- true
        clearDisplayValue ()
        // 错误态作废当前运算链：累加器与待定运算符一并复位，避免后续运算沿用旧值
        accumulator <- 0.0
        pendingOperator <- ArithmeticOperator.None
        clearRepeat ()
        expressionTokens.Clear()

    /// 清除错误标记与原因，不改动显示。数字 / 小数点这类"用新输入顶掉错误"的操作走这里。
    let leaveErrorState () =
        hasError <- false
        errorMessage <- ""

    /// 复位为初始状态（尚未输入任何操作数）：清错误、显示归零、运算链作废。
    /// Clear 与错误恢复共用这一处定义，避免两份复位逻辑各自漂移。
    let resetToInitial () =
        leaveErrorState ()
        display <- "0"
        accumulator <- 0.0
        pendingOperator <- ArithmeticOperator.None
        awaitingOperand <- true
        clearRepeat ()
        clearDisplayValue ()
        expressionTokens.Clear()

    /// 写入一次计算结果。非有限数（溢出、NaN）统一转入错误态，
    /// 而不是只把显示改成 "Error" 却留着正常运算状态，还往历史里写一条 "= Error"。
    let showResult (value: float) =
        if Double.IsNaN value || Double.IsInfinity value then
            fail "Result is out of range."
        else
            display <- formatResult value
            setDisplayValue value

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
    /// 括号 token 与相邻 token 之间不留空格："( 5 + 3 )" → "(5 + 3)"。
    let joinExpression () =
        String.Join(" ", expressionTokens).Replace("( ", "(").Replace(" )", ")")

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

    /// 链上最后一个运算符 token（即正在等待右操作数的那个），链上还没有运算符时为 None。
    let lastOperatorToken () =
        let isOperator (token: string) =
            token = "+" || token = "-" || token = "×" || token = "÷"
        let mutable found = None
        let mutable i = expressionTokens.Count - 1
        while i >= 0 && found.IsNone do
            if isOperator expressionTokens.[i] then
                found <- Some expressionTokens.[i]
            i <- i - 1
        found

    /// 左结合结算时，链上已有 +/− 又追加 ×/÷，表达式会被读成"先乘除后加减"，
    /// 与真实结果对不上（5 + 3 × 2 得 16，记录却读作 11）。这种情况下需要把已有链整体括起来。
    let needsParentheses (operator: ArithmeticOperator) =
        match lastOperatorToken (), operator with
        | Some ("+" | "-"), (ArithmeticOperator.Multiply | ArithmeticOperator.Divide) -> true
        | _ -> false

    /// 把已有 token 整体包进一对括号，让记录与左结合结果保持一致。
    let wrapTokensInParentheses () =
        let inner = expressionTokens.ToArray()
        expressionTokens.Clear()
        expressionTokens.Add "("
        expressionTokens.AddRange inner
        expressionTokens.Add ")"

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

    /// 显示里的数字个数。位数上限只数数字，不数负号、小数点与格式符，
    /// 否则在 15 位后按一次小数点就能把上限顶到 16 位（显示成 "...345." 且再无数字可输入）。
    let digitCount (text: string) =
        let mutable count = 0
        for c in text do
            if c >= '0' && c <= '9' then
                count <- count + 1
        count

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
        // 配置注入只改显示参数，不碰计算状态，也不进入或离开错误态；
        // 但已经显示出来的结果要按新位数重排，否则改完设置屏幕上还是旧精度。
        decimalPlaces <- max 0 (min 10 value)
        reformatDisplay ()

    member this.SetAngleUnit(unit: AngleUnit) =
        angleUnit <- unit

    /// 一次性注入显示格式与精度策略（科学计数法阈值固定为 1e6）。
    member this.SetDisplayOptions(thousands: bool, scientific: bool, strategy: PrecisionStrategy) =
        useThousandsSeparator <- thousands
        useScientificNotation <- scientific
        scientificThreshold <- 1e6
        precisionStrategy <- strategy
        reformatDisplay ()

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
            // 错误态当作"尚未输入操作数"：清掉错误标记与旧表达式，这一位数字即新的起点
            let wasError = hasError
            if wasError then
                leaveErrorState ()
                expressionTokens.Clear()
            clearRepeat ()
            let text = string digit
            let isReset = wasError || awaitingOperand || display = "0"
            // 达到位数上限时忽略后续输入，避免超长串与 O(n²) 拼接开销。
            // 只数数字：显示里的负号 / 小数点 / 千位分隔符不占位数。
            if isReset || digitCount display < maxInputLength then
                appendDigit text
                display <- if isReset then text else display + text
                awaitingOperand <- false
                // 显示已被用户改写，不再代表上一次的精确结果
                clearDisplayValue ()

    member this.InputDecimalPoint() =
        // 同上：错误态按小数点等于重新输入一个 "0."，不沿用错误态里的任何状态
        let wasError = hasError
        if wasError then
            leaveErrorState ()
            expressionTokens.Clear()
        clearRepeat ()
        let startsNewOperand = wasError || awaitingOperand
        // 数字已经到上限时不再补小数点：那只会留下一个点不到任何数字的尾巴
        if startsNewOperand || digitCount display < maxInputLength then
            appendDecimalPoint ()
            if startsNewOperand then
                display <- "0."
            elif not (display.Contains(".")) then
                display <- display + "."
            awaitingOperand <- false
            clearDisplayValue ()

    // ==== 四则运算

    member this.SetOperator(operator: ArithmeticOperator) =
        // 错误态视为"尚未输入操作数"：没有可用操作数，直接复位到初始状态再开始新表达式，
        // 而不是把 "Error" 解析成 0 继续算。
        if hasError then
            resetToInitial ()

        // 按运算符即开新一段运算，上一段的"连按等号重复"到此为止
        clearRepeat ()

        // 连续按下运算符时先结算上一段，保证 a+b+c 能正确累计；token 链保留完整表达式。
        if pendingOperator <> ArithmeticOperator.None && not awaitingOperand then
            match applyBinary accumulator (currentValue ()) pendingOperator with
            | Ok result ->
                accumulator <- result
                showResult result
                // 溢出等非有限结果同样按"未输入操作数"处理，从干净的 0 重新开始
                if hasError then
                    resetToInitial ()
            | Error message ->
                // 结算中途失败：fail 已作废运算链，这里复位成初始状态，
                // 避免复位后仍往后追加运算符而写出 "+ 5" 这类没有前项的表达式。
                fail message
                resetToInitial ()
        elif pendingOperator = ArithmeticOperator.None then
            // 没有待执行运算：当前显示值即左操作数。连按运算符时累加器保持不变，仅替换末尾符号。
            accumulator <- currentValue ()

        // 链首还没有左操作数（错误复位 / 退格清空 / 冷启动）：按"未输入操作数"补 0，
        // 否则表达式会以运算符开头（"+ 5"），历史里看不出真实运算。
        if expressionTokens.Count = 0 then
            expressionTokens.Add "0"

        pendingOperator <- operator
        awaitingOperand <- true
        // 连续按运算符时替换末尾运算符，避免 "1 + + 2" 这类畸形表达式
        if lastTokenIsOperator () then
            expressionTokens.[expressionTokens.Count - 1] <- operatorSymbol operator
        else
            // 先前是加减、这次是乘除：已有链整体括起来，否则记录会被读成先乘除后加减
            if needsParentheses operator then
                wrapTokensInParentheses ()
            expressionTokens.Add(operatorSymbol operator)

    member this.Equals() =
        // 错误态下等号无意义：保持 Error 与原因，等用户清除或输入新数字
        if hasError then
            ()
        elif pendingOperator <> ArithmeticOperator.None then
            // 链尾还停在运算符上（没输入右操作数就按等号）：按"尚未输入操作数"当作 0，
            // 5 + = 得 5.00，而不是把左操作数再当右操作数算一遍（曾经得 10.00）。
            let current =
                if lastTokenIsOperator () then
                    expressionTokens.Add "0"
                    0.0
                else
                    currentValue ()
            let operator = pendingOperator
            match applyBinary accumulator current operator with
            | Ok result ->
                // Expression 只保存纯表达式，"=" 由界面展示层统一拼接，避免重复。
                let expression = joinExpression ()
                pendingOperator <- ArithmeticOperator.None
                awaitingOperand <- true
                showResult result
                if not hasError then
                    accumulator <- result
                    recordHistory expression display
                    // 新起点用真实结果，而不是四舍五入后的显示文本，避免下一段运算接着丢精度
                    restartExpressionWith (valueText result)
                    // 记下这一段运算，连按等号时重复它
                    repeatOperator <- operator
                    repeatOperand <- current
            | Error message ->
                fail message
                pendingOperator <- ArithmeticOperator.None
                awaitingOperand <- true
        elif repeatOperator <> ArithmeticOperator.None then
            // 连按等号：重复上一次的运算（5 + 3 = 得 8，再按 = 得 8 + 3 = 11）。
            // 表达式按"当前值 运算符 右操作数"重建，记录与结果始终自洽。
            expressionTokens.Clear()
            expressionTokens.Add(valueText accumulator)
            expressionTokens.Add(operatorSymbol repeatOperator)
            expressionTokens.Add(valueText repeatOperand)
            let expression = joinExpression ()
            match applyBinary accumulator repeatOperand repeatOperator with
            | Ok result ->
                awaitingOperand <- true
                showResult result
                if not hasError then
                    accumulator <- result
                    recordHistory expression display
                    restartExpressionWith (valueText result)
            | Error message ->
                fail message
                awaitingOperand <- true
        else
            // 无运算符时按等号也要套用当前显示格式，让千位/科学计数对直接输入的数字生效。
            // 显示串反解析后可能超出 double 范围（如 1.80E+308），此时 showResult 会转入错误态。
            let value = currentValue ()
            showResult value
            if not hasError then
                restartExpressionWith (valueText value)
                awaitingOperand <- true

    // ==== 单目功能

    /// 清除：回到初始状态，同时清掉错误态与错误原因。
    member this.Clear() = resetToInitial ()

    member this.Backspace() =
        // 退格是"重新编辑操作数"，上一段的重复运算不再成立
        clearRepeat ()
        if hasError then
            // 错误态下没有可删的字符：按退格等于清除错误，回到初始状态
            resetToInitial ()
        else
            // 科学计数法（1.00E+06）与千位分隔（1,234.00）是显示层格式，用户输入里不会出现；
            // 逐字符删除只会留下 "1.00E" 这类无法解析的半成品，因此一律按结果态整段清除操作数。
            let isFormatted = display.IndexOfAny([| 'E'; 'e'; ',' |]) >= 0
            if display.Length <= 1 || isFormatted then
                // 操作数被删空：只摘掉这一段的操作数 token，运算链（"12 +"）保留下来。
                // 否则 12 + 34 连退两格后链已清空、累加器仍是 12，按 5 = 会记成 "5 = 17.00"。
                if expressionTokens.Count > 0 && not (lastTokenIsOperator ()) then
                    expressionTokens.RemoveAt(expressionTokens.Count - 1)
                display <- "0"
                awaitingOperand <- true
            else
                display <- display.Substring(0, display.Length - 1)
                // token 与显示不再逐字符对应（结果 token 写的是精确值、显示是格式化文本），
                // 按删掉一位后的显示文本重建这一段操作数，避免两者越缩越短、最后缩成空串。
                if expressionTokens.Count > 0 then
                    if lastTokenIsOperator () then
                        // 正在等右操作数时，显示上的数字就是左操作数：退格等于改左操作数
                        if expressionTokens.Count >= 2 then
                            expressionTokens.[expressionTokens.Count - 2] <- display
                        accumulator <- parseDisplay ()
                    else
                        expressionTokens.[expressionTokens.Count - 1] <- display
            clearDisplayValue ()

    /// 科学函数。三角函数在角度模式下先转弧度，与原 CalcFix.vb 行为一致。
    /// 结果作为当前操作数：已有待执行运算时只替换右操作数，不打断运算链。
    member this.ApplyScientific(fn: ScientificFunction) =
        // 错误态视为"尚未输入操作数"：没有可作用的值，保持错误显示与原因，不计算也不写历史。
        if not hasError then
            this.ApplyScientificCore fn

    /// 科学函数的计算与历史记录。调用前须确保不处于错误态。
    member private this.ApplyScientificCore(fn: ScientificFunction) =
        // 科学函数改写当前操作数，上一段的重复运算不再成立
        clearRepeat ()
        let value = currentValue ()
        // 记录里要写的是参与运算的那个值：用户敲的文本原样保留（"5"、"2.5"），
        // 引擎算出的值则写成精确文本，不能被显示位数抹掉（√2 的记录要能读回 2.00）。
        let operandValueText = if hasExactDisplay then valueText value else display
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
        | ScientificFunction.Sine -> showResult (Math.Sin trigValue)
        | ScientificFunction.Cosine -> showResult (Math.Cos trigValue)
        | ScientificFunction.Tangent ->
            if isTangentUndefined value then
                fail "Tangent is undefined at this angle."
            else
                showResult (Math.Tan trigValue)
        | ScientificFunction.Cotangent ->
            if isCotangentUndefined value then
                fail "Cotangent is undefined at this angle."
            else
                showResult (Math.Cos trigValue / Math.Sin trigValue)
        | ScientificFunction.Cosecant ->
            if isCotangentUndefined value then
                fail "Cosecant is undefined at this angle."
            else
                showResult (1.0 / Math.Sin trigValue)
        | ScientificFunction.Secant ->
            if isTangentUndefined value then
                fail "Secant is undefined at this angle."
            else
                showResult (1.0 / Math.Cos trigValue)
        | ScientificFunction.Absolute -> showResult (Math.Abs value)
        | ScientificFunction.Square -> showResult (value * value)
        | ScientificFunction.SquareRoot ->
            if value < 0.0 then fail "Square root requires a non-negative number."
            else showResult (Math.Sqrt value)
        | ScientificFunction.Factorial ->
            let isInteger = value = Math.Floor value
            if value < 0.0 || value > 170.0 || not isInteger then
                fail "Factorial requires an integer between 0 and 170."
            else
                let mutable result = 1.0
                for i in 1 .. int value do
                    result <- result * float i
                showResult result
        | _ -> () // 未知枚举值：保持显示不变

        // 科学函数作为单目运算写入历史；错误态（fail 已复位运算链）不记录，也不改动链。
        if not hasError then
            let operandText = fnName + "(" + operandValueText + ")"
            if pendingOperator = ArithmeticOperator.None then
                // 没有待执行运算：函数结果就是本轮起点，token 链以它重新开始。
                restartExpressionWith (valueText (currentValue ()))
            elif expressionTokens.Count = 0 || lastTokenIsOperator () then
                // 正在等待右操作数：函数结果即该操作数，接在运算符后面，累加器与运算符保持不变。
                expressionTokens.Add operandText
            else
                // 右操作数已存在（连续施用两次科学函数）：用新结果替换它，不改变运算链结构。
                expressionTokens.[expressionTokens.Count - 1] <- operandText
            recordHistory operandText display
        awaitingOperand <- true

    member this.ToggleAngleUnit() =
        angleUnit <-
            match angleUnit with
            | AngleUnit.Degree -> AngleUnit.Radian
            | _ -> AngleUnit.Degree
