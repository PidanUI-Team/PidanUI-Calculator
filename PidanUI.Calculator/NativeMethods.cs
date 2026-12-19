using System;
using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace PidanUI.Calculator;

/// <summary>
/// Win32 系统 API 封装：集中管理本项目的所有 P/Invoke 调用与相关常量，
/// 使界面层无需直接触碰平台相关的系统接口。
/// 各 P/Invoke 限定系统 DLL 只从 System32 搜索，避免 DLL 劫持（CA5392）。
/// </summary>
internal static partial class NativeMethods
{
    // 窗口样式索引与标志位（供 Get/SetWindowLong 使用）
    private const int GwlStyle = -16;
    private const int WsMinimizeBox = 0x00020000;

    // 源生成 P/Invoke：编译时生成封送代码，避免运行时 DllImport 的反射式解析。
    // 仅传 nint/int，无需 StringMarshalling；SetLastError 供失败诊断。
    [LibraryImport("user32.dll", EntryPoint = "GetWindowLongW", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvStdcall)])]
    private static partial int GetWindowLong(nint hWnd, int nIndex);

    [LibraryImport("user32.dll", EntryPoint = "SetWindowLongW", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvStdcall)])]
    private static partial int SetWindowLong(nint hWnd, int nIndex, int dwNewLong);

    /// <summary>
    /// 为窗口补回最小化按钮，保留 NoResize 的不可缩放行为。
    /// SetWindowLong 返回原样式值，0 表示设置失败，记录 Win32 错误码供诊断。
    /// </summary>
    public static void EnableMinimizeButton(nint hWnd)
    {
        int previousStyle = GetWindowLong(hWnd, GwlStyle);
        int result = SetWindowLong(hWnd, GwlStyle, previousStyle | WsMinimizeBox);
        if (result == 0)
        {
            Debug.WriteLine($"SetWindowLong 未能启用最小化按钮，Win32 错误码：{Marshal.GetLastPInvokeError()}");
        }
    }
}
