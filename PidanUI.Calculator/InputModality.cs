using System.Windows;
using System.Windows.Input;

namespace PidanUI.Calculator;

/// <summary>
/// 记录"最后一次输入来自键盘还是指针"，供焦点环模板使用。
///
/// WPF 的 <c>IsKeyboardFocused</c> 不区分焦点是怎么来的：鼠标点一下按键，焦点落上去，
/// 焦点环就跟着出现，看起来像"这个键被选中了"。视觉上只在 Tab / 键盘导航时才该有提示，
/// 所以这里用一个继承式附加属性记录输入模态，窗口上设置一次，树里的按键模板都能读到。
/// </summary>
public static class InputModality
{
    /// <summary>当前是否处于"键盘操作"模式。默认 false（刚启动、纯鼠标使用时都不显示焦点环）。</summary>
    public static readonly DependencyProperty KeyboardModeProperty =
        DependencyProperty.RegisterAttached(
            "KeyboardMode",
            typeof(bool),
            typeof(InputModality),
            new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.Inherits));

    public static void SetKeyboardMode(DependencyObject element, bool value) =>
        element.SetValue(KeyboardModeProperty, value);

    public static bool GetKeyboardMode(DependencyObject element) =>
        (bool)element.GetValue(KeyboardModeProperty);

    /// <summary>挂到全局输入管线上：键盘输入切到键盘模式，鼠标 / 笔 / 触摸输入切回来。</summary>
    public static void Attach()
    {
        InputManager.Current.PreProcessInput += OnPreProcessInput;
    }

    /// <summary>
    /// 只对"按下 / 抬起"这类一次性输入切换模态：鼠标移动、悬停不该把焦点环抹掉，
    /// 否则一只手放在鼠标上、另一只手按 Tab 时焦点环会闪。
    /// </summary>
    private static void OnPreProcessInput(object sender, PreProcessInputEventArgs e)
    {
        bool? keyboardMode = e.StagingItem.Input switch
        {
            KeyEventArgs => true,
            MouseButtonEventArgs => false,
            StylusButtonEventArgs => false,
            _ => null,
        };

        if (keyboardMode is not bool mode)
        {
            return;
        }

        // 只改值真正变化的窗口，避免每次按键都触发整棵树的属性通知
        foreach (Window window in Application.Current.Windows)
        {
            if (GetKeyboardMode(window) != mode)
            {
                SetKeyboardMode(window, mode);
            }
        }
    }
}
