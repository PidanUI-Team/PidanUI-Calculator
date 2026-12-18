using System.ComponentModel;
using System.Runtime.CompilerServices;

namespace PidanUI.Calculator.Mvvm;

/// <summary>
/// 视图模型基类：提供 <see cref="PropertyChanged"/> 与"值变了才通知"的赋值助手，
/// 避免每次按键都让绑定重新求值、重新排版。
/// </summary>
internal abstract class ObservableObject : INotifyPropertyChanged
{
    public event PropertyChangedEventHandler? PropertyChanged;

    /// <summary>通知某个属性已变化。</summary>
    protected void OnPropertyChanged([CallerMemberName] string? propertyName = null) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));

    /// <summary>赋值并在值真的变化时通知，返回是否发生了变化。</summary>
    protected bool SetProperty<T>(ref T field, T value, [CallerMemberName] string? propertyName = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value))
        {
            return false;
        }

        field = value;
        OnPropertyChanged(propertyName);
        return true;
    }
}
