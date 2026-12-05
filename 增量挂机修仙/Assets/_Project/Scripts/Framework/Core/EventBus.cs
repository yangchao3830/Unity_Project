using System;
using System.Collections.Generic;
using UnityEngine;

namespace Game.Framework.Core
{
    /// <summary>
    /// 强类型事件总线实现。
    ///
    /// 设计要点（都是为小游戏 WebGL 的性能与稳定性服务的）：
    /// 1. 每种事件类型一个独立通道，Publish 只做一次字典查找 + 一次泛型转换，不装箱；
    /// 2. 派发过程零分配 —— 不调用 GetInvocationList、不建闭包，可以在每帧调用；
    /// 3. 回调里订阅/退订不会打乱当前这轮遍历：新增的订阅本轮不生效，退订延后到本轮结束后执行；
    /// 4. 单个回调抛异常不会中断其余回调，异常交给 ErrorHandler 记录。
    /// </summary>
    public sealed class EventBus : IEventBus
    {
        /// <summary>非泛型通道接口，让字典可以统一保存不同类型的通道。</summary>
        interface IChannel
        {
            void RemoveDeferred(Delegate handler);
            void FlushPendingRemovals();
        }

        /// <summary>某个事件类型的所有订阅者。</summary>
        sealed class Channel<T> : IChannel
        {
            public readonly List<Action<T>> Handlers = new List<Action<T>>(4);
            readonly List<Action<T>> _pendingRemovals = new List<Action<T>>(2);

            public void RemoveDeferred(Delegate handler) => _pendingRemovals.Add((Action<T>)handler);

            public void FlushPendingRemovals()
            {
                if (_pendingRemovals.Count == 0) return;
                for (int i = 0; i < _pendingRemovals.Count; i++) Handlers.Remove(_pendingRemovals[i]);
                _pendingRemovals.Clear();
            }
        }

        readonly Dictionary<Type, IChannel> _channels = new Dictionary<Type, IChannel>(16);

        /// <summary>派发深度，>0 表示正在派发事件（嵌套派发也计入）。</summary>
        int _dispatchDepth;

        /// <summary>回调异常的兜底处理，默认打到 Console；测试或线上可替换成上报。</summary>
        public Action<Exception> ErrorHandler { get; set; } = Debug.LogException;

        public IDisposable Subscribe<T>(Action<T> handler)
        {
            if (handler == null) throw new ArgumentNullException(nameof(handler));

            var type = typeof(T);
            if (!_channels.TryGetValue(type, out var channel))
            {
                channel = new Channel<T>();
                _channels[type] = channel;
            }

            ((Channel<T>)channel).Handlers.Add(handler);

            // 返回订阅句柄：调用方 Dispose 就退订，避免面板反复开关后回调堆积
            return new Subscription<T>(this, handler);
        }

        public void Unsubscribe<T>(Action<T> handler)
        {
            if (handler == null) return;
            if (!_channels.TryGetValue(typeof(T), out var channel)) return;

            if (_dispatchDepth > 0) channel.RemoveDeferred(handler);   // 正在派发，延后处理
            else ((Channel<T>)channel).Handlers.Remove(handler);
        }

        public void Publish<T>(T evt)
        {
            if (!_channels.TryGetValue(typeof(T), out var channel)) return;

            var handlers = ((Channel<T>)channel).Handlers;

            // 先记下数量：本轮新订阅的订阅者不参与本次派发，避免"边遍历边增长"
            int count = handlers.Count;

            _dispatchDepth++;
            try
            {
                for (int i = 0; i < count; i++)
                {
                    try { handlers[i].Invoke(evt); }
                    catch (Exception e) { ErrorHandler?.Invoke(e); }
                }
            }
            finally
            {
                _dispatchDepth--;
                if (_dispatchDepth == 0) FlushAllPendingRemovals();
            }
        }

        public void Clear()
        {
            _channels.Clear();
            _dispatchDepth = 0;
        }

        void FlushAllPendingRemovals()
        {
            foreach (var pair in _channels) pair.Value.FlushPendingRemovals();
        }

        /// <summary>订阅句柄。订阅只在初始化阶段发生，不在热路径上，允许少量分配。</summary>
        sealed class Subscription<T> : IDisposable
        {
            readonly EventBus _bus;
            readonly Action<T> _handler;
            bool _disposed;

            public Subscription(EventBus bus, Action<T> handler)
            {
                _bus = bus;
                _handler = handler;
            }

            public void Dispose()
            {
                if (_disposed) return;
                _disposed = true;
                _bus.Unsubscribe(_handler);
            }
        }
    }
}
