# AGENTS.md

本文件面向 AI 编码助理和贡献者。面向普通用户读者的项目介绍见 `README.md`。
改代码前先读本文件与 README 对应章节，不要凭记忆，也不要把同族项目（PidanUI 官网、EggyUI 各分支）的实现直接照搬过来。

## 项目定位

- .NET 10 + C# + WPF 桌面计算器，单项目 `PidanUI.Calculator`（`.slnx` 管理），目标 `net10.0-windows`，仅支持 Windows。
- 计算引擎 `PidanUI.Calculator.Engine` 位于 `Engine/`，界面层 MVVM、无计算逻辑。
- 许可 GPL v3（禁止商业用途）；仓库 `PidanUI-Team/PidanUI-Calculator`；发布版本写在 `AppConstants.ReleaseVersion`（当前 1.0-rc1，程序集 1.0.0.2）。

## 项目结构

```
PidanUI-Calc/
├── LICENSE                        # GPL v3 许可证
├── README.md
├── .editorconfig                  # 代码风格与分析器配置
├── .gitignore
├── PidanUI-Calculator.slnx        # 解决方案（.slnx，单项目）
└── PidanUI.Calculator/            # C# / WPF 主程序（net10.0-windows）
    ├── PidanUI.Calculator.csproj  # AssemblyName=PidanUI_Calculator
    ├── App.xaml / App.xaml.cs     # 全局画刷与按钮样式 / 启动清理、退出收尾、全局异常钩子
    ├── AppConstants.cs            # 应用名、窗口标题、发布版本号、仓库地址、文件名、目录名、保留天数
    ├── AboutSection.cs            # 「关于」页全部文案（标题、简介、重构覆盖、工程信息、页脚）
    ├── MainWindow.xaml / .cs      # 主界面、菜单、模式切换、键盘与窗口行为
    ├── SettingsWindow.xaml / .cs  # 六页设置界面与历史分组展示
    ├── ErrorReportWindow.xaml / .cs # 错误报告窗口
    ├── StylusInput.cs             # 触摸 / 笔输入与多指按下态管理
    ├── InputModality.cs           # 最后一次输入来自键盘还是指针（焦点环据此显隐）
    ├── NativeMethods.cs           # Win32 P/Invoke 封装
    ├── AssemblyInfo.cs
    ├── Engine/                    # 计算引擎：CalculatorEngine、CalculationException、CalculatorTypes
    ├── Mvvm/                      # ObservableObject、RelayCommand、AsyncRelayCommand
    ├── ViewModels/                # MainViewModel、SettingsViewModel、HistoryGroupViewModel
    ├── Settings/                  # AppSettings、SettingsService（config.json 持久化）
    ├── Services/                  # 日志、历史存档、后台写盘队列、保留期清理、错误报告、对话框服务
    └── Assets/                    # 侧栏模式图标
```

## 历史事实校准（反 AI 幻觉，写文案 / 注释 / 关于页时勿错）

- 本项目是 BSOD-MEMZ 的 EggyUI 计算器（易语言版）的独立重写：保留视觉设计，代码独立实现，不是逐行翻译。
- 「冷落的小情绪」与「冷域观者（ColdFieldObserver）」是**两个不同的人**，不是别名 / 马甲 / 前后用名：
  - 冷落的小情绪：EggyUI 后期核心开发者，主导易语言 → VB.NET / C#（.NET 8）→ .NET 10 的组件重构，2026-11-07 退出项目组。
  - 冷域观者：2026-10-05 起任 PidanUI 官网前端开发者，本仓库由其以 .NET 10 + C# + WPF 重写。
- EggyUI 萌芽于 2024-04（BSOD-MEMZ 为 EggyOS / PE 维护系统做 Shell 界面），1.0 于 2024-07-22 发布；2025-10-05 首次归档，其后裂变为 PidanUI。
- 易语言版与本仓库之间有一次失败的 VB.NET 过渡：2025-07-12「蛋仔计算器」（VB.NET + .NET 8 + WinForms），界面没跑通、设计器代码完好，本仓库的 WPF 骨架据此制作。工程仅在本地存档，**未单独发布**，不要写成发布过的版本。

## 原版问题清单（考古，改动时勿重蹈）

对照易语言源码 `窗口程序集_启动窗口` 逐子程序核对的结论：

- **状态管理**：6 个全局变量（`type` / `temp` / `keep` / `tempjiecheng` / `jiaodu` / `click`）承载全部状态，`temp` 一个变量兼作累加器、运算暂存与阶乘累乘；加减左右操作数写反，`8 - 3 - 2` 算出 `-7`；无优先级、无运算链概念。
- **按键命中**：每个键由「图片框 + 透明标签」两层叠成，事件挂在比键帽小的透明标签上，边缘「有图无事件」形成盲区；动作全绑「鼠标按下」，按下即结算、误触无法取消；高亮靠写死的 `延迟(100)` 阻塞界面。
- **资源处理**：每次点击重新读入两张贴图，图片对象从不释放，内存持续上涨；路径依赖 `取当前目录()`，从快捷方式拉起就缺图。
- **计算缺陷**：除零只弹框不复位；角度 / 弧度切换两分支都写 `jiaodu = 假`，永远回不到角度制；三角函数结果截断成文本再解析，精度逐级衰减；小数点、退格、阶乘、负数开方与 `tan(90°)` 均无合法性判定；键盘输入子程序只有一句 `调试输出`。
- **窗口与工程**：模式切换靠写死窗口高度 + 绝对坐标，内容易被裁；无 DPI 感知；单一窗口程序集 + 全局变量，无分层、无测试。

## 设计契约与不可变更约束

改动引擎或界面时，以下行为基线必须维持；破坏前先更新用例并重新比对。

**引擎结构**
- 引擎只依赖 BCL，不引用任何 WPF 类型；界面层无计算逻辑。
- 状态内聚在 `CalculatorEngine`，对外暴露 `Display` / `ErrorMessage` / `AngleUnit` / `DecimalPlaces` / `History` / `Snapshot` 与操作接口（`InputDigit`、`InputDecimalPoint`、`SetOperator`、`Equals`、`Backspace`、`Clear`、`ApplyScientific`、`ToggleAngleUnit`）。
- 枚举、快照、历史条目、精度策略均为编译期类型（`ArithmeticOperator`、`AngleUnit`、`ScientificFunction`、`PrecisionStrategy`、`HistoryEntry`、`CalculatorSnapshot`），杜绝字符串魔法值。
- 引擎通过 `HistoryEntryAdded`（`event Action<HistoryEntry>`）通知历史落盘，本身不依赖 IO。
- 行为基线：引擎最初以 F# 原型验证，74 个场景 / 143 行输出与 C# 实现逐字节一致后才下线 F# 工程。改引擎行为不得破坏这份基线。

**错误与状态**
- 算不出有效结果（除零、溢出、函数无定义、定义域越界）抛 `CalculationException`，抛出前已整理成错误态（显示 `Error`、清精确值、作废运算链），之后仍能接收下一次输入。
- 错误以异常而非返回值 / 布尔标志 / 回调上报，类型层面不可忽略；界面只在 `MainViewModel` 命令执行包装处接住，记为 WARN 并刷新显示。
- 三个全局异常钩子（`DispatcherUnhandledException`、`AppDomain.UnhandledException`、`TaskScheduler.UnobservedTaskException`）用 `IsCalculationError`（含 `AggregateException` 展开）判定：用户输入错误只记 WARN，不写错误报告、不弹兜底窗口。
- 错误态单一定义为 `_hasError`，与显示 `Error` 一一对应，统一入口 / 出口；错误态视为「尚未输入操作数」，科学函数不参与运算，历史不留 `+ = 0.00` 或 `= Error`。

**计算正确性**
- 连续 / 混合运算按左结合逐步结算，表达式 token 链完整；连按运算符替换末尾符号；`5 + =` 得 `5.00`（右操作数视为 0），不重复算左操作数；加减链后接乘除自动加括号。
- 退格删空当前操作数只摘掉该段、保留运算链。
- `tan` 在角度制 `90° + k·180°`、弧度制 `π/2 + k·π`，`cot` / `csc` 在 `k·180°`（弧度 `k·π`），`sec` 在 `90° + k·180°`（弧度 `π/2 + k·π`）无定义点直接 `Error`；负数开平方、0–170 之外的阶乘给明确错误。
- 浮点残差用格式化后字符串判断（`Math.Tan(π)` 的 `-0.00` 修正为 `0.00`，不误伤真实负值），科学计数法按 `E` 拆尾数同样处理。
- 数字输入最长 15 位；小数点在一个操作数里只允许一次；显示已有内容时按小数点才补 `.`，刚结算完从 `0.` 开始；阶乘、开方、小数位数都带上下界。

**显示与精度**
- 小数位数 0–10、千位分隔、科学计数法可选；开启科学计数后 |x| ≥ 1e6 或按当前位数显示会变成 0 的极小值自动切换，优先级高于千位分隔。
- 不论选项如何，|x| ≥ 2^53 都自动切科学计数，`FullPrecision` 策略除外。
- `Rounded`（默认，抹平 `0.1 + 0.2` 尾差）/ `FullPrecision` 两种策略。
- 显示值与参与运算的真实值分离：引擎写入显示的值留 `_exactDisplay` 原值，科学函数与链式运算取原值（`√2` 再 `x²` 得 `2.00`）；用户逐位编辑显示（数字 / 小数点 / 退格）时原值作废。
- 科学计数 / 千位分隔属显示层，退格遇到这类结果直接清回 `0`，不留 `1.00E` 中间态。

**科学计算面板**
- 三行十二键：`sin/cos/tan/cot`、`csc/sec/√/x²`、`DEG/|x|/π/n!`；`DEG` 兼作角度 / 弧度切换，是面板上唯一模式键。
- `π` 是常量不是函数：按下插入当前操作数，参与运算用完整双精度值，历史与表达式写 `π`（`sqr(π) = 9.87`）而非 `3.14159265358979`。
- 科学函数作用于当前显示值，已有待执行运算时作为右操作数并入链（如 `5 + sin(5)`），作单目运算写入历史（错误态不记录）。
- 两套面板的 `C / Bksp / =` 与数字键对齐同一网格；隐藏面板里的键 `Collapsed` 后退出 Tab 序列。

**历史 / 日志 / 设置**
- 历史按「时间 + 表达式 = 结果」记录，等号由展示层拼接、表达式本体不带等号；条数 1–500 可在设置页输入，可开关、可清空；每条同时以 JSON Lines 追加到 `Histories/yyyy-MM-dd.jsonl`，按天分组、列表虚拟化。
- 清空历史有二次确认，排空写队列与删文件都在线程池做；关闭「记录历史」时若已有存档先确认再清理；退出前 `Shutdown(timeout)` 收尾在途写入，清空前先 `Drain`。
- 写盘统一走 `FileWriteQueue` 后台单线程队列：句柄常开、按批写入、空闲 30 秒关闭；队列有界（4096 条），满了丢弃并计数，绝不堵 UI 线程。
- `Logs/yyyy-MM-dd.log` 按天记录启动 / 退出、模式切换、设置变更、计算错误与每条历史；新写入统一为不带 BOM 的 UTF-8。`RetentionService` 启动时删除超过 14 天（`AppConstants.RetentionDays`）的日志与历史，放后台线程。
- 设置窗口六页（计算 / 显示 / 窗口 / 历史记录 / 快捷键 / 关于）；编辑走独立副本（`Clone()`），取消则丢弃副本并用原设置还原引擎。`config.json` 放 exe 同目录，写入走临时文件 + 替换，字段缺失 / 类型错 / 越界 / 损坏时静默重置默认并回写，同时给一次性提示。

**窗口 / 菜单 / 交互**
- 窗口置顶、启动居中、记住位置（关闭时写回坐标）；坐标落在所有屏幕外则回退居中。`NoResize` 但通过 `NativeMethods` 源生成 P/Invoke（`LibraryImport` + `nint` + 限定 System32 搜索路径）补回最小化按钮。
- 菜单浅色底黑字；「查看」菜单输入值 / 科学计算两项带对勾且互斥，勾选由视图模型单向推动。应用名、标题、仓库地址、配置与目录名等常量集中在 `AppConstants`，XAML 用 `x:Static` 引用。
- 按键为 WPF 矢量渲染，不加载贴图：一键一控件，命中区 = 可见区；圆角由按钮模板 `Border.CornerRadius=8` 控制；数字键常态 `#4B4B60` / 按下 `#81818F`，等号键 `DrawingBrush` 黄底斜纹 + `-45°` 条带、按下压 30% 黑。显示屏边框由 `DrawingBrush` / `GeometryDrawing` 绘制，内屏 `#676794`。
- 按下态跟真实按压走：鼠标用模板 `IsPressed` 触发器，触笔 / 触摸按触点生命周期高亮，抬起结算、滑出取消，不用 `延迟(100)`。
- 画布宽 485 与原版对齐，`Viewbox` 等比缩放，高度按模式内容算（输入值 370 / 科学 310），`SizeToContent=Height`，高 DPI 矢量重绘。
- 触摸 / 笔在 Stylus 预览阶段接管，按触点 `Id` 独立记录，多指可同时按住多键；抬起时触点仍在键上才触发 Click，滑出取消；同键被第二指按下忽略；关闭幽灵鼠标与长按右键菜单，滚动区 `PanningMode=VerticalOnly`。
- 触点抬起走 `ButtonBase.OnClick` 两步：先广播 `Click` 路由事件，再执行 `Command`。只 raise 事件不会触发命令绑定，界面按键全靠命令驱动，漏掉第二步就「点得下去、算盘不动」。
- 焦点环只在键盘导航时出现：`App` 在输入管线记录最后一次输入模态，鼠标 / 触笔点出的焦点不画环。`Button` 只消费空格，数字、运算符、`Enter`、`Backspace`、`Esc` 仍冒泡到窗口交给视图模型。

**异常兜底**
- 三个全局钩子捕获未处理异常，写入 `ErrorReportService` 并弹错误报告窗口，按场景决定继续或退出。报告含版本、时间、系统与 .NET 版本、程序与日志目录、本次错误（类型 / 消息 / 堆栈）、近期记录，支持一键复制与打开日志目录；「帮助 → 错误报告」可手动打开同一窗口。

## 工作流

- 不要直接向 `master` 分支提交更改，需要新建分支提交更改（如果当前工作分支不是 `master`，则在当前工作分支提交），`master` 分支一律只接受 PR 合并。
- 中文提交信息，带 `feat:` / `fix:` / `style:` / `refactor:` / `chore:` / `docs:` 前缀；正文写「为什么这么做、影响面是什么」，不复述 diff；不要用反引号包代码片段。
- 用 `git add <具体文件>`，不要把无关改动混进提交。
- 改完必须验证：`dotnet build PidanUI-Calculator.slnx` **零错误零警告**，这是发版前唯一的构建校验；每个提交都要能独立构建通过。
- 注释用中文、`// ====` 分节横幅，只解释「为什么」，不复述代码；简单类型显式声明，长复杂类型保留 `var`。
- 界面相关代码集中在 `MainWindow` / `SettingsWindow` / `ErrorReportWindow` 三个窗口；引擎与视图模型分离。
