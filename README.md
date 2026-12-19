# PidanUI 计算器

一款基于 **.NET 10 + C# + WPF** 的蛋仔风格桌面计算器，保留原版视觉设计，重写了全部计算逻辑与工程结构。当前版本 **1.0-rc1**（程序集版本 1.0.0.2，见「关于」页）。

- 计算引擎：`PidanUI.Calculator.Engine`（C#，无界面依赖的状态机）
- 界面层：`PidanUI.Calculator`（C# / WPF，MVVM）
- 输出：框架依赖发布，绿色部署，不写注册表
- 许可：AGPL v3（见 `LICENSE`）
- 仓库：`PidanUI-Team/PidanUI-Calculator`

## 项目背景

本项目是 **BSOD-MEMZ 的 EggyUI 计算器**（易语言版）的彻底重构版。它不是简单的代码翻译，而是把原版"能用就行"的草根实现，迁移到 PidanUI 现代工程规范下的重写。

理解这次重构的必要性，需要放回 EggyUI 的历史脉络：

- EggyUI 萌芽于 2024 年 BSOD-MEMZ 为 EggyOS（PE 维护系统）做的 Shell 界面，1.0（2024-07-22）起大量使用**易语言**。易语言带来兼容性优势的同时，也埋下技术债务：杀毒软件误报、高 DPI 模糊、英文系统乱码、资源缺乏释放机制。
- 历史文档中反复出现的同一类问题——`读入文件()` 加载贴图无释放、外部批处理驱动功能、无错误处理、退出方式不安全——在 EggyUI 计算器里几乎原样复现。
- 2025 年起，核心开发者"冷落的小情绪"推动技术栈从易语言 → .NET 8 → .NET 10 迁移，并形成"用先进技术栈与工程规范对抗技术债"的路线。2026 年 PidanUI 接棒后，这一路线延续为 WPF 组件重构。本仓库即这条路线在计算器等辅助组件上的延续，由冷域观者（ColdFieldObserver）以 .NET 10 + C# + WPF 完成重写。

## 原项目存在的问题

对照易语言源码，原版问题集中在状态管理、资源处理、计算正确性与工程规范四方面：

### 状态管理
- 计算状态散落在 6 个全局变量里（`type`、`temp`、`keep`、`tempjiecheng`、`jiaodu`、`click`），界面与逻辑强耦合，任何一处按键都能随意改写全局状态。
- 运算符处理把中间结果反复塞进同一个 `temp`：加法写 `temp = 到数值(标题) + temp`，减法写 `temp = 到数值(标题) - temp`，等号里又按 `type` 再算一次。操作数顺序前后不一致，连续运算、混合运算和减法链都会得到错误结果，也没有运算符优先级概念。

### 资源与部署
- 每个按键事件都执行 `图片框.图片 = 读入文件(取当前目录() + "\artwork\buttom_d.png")` → `延迟(100)` → 再读回常态图。每次点击都重新从磁盘读取图片、阻塞 UI 100ms，且旧图片对象从不释放，长时间使用进程占用内存会持续上涨。
- 强依赖外部 `artwork\*.png` 相对路径，部署时缺目录就白屏；`支持库 iext / spec` 也是额外依赖。

### 计算与交互缺陷
- 除数为 0 时先弹"除数不能为0"信息框，随后仍继续执行除法，错误未被真正拦截。
- 角度/弧度切换有 Bug：`click % 2 = 0` 分支里仍写 `jiaodu = 假`，导致永远切不回角度制，三角函数结果长期按弧度计算。
- 键盘输入子程序 `__启动窗口_按下某键` 只调用 `调试输出("1")`，是个空壳，物理键盘完全无法输入。
- 按键的触发区域在按键边缘有盲区，导致按下按键边缘不能和按键交互，另外按键的按下高亮不能一直显示，按下按键时高亮只会显示 100ms，没有真实的交互感。
- 阶乘用全局 `temp` 当循环变量，污染计算状态；负数、小数、过大值缺少可靠边界处理。
- tan 在无定义角度会返回 `22273405434.96` 这类伪有限大数，而不是报错。
- 没有表达式、没有历史记录、没有小数位配置持久化（`keep` 仅存内存）。

### 工程规范
- 单一窗口程序集 + 全局变量，无分层、无测试、无版本控制，完全依赖"闭门造车"式维护，正是 PidanUI 力图摒弃的草根作风。

## 重构改进与特性

### 架构分层
- 单一项目 `PidanUI.Calculator`：`AssemblyName` 为 `PidanUI_Calculator`，根命名空间 `PidanUI.Calculator`，Solution 用 `.slnx` 管理（`PidanUI-Calculator.slnx`）。
- 计算引擎位于 `PidanUI.Calculator.Engine` 命名空间（`Engine/` 目录），只依赖 BCL，不引用任何 WPF 类型；界面层完全无计算逻辑，只负责按键映射与显示同步。
- 所有状态内聚在 `CalculatorEngine` 实例中，对外暴露 `Display` / `ErrorMessage` / `AngleUnit` / `DecimalPlaces` / `History` / `Snapshot` 与操作接口（`InputDigit`、`InputDecimalPoint`、`SetOperator`、`Equals`、`Backspace`、`Clear`、`ApplyScientific`、`ToggleAngleUnit`）。
- 枚举、快照、历史条目、精度策略均为编译期类型（`ArithmeticOperator`、`AngleUnit`、`ScientificFunction`、`PrecisionStrategy`、`HistoryEntry`、`CalculatorSnapshot`），杜绝字符串魔法值。
- 引擎通过 `HistoryEntryAdded`（`event Action<HistoryEntry>`）向外通知历史落盘，本身不依赖任何 IO。
- 引擎最初以 F# 原型验证行为，确认无功能缺陷后按同一份行为基线移植为 C# 并入主项目：74 个场景（四则、除零、连按等号、缺右操作数、括号收敛、退格各分支、科学函数与无定义点、角度弧度、位数上限、2^53 科学计数、千位分隔、精度策略、历史开关与裁剪、错误态各出口）跑出的 143 行输出，两次实现逐字节一致，之后才下线 F# 工程。

### 计算引擎与错误处理
- 算不出有效结果（除零、溢出、函数无定义、定义域越界）时抛 `CalculationException`，由调用方决定怎么呈现；引擎在抛出前已把状态整理成错误态（显示 `Error`、清掉精确值、作废运算链），之后仍能正常接收下一次输入。
- 错误以异常而不是返回值 / 布尔标志 / 回调事件上报：引擎里不再有 `ErrorRaised` 之类的通知通道，"失败"在类型层面无法被忽略，调用方必须显式处理。
- 界面侧只在一个地方接住它：`MainViewModel` 的命令执行包装把 `CalculationException` 记为 WARN 并刷新显示，其余代码依旧"按正常路径走"。
- 这类异常属于用户输入导致的可预期错误，**不会触发全局异常钩子**：`App` 的三个钩子（`DispatcherUnhandledException`、`AppDomain.UnhandledException`、`TaskScheduler.UnobservedTaskException`）会先用 `IsCalculationError`（含 `AggregateException` 展开）判定，命中只记 WARN，不写错误报告、不弹兜底窗口。
- 结算中途失败同样进入错误态：`5 ÷ 0` 后按 `+`、或结算时溢出，显示 `Error` 并保留原因，不会悄悄把显示清成 `0` 让用户以为上一次运算没发生过。

### MVVM 分层
- `Mvvm/` 提供 `ObservableObject`、`RelayCommand`、`AsyncRelayCommand`；`ViewModels/` 是 `MainViewModel`（计算、模式、历史、键盘映射）、`SettingsViewModel`（六页设置、历史分组、保存 / 取消 / 清空）、`HistoryGroupViewModel`（按天分组的历史条目）。
- 按键、菜单、菜单勾选、导航、保存 / 取消 / 清空全部走 `ICommand` 绑定；模式与显示状态是视图模型上的派生属性，界面只做单向绑定。
- 视图模型不直接 new 窗口、不弹 `MessageBox`：需要窗口级交互时通过 `IAppDialogService`（打开设置、是 / 否确认、警告、错误报告、打开链接），由 `WindowDialogService` 在界面层实现，因此视图模型可以脱离窗口构造。
- 代码后置只剩必要部分：主窗口 4 个（设置应用后同步置顶、`OnSourceInitialized` 补回最小化按钮、`OnKeyDown` 转发键盘、关闭时记录窗口位置），设置窗口 2 个（`DialogResult` 回传、历史条数只接受数字）。改造前分别是 15 个和 12 个事件处理器。

### 计算正确性
- 连续运算 / 混合运算按左结合逐步结算，表达式 token 链完整保留；连续按下运算符时替换末尾符号，不产生 `1 + + 2` 这类畸形表达式。
- 历史里的表达式与结果自洽：链尾还停在运算符上就按等号（`5 + =`）时，右操作数按"尚未输入"计为 0，得 `5 + 0 = 5.00`，不会把左操作数再当右操作数算一遍（曾经得 `10.00`）；加减链后接乘除时整条链自动加括号，`5 + 3 × 2` 记为 `(5 + 3) × 2 = 16.00`，读出来就是实际结算顺序，不会被误读成先乘除后加减。
- 退格删空当前操作数时，只摘掉这一段操作数、保留运算链，`12 + 34` 连退两格再按 `5 =` 得 `12 + 5 = 17.00`，不会再出现 `5 = 17.00` 这种"表达式丢了前项"的记录。
- 错误态只有一处定义：`_hasError` 与显示 `Error` 一一对应，所有错误经同一入口进入、经同一出口离开。错误态统一视为"尚未输入操作数"：按运算符从 0 重新开始一条表达式，按等号保持错误显示，按数字 / 小数点 / 退格 / `C` 回到可输入状态；错误态下科学函数不参与计算，不会把 `Error` 当成 0 继续算。历史里不会留下 `+ = 0.00` 这类畸形记录或 `= Error` 这类无效记录。
- tan 在角度制 `90° + k·180°`、弧度制 `π/2 + k·π`，cot / csc 在 `k·180°`（弧度 `k·π`），sec 在 `90° + k·180°`（弧度 `π/2 + k·π`）无定义点直接显示 `Error`；负数开平方、0–170 之外的阶乘均给出明确错误。
- 浮点残差归一化：`Math.Tan(π)` 等产生的 `-0.00` 自动修正为 `0.00`，用格式化后字符串判断，不误伤真实负值；科学计数法按 `E` 拆分后对尾数做同样处理。
- 数字输入最长 15 位，超过后忽略新输入，避免无意义长串与逐位拼接的开销。

### 显示与精度
- 小数位数 0–10 可配置；千位分隔符、科学计数法可选。开启科学计数法后，|x| ≥ 1e6 或按当前小数位显示会变成 0 的极小值自动改用科学计数，优先级高于千位分隔。
- 无论是否开启该选项，|x| ≥ 2^53（double 精确整数上限）时都自动切科学计数，避免把大数完整展开成数百字符；`FullPrecision` 策略除外。
- 两种精度策略：`Rounded` 四舍五入抹平 `0.1 + 0.2` 类尾差（默认），`FullPrecision` 输出真实浮点值便于排查精度问题。
- 显示值与参与运算的真实值分离：引擎自己写进显示的数值会留一份原值（`_exactDisplay`），科学函数与链式运算取原值而不是四舍五入后的显示串，`√2` 再按 `x²` 得 `2.00`、`1 ÷ 3 =` 再 `× 3 =` 得 `1.00`；用户逐位编辑显示（数字 / 小数点 / 退格）时原值作废，回到"以显示为准"的语义。
- 科学计数法（含千位分隔）属于显示层格式，退格遇到这类结果直接清回 `0`，不会留下 `1.00E` 这类无法解析的中间态。

### 科学计算面板
- 三行十二键：第一行 `sin / cos / tan / cot`，第二行 `csc / sec / √ / x²`，第三行 `C / DEG / |x| / n!`；`DEG` 键兼作角度 / 弧度切换，是面板上唯一的模式切换键。
- 三角函数在角度模式下先转弧度再计算，与原版行为一致；cot / csc / sec 按各自的无定义点给出 `Error`。
- 科学函数作用于当前显示值：没有待执行运算时结果成为新一轮起点；已有待执行运算时（如 `5 +` 后按 `sin`）结果直接作为右操作数并入运算链，写成 `5 + sin(5)`，累加器不丢。
- 科学函数会作为单目运算写入历史（错误态不记录）。
- 两套面板的 `C / Bksp / =` 与数字键对齐同一套网格与坐标，科学面板的画布高度按三行科学键加高，底行不再被裁掉；被布局裁掉但仍可聚焦的控件一律 `Focusable=False`，避免 Tab 或空格触发看不见的清除 / 结算。

### 历史记录
- 按"时间 + 表达式 = 结果"记录，含时间戳；等号由界面展示层拼接，表达式本体不带等号；条数 1–500 可在设置页直接输入，可开关、可清空。
- 「清空历史」有二次确认，排空写队列与删文件都在线程池里做，界面不会因为删存档而卡住。
- 关闭「记录历史」时若已有存档，会先确认"将一并删除往日记录"，再关闭并清理，避免残留数据在下次打开时"复活"。
- 每条历史同时以 JSON Lines 追加到 `Histories/yyyy-MM-dd.jsonl` 存档。设置窗口「历史记录」页读取存档（`HistoryStoreService.LoadAllAsync`）、按天分组、可折叠展开，重启后仍可查看往日历史；列表使用虚拟化，条目多时不会一次性创建全部文本。

### 运行日志与存档清理
- `Logs/yyyy-MM-dd.log` 按天记录启动 / 退出、模式切换、设置变更、计算错误与每条历史；`Histories/yyyy-MM-dd.jsonl` 按天追加历史。两者都位于 exe 同目录，绿色部署不写注册表。
- 新写入的日志与历史统一为**不带 BOM** 的 UTF-8，追加写不会在文件中间插入 BOM，用文本工具直接打开不会出现乱码首字符。
- 写盘统一走 `FileWriteQueue` 的后台单线程队列：句柄常开、按批写入（同一批写同一个文件只开关一次、只刷一次缓冲），空闲 30 秒才关句柄；队列有界（4096 条），满了直接丢弃并计数，绝不把 UI 线程堵在磁盘上。UI 线程只负责入队。退出前 `Shutdown(timeout)` 等在途写入收尾，不丢尾部记录；清空历史前先 `Drain`，避免刚算完的记录在删除后又落盘。
- `RetentionService` 在启动时按文件最后写入时间删除超过两周（`AppConstants.RetentionDays = 14`）的日志与历史文件；清理放在后台线程，不拖慢首屏；单个文件删不掉会跳过，不影响其余文件。

### 设置与持久化
- 设置窗口分「计算 / 显示 / 窗口 / 历史记录 / 快捷键 / 关于」六页，左侧导航切换。计算页含小数位数、默认角度单位、启动面板、精度策略；完整精度策略下小数位数禁用。
- 「关于」页说明本项目由 BSOD-MEMZ 的 EggyUI 计算器（易语言版）重构而来，列出重构覆盖的四点与工程信息（技术栈、引擎、MVVM、落盘位置、许可、仓库）；顶部显示应用名与对外发布版本（`AppConstants.ReleaseVersion = "1.0-rc1"`）并附程序集版本，底部说明原作者与许可；「查看项目源代码」按钮用系统默认浏览器打开发布仓库，地址取自 `AppConstants.RepositoryUrl`，打不开时提示手动访问。
- 编辑走独立副本（`Clone()`），点取消则丢弃副本并用原设置还原引擎，不污染运行中状态。
- `config.json` 放在 exe 同目录，便于绿色部署与查看；写入走临时文件 + 替换，进程中途退出不会留下半个 JSON；字段缺失、类型不匹配、越界或文件损坏时静默重置为默认值并回写，同时给一次性提示，保证"坏数据不会让应用起不来"。

### 窗口与菜单
- 窗口置顶、启动居中、记住窗口位置（关闭时写回坐标，覆盖居中设置）；若上次使用的显示器已断开、坐标落在所有屏幕之外，则回退居中，避免窗口"消失"。
- `NoResize` 不可缩放，但通过 `NativeMethods` 的源生成 P/Invoke（`LibraryImport` + `nint` + 限定 System32 搜索路径）补回最小化按钮。
- 菜单栏为浅色底黑字，与深色主界面形成对比；「查看」菜单的输入值 / 科学计算两项带对勾且互斥，勾选状态由视图模型单向推动，始终与实际面板一致。
- 「编辑」菜单的清除 / 退格与「帮助」菜单的错误报告同样走命令绑定；键盘区第四行的 `Set` 按钮是设置入口。
- 应用名称、窗口标题、源码仓库地址、配置与目录名等常量集中在 `AppConstants`，XAML 通过 `x:Static` 引用。

### 界面与交互
- 按键为 WPF 运行时矢量渲染：数字键常态 `#4B4B60` / 按下 `#81818F`；等号键用 `DrawingBrush` 画纵向黄色渐变底（色值取样自原项目 `button2.png`）再叠 `-45°` 两色斜纹条带，按下时在同一纹路上压一层 30% 黑（纹路保留、整体变暗），而不是像数字键那样整体换纯色；圆角统一由按钮模板 `Border.CornerRadius=8` 控制，不再加载任何按键贴图。显示屏边框仍由 `DrawingBrush` / `GeometryDrawing` 绘制，内屏底色一次成型。彻底摆脱"每次点击读磁盘 + 延迟 + 不释放"的资源问题，且天然高 DPI 友好。
- 侧栏模式图标作为嵌入资源经 Pack URI 引用，修复了图标不显示的问题；输入值 / 科学计算两种模式切换时同步调整画布高度与图标选中态。
- 完整键盘支持：数字键与小键盘、`+ - * /`、`.`、`Enter`（等于）、`Backspace`（退格）、`Esc / Delete`（清除）；快捷键页内置说明，科学函数键保持点击操作。
- 触摸与笔输入：在 Stylus 预览阶段接管按键，按触点 `Id` 独立记录，**多指可同时按住多个按钮**且各自显示按下态；抬起时触点仍在键上才触发 Click，滑出视为取消；同一按键被第二根手指按下会忽略。触摸不再产生提升出的幽灵鼠标与长按右键菜单，长按菜单 / 轻扫导航均已关闭；菜单与空白区域不拦截，系统控件行为不变。窗口失焦或触点被抢走时统一复位按下态。设置页滚动区域开启 `PanningMode=VerticalOnly`，可用手指拖动。
- 键盘焦点与点击焦点分离：按键 `Focusable=False`，点完不会抢走焦点导致后续键盘输入丢失。

### 异常兜底与错误报告
- 全局兜底：`App` 注册 `DispatcherUnhandledException`、`AppDomain.UnhandledException`、`TaskScheduler.UnobservedTaskException` 三个钩子，任一未处理异常都会写入 `ErrorReportService` 并弹出错误报告窗口，然后按场景决定继续运行还是退出，不会出现"界面无响应、用户不知道发生了什么"的情况。
- 错误报告窗口展示版本、时间、系统与 .NET 版本、程序与日志目录、本次错误（类型 / 消息 / 堆栈）、近期错误记录，末尾留一段「问题说明」提示用户补充出错前做了什么；「一键复制」把整份报告放进剪贴板，「打开日志目录」直接定位到 `Logs/`。「帮助 → 错误报告」可随时手动打开同一个窗口。
- 计算错误被明确排除在这套机制之外（见上文「计算引擎与错误处理」），既不会再弹一次兜底窗口，也不会污染错误报告的历史记录。

### 性能
- 启动与退出不做同步磁盘等待：保留期清理移入后台线程，退出时的写队列收尾有明确超时（`Shutdown(500ms)`），不再固定阻塞 2 秒。
- 历史页切页时才异步读盘（`LoadAllAsync`），并提示"正在读取历史…"，读盘期间界面照常响应。
- 历史列表启用虚拟化（`VirtualizationMode=Recycling`、像素滚动），千条记录也不会一次性创建全部条目。
- 日志与历史写入合并到单线程队列、常开句柄批量落盘，避免每次按键都触发一次文件打开 / 关闭。

### 工程规范
- `.editorconfig` 统一代码风格与少量分析器配置；采用 .NET 10 推荐写法（`LibraryImport`、`InvariantCulture`、集合表达式等）从源头消除分析器建议，正常构建 0 警告 0 错误。
- C# 侧简单类型显式声明、长复杂类型保留 `var`；引擎与视图模型分离，界面相关代码集中在 `MainWindow` / `SettingsWindow` / `ErrorReportWindow` 三个窗口。

## 项目结构

```
PidanUI-Calc/
├── LICENSE                        # AGPL v3 许可证
├── README.md
├── .editorconfig                  # 代码风格与分析器配置
├── .gitignore
├── PidanUI-Calculator.slnx        # 解决方案（.slnx，单项目）
└── PidanUI.Calculator/            # C# / WPF 主程序（net10.0-windows）
    ├── PidanUI.Calculator.csproj  # AssemblyName=PidanUI_Calculator
    ├── App.xaml / App.xaml.cs     # 全局画刷与按钮样式 / 启动清理、退出收尾、全局异常钩子
    ├── AppConstants.cs            # 应用名、窗口标题、发布版本号、仓库地址、文件名、目录名、保留天数
    ├── MainWindow.xaml / .cs      # 主界面、菜单、模式切换、键盘与窗口行为
    ├── SettingsWindow.xaml / .cs  # 六页设置界面与历史分组展示
    ├── ErrorReportWindow.xaml / .cs # 错误报告窗口
    ├── StylusInput.cs             # 触摸 / 笔输入与多指按下态管理
    ├── NativeMethods.cs           # Win32 P/Invoke 封装
    ├── AssemblyInfo.cs
    ├── Engine/                    # 计算引擎：CalculatorEngine、CalculationException、CalculatorTypes
    ├── Mvvm/                      # ObservableObject、RelayCommand、AsyncRelayCommand
    ├── ViewModels/                # MainViewModel、SettingsViewModel、HistoryGroupViewModel
    ├── Settings/                  # AppSettings、SettingsService（config.json 持久化）
    ├── Services/                  # 日志、历史存档、后台写盘队列、保留期清理、错误报告、对话框服务
    └── Assets/                    # 侧栏模式图标
```

## 构建与运行

需要 **.NET 10 SDK**，且界面为 WPF，仅支持 Windows。

```bash
# 在仓库根目录
dotnet build PidanUI-Calculator.slnx

# 运行界面
dotnet run --project PidanUI.Calculator/PidanUI.Calculator.csproj
```

构建产物为 `PidanUI.Calculator/bin/<Configuration>/net10.0-windows/PidanUI_Calculator.exe` 及程序依赖文件。首次启动会在 exe 同目录生成默认 `config.json`，运行过程中生成 `Logs/` 与 `Histories/` 目录。构建产物（`bin/`、`obj/`）与运行生成的日志、历史均已被 `.gitignore` 排除。

## 许可

本项目以 **GNU Affero General Public License v3.0** 发布，详见 `LICENSE`。原始 EggyUI 计算器由 BSOD-MEMZ 创作，本重构版保留其视觉设计思路，代码为独立重写。
