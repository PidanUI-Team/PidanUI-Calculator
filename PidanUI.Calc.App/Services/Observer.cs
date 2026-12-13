using System;

namespace PidanUI.Calc.App.Services;

/// <summary>
/// 轻量 IObserver 适配器：把 Action&lt;T&gt; 包装成观察者，
/// 便于订阅 F# 引擎以 IObservable 形式暴露的事件。
/// </summary>
internal sealed class Observer<T>(Action<T> onNext) : IObserver<T>
{
    public void OnNext(T value) => onNext(value);

    public void OnError(Exception error) { /* 事件源不会调用 */ }

    public void OnCompleted() { /* 事件源不会结束 */ }
}
