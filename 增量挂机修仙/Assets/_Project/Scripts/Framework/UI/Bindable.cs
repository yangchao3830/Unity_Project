using System;
using System.Collections.Generic;

namespace Game.Framework.UI
{
    /// <summary>
    /// 可绑定值：值变化时通知订阅者。
    /// UI 层只订阅、不轮询，避免每帧扫描全部控件。
    ///
    /// 设计取舍：不做"自动推导"，只负责"变了就通知"，具体怎么刷新由 ViewModel 决定。
    /// </summary>
    public sealed class Bindable<T> : IDisposable
    {
        readonly List<Action<T>> _listeners = new List<Action<T>>(4);
        readonly IEqualityComparer<T> _comparer;
        T _value;

        public Bindable(T initialValue = default, IEqualityComparer<T> comparer = null)
        {
            _value = initialValue;
            _comparer = comparer ?? EqualityComparer<T>.Default;
        }

        public T Value
        {
            get => _value;
            set
            {
                // 值没变就不通知：数值每秒刷新多次，无谓的通知会把 UI 拖死
                if (_comparer.Equals(_value, value)) return;
                _value = value;
                Notify();
            }
        }

        /// <summary>订阅变化。返回的句柄 Dispose 即退订。</summary>
        public IDisposable Subscribe(Action<T> listener, bool invokeImmediately = false)
        {
            if (listener == null) throw new ArgumentNullException(nameof(listener));

            _listeners.Add(listener);
            if (invokeImmediately) listener(_value);
            return new Subscription(this, listener);
        }

        /// <summary>强制通知（例如货币值没变但显示格式变了）。</summary>
        public void Notify()
        {
            int count = _listeners.Count;
            for (int i = 0; i < count; i++) _listeners[i](_value);
        }

        public void Dispose() => _listeners.Clear();

        sealed class Subscription : IDisposable
        {
            Bindable<T> _owner;
            Action<T> _listener;

            public Subscription(Bindable<T> owner, Action<T> listener)
            {
                _owner = owner;
                _listener = listener;
            }

            public void Dispose()
            {
                if (_owner == null) return;
                _owner._listeners.Remove(_listener);
                _owner = null;
                _listener = null;
            }
        }
    }
}
