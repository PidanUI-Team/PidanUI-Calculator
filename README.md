# PidanUI 计算器

一款基于 **.NET 10 + F# + WPF** 的蛋仔风格桌面计算器，保留原版视觉设计，重写了全部计算逻辑与工程结构。

- 计算核心：`PidanUI.Calc.Core`（F#，无界面依赖的状态机）
- 界面层：`PidanUI.Calc.App`（C# / WPF）
- 许可：AGPL v3（见 `LICENSE-CalcWindow`）
- 仓库：`PidanUI-Team/PidanUI-Calculator`

## 项目背景

本项目是 **BSOD-MEMZ 的 EggyUI 计算器**（易语言版，原始代码见 `D:\TestProject\EggyUI计算器易语言代码.txt`）的彻底重构版。它不是简单的代码翻译，而是把原版"能用就行"的草莽实现，迁移到 PidanUI 现代工程规范下的重写。

理解这次重构的必要性，需要放回 EggyUI 的历史脉络（详见 `D:\TestProject\ttstest\eggyuihistory.md` 与 `D:\TestProject\pidanui-memory.md`）：

- EggyUI 萌芽于 2024 年 BSOD-MEMZ 为 EggyOS（PE 维护系统）做的 Shell 界面，1.0（2024-07-22）起大量使用**易语言**。易语言带来兼容性优势的同时，也埋下技术债务：杀毒软件误报、高 DPI 模糊、英文系统乱码、资源缺乏释放机制。
- 历史文档中反复出现的同一类问题——`读入文件()` 加载贴图无释放、外部批处理驱动功能、无错误处理、退出方式不安全——在 EggyUI 计算器里几乎原样复现。
- 2025 年起，核心开发者"冷落的小情绪"推动技术栈从易语言 → VB.NET（.NET 8）→ C#（.NET）→ .NET 10 迁移，并形成"用真实代码与工程规范对抗技术债"的路线。2026 年 PidanUI 接棒后，这一路线延续为 WPF 组件重构与严格的分支 / PR 审核机制。本仓库即这条路线在计算器等辅助组件上的延续，由冷域观者（ColdFieldObserver）以 .NET 10 + F# + WPF 完成重写。

> 人物辨析：`冷落的小情绪` 与 `冷域观者` 是两个独立的人，非同一人的马甲。前者主导 EggyUI 后期的 .NET 重构，自 2026-11-07 起退出；后者自 2026-10-05 起负责 PidanUI 官网前端，并接管本计算器重构与官网维护。

## 原项目存在的问题

对照易语言源码，原版问题集中在状态管理、资源处理、计算正确性与工程规范四方面：

**状态管理**
- 计算状态散落在 6 个全局变量里（`type`、`temp`、`keep`、`tempjiecheng`、`jiaodu`、`click`），界面与逻辑强耦合，任何一处按键都能随意改写全局状态。
- 运算符处理把中间结果反复塞进同一个 `temp`：加法写 `temp = 到数值(标题) + temp`，减法写 `temp = 到数值(标题) - temp`，等号里又按 `type` 再算一次。操作数顺序前后不一致，连续运算、混合运算和减法链都会得到错误结果，也没有运算符优先级概念。

**资源与部署**
- 每个按键事件都执行 `图片框.图片 = 读入文件(取当前目录() + "\artwork\buttom_d.png")` → `延迟(100)` → 再读回常态图。每次点击都重新从磁盘读取图片、阻塞 UI 100ms，且旧图片对象从不释放，长时间使用内存持续上涨——与历史文档记载的 Rainmeter 组件内存泄漏是同一个病根。
- 强依赖外部 `artwork\*.png` 相对路径，部署时缺目录就白屏；`支持库 iext / spec` 也是额外依赖。

**计算与交互缺陷**
- 除数为 0 时先弹"除数不能为0"信息框，随后仍继续执行除法，错误未被真正拦截。
- 角度/弧度切换有 Bug：`click % 2 = 0` 分支里仍写 `jiaodu = 假`，导致永远切不回角度制，三角函数结果长期按弧度计算。
- 键盘输入子程序 `__启动窗口_按下某键` 只调用 `调试输出("1")`，是个空壳，物理键盘完全无法输入。
- 阶乘用全局 `temp` 当循环变量，污染计算状态；负数、小数、过大值缺少可靠边界处理。
- tan 在无定义角度会返回 `1.6e16` 这类伪有限大数，而不是报错。
- 没有表达式、没有历史记录、没有小数位配置持久化（`keep` 仅存内存）。

**工程规范**
- 单一窗口程序集 + 全局变量，无分层、无测试、无版本控制，完全依赖"闭门造车"式维护，正是 PidanUI 力图摒弃的草莽作风。

## 重构改进与特性

**架构分层**
- `PidanUI.Calc.Core`（F#）实现纯计算状态机 `CalculatorEngine`，所有状态内聚在引擎实例中，对外只暴露 `Display` / `History` / `Snapshot` 与操作接口；界面层完全无计算逻辑，只负责按键映射与显示同步。
- 枚举、快照、历史条目、精度策略均为编译期类型（`ArithmeticOperator`、`AngleUnit`、`ScientificFunction`、`PrecisionStrategy`、`HistoryEntry`），供 C# 直接绑定，杜绝字符串魔法值。
- 独立的 `PidanUI.Calc.App`（C# / WPF）项目，Solution 用 `.slnx` 管理，两个项目职责清晰。

**计算正确性**
- 连续运算 / 混合运算正确累计，`a + b + c` 按左结合逐步结算，表达式 token 链完整保留。
- 除数为 0 返回错误态而非 Infinity；tan 在角度制 `90° + k·180°`、弧度制 `π/2 + k·π` 直接判定无定义并显示 `Error`；负数开平方、0–170 之外的阶乘均给出明确错误。
- 浮点残差归一化：`Math.Tan(π)` 等产生的 `-0.00` 自动修正为 `0.00`，用格式化后字符串判断，不误伤真实负值。
- 非有限数（NaN / Infinity）统一显示为 `Error`，下一次数字输入自动复位，不会让界面崩溃。

**显示与精度**
- 小数位数 0–10 可配置；千位分隔符、科学计数法（|x| ≥ 1e6 或 < 1e-6 自动切换，优先级高于千位分隔）可选。
- 两种精度策略：`Rounded` 四舍五入抹平 `0.1 + 0.2` 类尾差（默认），`FullPrecision` 输出真实浮点值便于排查精度问题。

**历史记录**
- 按"时间 + 表达式 = 结果"记录，含时间戳；条数 1–500 可配置，可开关、可一键清空；关闭时同步清空已有数据，避免残留。

**设置与持久化**
- 设置窗口分「计算 / 显示 / 窗口 / 历史记录 / 快捷键」五页。编辑走独立副本（`Clone()`），点取消则丢弃副本并用原设置还原引擎，不污染运行中状态。
- `config.json` 放在 exe 同目录，便于绿色部署与查看；字段缺失、类型不匹配、越界或文件损坏时静默重置为默认值并回写，同时给一次性提示，保证"坏数据不会让应用起不来"。
- 窗口行为：窗口置顶、启动居中、记住窗口位置（关闭时写回坐标，覆盖居中设置）。

**界面与交互**
- 按键与显示屏改为 WPF 运行时矢量渲染（`DrawingBrush` / `GeometryDrawing` 圆角矩形），配色取样自原设计贴图；仅等号键保留原 `button2.png`。彻底摆脱"每次点击读磁盘 + 延迟 + 不释放"的资源问题，且天然高 DPI 友好。
- 侧栏模式图标作为嵌入资源经 Pack URI 引用，修复了图标不显示的问题；输入值 / 科学计算两种模式切换时同步调整画布高度与图标选中态。
- 完整键盘支持：数字键与小键盘、`+ - * /`、`.`、`Enter`（等于）、`Backspace`（退格）、`Esc / Delete`（清除）；快捷键页内置说明，原设计未分配的科学函数键保持点击操作。
- 菜单改为浅色底黑字，与深色主界面形成清晰对比；应用名称、窗口标题、配置文件名等常量集中在 `AppConstants`，XAML 通过 `x:Static` 引用。

## 项目结构

```
PidanUI-Calc/
├── LICENSE-CalcWindow          # AGPL v3 许可证
├── PidanUI-Calc.slnx           # 解决方案（.slnx）
└── src/
    ├── PidanUI.Calc.Core/      # F# 纯计算核心（net10.0）
    │   ├── CalculatorTypes.fs  # 枚举、快照、历史条目、精度策略
    │   └── CalculatorEngine.fs # 计算状态机
    └── PidanUI.Calc.App/       # C# / WPF 界面（net10.0-windows）
        ├── App.xaml / App.xaml.cs
        ├── AppConstants.cs
        ├── MainWindow.xaml / MainWindow.xaml.cs
        ├── SettingsWindow.xaml / SettingsWindow.xaml.cs
        ├── Settings/           # AppSettings、SettingsService（config.json 持久化）
        └── Assets/             # 侧栏图标与等号键贴图
```

## 构建与运行

需要 **.NET 10 SDK**，且界面项目为 WPF，仅支持 Windows。

```bash
# 在仓库根目录
dotnet build PidanUI-Calc.slnx

# 运行界面
dotnet run --project src/PidanUI.Calc.App/PidanUI.Calc.App.csproj
```

首次启动会在 exe 同目录生成默认 `config.json`。构建产物（`bin/`、`obj/`）已被 `.gitignore` 排除。

## 许可

本项目以 **GNU Affero General Public License v3.0** 发布，详见 `LICENSE-CalcWindow`。原始 EggyUI 计算器由 BSOD-MEMZ 创作，本重构版保留其视觉设计思路，代码为独立重写。
