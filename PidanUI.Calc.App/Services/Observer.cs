using System;

namespace PidanUI.Calc.App.Services;

/// <summary>
/// 轻量 IObserver 适配器：把 Action&lt;T&gt; 包装成观察者，
/// 便于订阅 F# 引擎以 IObservable 形式暴露的事件。
/// </summary>
internal sealed class Observer<T> : IObserver<T>
{
    private readonly Action<T> _onNext;

    public Observer(Action<T> onNext) => _onNext = onNext;

    public void OnNext(T value) => _onNext(value);

    public void OnError(Exception error) { /* 事件源不会调用 */ }

    public void OnCompleted() { /* 事件源不会结束 */ }
}
