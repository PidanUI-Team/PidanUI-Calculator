# PidanUI 计算器

一款基于 **.NET 10 + C# + WPF** 的蛋仔风格桌面计算器。它保留原版（BSOD-MEMZ 的 EggyUI 计算器，易语言版）的视觉设计，重写了全部计算逻辑与工程结构。当前版本 **1.0-rc1**（程序集版本 1.0.0.2，见「关于」页）。

- 计算引擎：`PidanUI.Calculator.Engine`（C#，无界面依赖的状态机）
- 界面层：`PidanUI.Calculator`（C# / WPF，MVVM）
- 输出：框架依赖发布，配置写在 exe 同目录，不写注册表
- 许可：AGPL v3（见 `LICENSE`）
- 仓库：`PidanUI-Team/PidanUI-Calculator`

## 项目背景

EggyUI 萌芽于 2024 年 4 月，最初是 BSOD-MEMZ 为 EggyOS（PE 维护系统）做的 Shell 界面；1.0（2024-07-22）起大量使用易语言。易语言带来兼容性好处，也留下技术债：杀软误报、高 DPI 模糊、英文系统乱码、资源缺乏释放。历史文档里反复出现的「贴图读入不释放、外部批处理驱动功能、无错误处理、退出方式不安全」等问题，在易语言版计算器里几乎原样复现。

2025 年起，核心开发者「冷落的小情绪」推动技术栈从易语言 → VB.NET / C#（.NET 8）→ .NET 10 迁移，确立了「用现代技术栈与工程规范对抗技术债」的路线；2026 年 PidanUI 接棒后延续为 WPF 组件重构。本仓库是这条路线在计算器上的延续，由冷域观者（ColdFieldObserver）以 .NET 10 + C# + WPF 重写——不是代码翻译，而是照着同一份视觉设计做的独立实现。

易语言版与本仓库之间还有一次没能跑通的过渡：2025-07-12，「冷落的小情绪」曾用 VB.NET（.NET 8 + WinForms）把易语言版整体搬到 .NET，工程名「蛋仔计算器」。这次界面实现失败、设计器代码却完好，随后被放弃；本仓库的 WPF 重写正是照着那份设计器代码做的（画布尺寸、四组配色、贴图等界面骨架都来自它），计算逻辑则按新的行为基线独立重写。工程保存在本地存档，未单独发布。

## 原版存在的问题

对照易语言源码逐个子程序核对，问题集中在：

- **状态管理**：6 个全局变量（`type`、`temp`、`keep`、`tempjiecheng`、`jiaodu`、`click`）承载全部计算状态，`temp` 一个变量兼作累加器、运算暂存与阶乘累乘；加减的左右操作数还写反，`8 - 3 - 2` 会算出 `-7`，既没有优先级也没有运算链概念。
- **按键命中**：每个键由「图片框 + 透明标签」两层叠成，事件挂在比键帽小的透明标签上，边缘一圈「有图无事件」，形成按键盲区；动作全绑「鼠标按下」，按下即结算、误触无法取消；高亮靠写死的 `延迟(100)` 阻塞界面。
- **资源处理**：每次点击都重新读入两张贴图，图片对象从不释放，内存持续上涨；路径依赖 `取当前目录()`，从快捷方式拉起就缺图。
- **计算缺陷**：除零只弹框、不复位；角度 / 弧度切换的两个分支都写 `jiaodu = 假`，永远回不到角度制；三角函数结果被截断成文本再解析，精度逐级衰减；小数点、退格、阶乘、负数开方与 `tan(90°)` 均无合法性判定；键盘输入子程序只有一句 `调试输出`。
- **窗口与工程**：模式切换靠写死窗口高度 + 绝对坐标，内容易被裁；无 DPI 感知；单一窗口程序集 + 全局变量，无分层、无测试。

## 重构特性

**架构**
- 单项目 `PidanUI.Calculator`（`.slnx` 管理）；计算引擎位于 `Engine/`，只依赖 BCL、不引用 WPF，界面层无计算逻辑。
- 状态内聚在 `CalculatorEngine`，对外暴露 `Display` / `History` / `Snapshot` 等属性与操作接口；运算符、角度单位、科学函数、精度策略、历史条目均为编译期类型。
- 引擎最初用 F# 原型验证行为，与 C# 实现跑同一份 74 场景用例、输出逐字节一致后下线 F# 工程。

**计算与正确性**
- 连续 / 混合运算按左结合逐步结算，表达式 token 链完整；连按运算符替换末尾符号；历史里的表达式与结果自洽（链式运算自动补括号）。
- 除零、溢出、函数无定义、定义域越界统一抛 `CalculationException` 进入错误态（显示 `Error`），错误统一入口 / 出口，之后仍可正常输入；这类用户输入错误不触发全局异常钩子。
- 三角函数在角度 / 弧度各自的无定义点、负数开方、0–170 之外的阶乘均给出明确错误；浮点残差（如 `-0.00`）归一化；数字最长 15 位，小数点、退格、阶乘都做合法性校验。

**显示与精度**
- 小数位数 0–10、千位分隔、科学计数法可选；|x| ≥ 2^53 自动切科学计数，避免大数展开成数百字符。
- `Rounded`（默认，抹平尾差）/ `FullPrecision` 两种策略；显示值与参与运算的真实值分离，避免 `1 ÷ 3` 再乘 3 丢精度。

**科学计算面板**
- 三行十二键：`sin/cos/tan/cot`、`csc/sec/√/x²`、`DEG/|x|/π/n!`；`DEG` 兼作角度 / 弧度切换。
- `π` 作常量插入、参与运算用完整双精度值；科学函数作用于当前显示值，可并入运算链并写入历史。

**历史、日志与设置**
- 历史按「时间 + 表达式 = 结果」记录，条数 1–500 可配、可开关 / 清空，按天追加到 `Histories/yyyy-MM-dd.jsonl`，重启后可查看、列表虚拟化。
- 日志按天写入 `Logs/yyyy-MM-dd.log`；写盘走后台单线程队列（常开句柄、批量落盘、空闲 30 秒关闭），退出前收尾不丢记录；启动时清理超过 14 天的日志与历史。
- 设置窗口分「计算 / 显示 / 窗口 / 历史记录 / 快捷键 / 关于」六页；`config.json` 置于 exe 同目录，写入走临时文件 + 替换，坏数据静默重置为默认。

**界面与交互**
- 按键为 WPF 矢量渲染，不再加载贴图：一键一控件，命中区与可见区为同一矩形，消除原版盲区；按下态跟随真实按压（触笔按触点生命周期、抬起结算、滑出取消）。
- 画布宽 485 与原版对齐，`Viewbox` 等比缩放、窗口高度由内容计算；高 DPI 下矢量重绘，不做位图拉伸。
- 完整键盘支持（数字、`+ - * /`、`.`、`Enter`、`Esc/Delete`）；多指可同时按住多键；Tab 导航与焦点环（仅键盘导航时显示）。

**异常兜底**
- `App` 注册三个全局异常钩子，未处理异常写入错误报告并弹窗；错误报告窗口展示版本、时间、环境与近期错误，可一键复制、打开日志目录。计算错误被明确排除在外，不会二次弹窗或污染报告。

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
