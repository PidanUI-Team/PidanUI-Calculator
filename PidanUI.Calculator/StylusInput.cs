using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Media3D;

namespace PidanUI.Calculator;

/// <summary>
/// 触摸与笔输入支持。WPF 默认把触摸提升成单点鼠标事件：多根手指同时按住不同按键时只有第一根生效，
/// 触摸还会留下幽灵鼠标位置，长按则弹出右键菜单。这里在 Stylus 预览阶段（笔与触摸的共同入口）接管按键：
/// 每个触点独立记录、独立显示按下态，抬起时触点仍在键上才算一次点击（滑出按键视为取消，与鼠标一致）。
/// 空白区域与菜单不拦截，触摸照常提升为鼠标事件，菜单、下拉框等系统控件行为不变。
/// </summary>
internal static class StylusInput
{
    /// <summary>各触点当前按住的按键：触点 Id → 按键，多点触控下逐个记录，互不干扰。</summary>
    private static readonly Dictionary<int, Button> PressedButtons = [];

    /// <summary>按键按下态画刷，Enable 时从 App.xaml 的 KeyPressedBrush 取。</summary>
    private static Brush pressedBrush = Brushes.Gray;

    /// <summary>为窗口启用触摸/笔支持；窗口内所有按键共用同一套规则。</summary>
    public static void Enable(Window window)
    {
        // 计算器用不到长按菜单、轻扫导航，全部关闭以免误操作（触控水波纹在 Win10/Win11可能关不掉）
        Stylus.SetIsPressAndHoldEnabled(window, false);
        Stylus.SetIsFlicksEnabled(window, false);

        // 优先用主题里的按下态画刷；资源缺失时保留上一次取到的值
        if (window.TryFindResource("KeyPressedBrush") is Brush brush)
        {
            pressedBrush = brush;
        }

        // 必须用预览阶段：按钮自身的触摸逻辑也挂在 Stylus 上，先一步处理才能避免重复触发
        window.PreviewStylusDown += OnStylusDown;
        window.PreviewStylusMove += OnStylusMove;
        window.PreviewStylusUp += OnStylusUp;
        // 触点被系统或其他元素抢走时兜底清掉按下态，避免按键一直高亮
        window.AddHandler(UIElement.LostStylusCaptureEvent, new StylusEventHandler(OnLostStylusCapture), handledEventsToo: true);
        // 窗口失去激活（切到别的程序、弹出模态设置窗）时触摸链可能中断，统一复位
        window.Deactivated += (_, _) => ReleaseAll();
    }

    // ==== 触点事件 // 框架保证 e 非 null，不做参数校验

    private static void OnStylusDown(object? sender, StylusEventArgs e)
    {
        if (sender is not Window window)
        {
            return;
        }

        Button? button = FindButton(window, e.GetPosition(window));
        if (button is null || !button.IsEnabled)
        {
            return;
        }

        // 命中按键就吃掉这次输入，阻止按钮自己再按一遍（否则同一手势会触发两次）
        e.Handled = true;
        if (PressedButtons.ContainsValue(button))
        {
            // 该键已被另一根手指按住，忽略新增触点，抬起时也不会重复触发
            return;
        }

        // 同一触点 Id 若还有上次没收到抬起的残留记录，先按取消处理，避免旧按键一直高亮
        int id = e.StylusDevice.Id;
        if (PressedButtons.Remove(id, out Button? stale))
        {
            SetPressed(stale, false);
        }

        PressedButtons[id] = button;
        SetPressed(button, true);
    }

    private static void OnStylusMove(object? sender, StylusEventArgs e)
    {
        if (!PressedButtons.TryGetValue(e.StylusDevice.Id, out Button? button))
        {
            return;
        }

        e.Handled = true;
        SetPressed(button, IsOnButton(button, e));
    }

    private static void OnStylusUp(object? sender, StylusEventArgs e)
    {
        if (!PressedButtons.Remove(e.StylusDevice.Id, out Button? button))
        {
            return;
        }

        e.Handled = true;
        bool inside = IsOnButton(button, e);
        SetPressed(button, false);
        // 先释放触点再触发 Click：处理器里可能弹出模态窗口（设置、消息框），别让触点卡在旧窗口上
        e.StylusDevice.Capture(null);

        if (inside)
        {
            // 触发按钮的点击，与鼠标点击、键盘输入共用同一批处理器
            Click(button);
        }
    }

    /// <summary>
    /// 等价于 ButtonBase.OnClick 的公开做法：先广播 Click 路由事件，再执行 Command。
    /// 只 RaiseEvent(ClickEvent) 是不够的——命令是在 OnClick 里单独发起的，
    /// 界面上的按键全部靠 Command 绑定干活，漏掉这一步就会"点了没反应"。
    /// </summary>
    private static void Click(Button button)
    {
        button.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent, button));

        ICommand? command = button.Command;
        object? parameter = button.CommandParameter;
        if (command is not null && command.CanExecute(parameter))
        {
            command.Execute(parameter);
        }
    }

    private static void OnLostStylusCapture(object? sender, StylusEventArgs e)
    {
        if (PressedButtons.Remove(e.StylusDevice.Id, out Button? button))
        {
            SetPressed(button, false);
        }
    }

    /// <summary>复位所有按下态。用于触摸链被系统打断、收不到抬起事件的场景。</summary>
    private static void ReleaseAll()
    {
        foreach (Button button in PressedButtons.Values)
        {
            SetPressed(button, false);
        }
        PressedButtons.Clear();
    }

    // ==== 辅助

    /// <summary>按触点位置找到命中的按键：从命中元素沿逻辑/可视树上溯，按键之间的空隙返回 null。</summary>
    private static Button? FindButton(Window window, Point position)
    {
        DependencyObject? hit = window.InputHitTest(position) as DependencyObject;
        while (hit is not null)
        {
            if (hit is Button button)
            {
                return button;
            }

            // 命中文字内容（菜单项的 Run、AccessText 等）时不是 Visual，不能交给 VisualTreeHelper
            hit = hit switch
            {
                Visual or Visual3D => VisualTreeHelper.GetParent(hit),
                FrameworkContentElement content => ContentOperations.GetParent(content) ?? content.Parent,
                _ => null
            };
        }
        return null;
    }

    /// <summary>触点是否仍在按键范围内（Viewbox 缩放后的坐标已由 GetPosition 换算到按键本地）。</summary>
    private static bool IsOnButton(Button button, StylusEventArgs e)
    {
        Point position = e.GetPosition(button);
        return position.X >= 0 && position.Y >= 0
            && position.X <= button.ActualWidth && position.Y <= button.ActualHeight;
    }

    /// <summary>
    /// 切换按下态。等号键的按下态是模板里的一层压暗遮罩（换底色会把斜纹盖住），
    /// 有遮罩就按遮罩走，其余按键换 Background 本地值，清除后回到样式里的常态底色。
    /// </summary>
    private static void SetPressed(Button button, bool pressed)
    {
        if (button.Template?.FindName("Part_PressedOverlay", button) is Border overlay)
        {
            Visibility target = pressed ? Visibility.Visible : Visibility.Collapsed;
            if (overlay.Visibility != target)
            {
                overlay.Visibility = target;
            }

            return;
        }

        // 手指移动会连续触发 Move，状态没变就不重复写属性，避免无谓的重绘
        bool highlighted = button.ReadLocalValue(Control.BackgroundProperty) != DependencyProperty.UnsetValue;
        if (pressed == highlighted)
        {
            return;
        }

        if (pressed)
        {
            button.Background = pressedBrush;
        }
        else
        {
            button.ClearValue(Control.BackgroundProperty);
        }
    }
}
