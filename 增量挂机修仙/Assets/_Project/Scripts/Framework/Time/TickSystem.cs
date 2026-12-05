using System;
using System.Collections.Generic;
using UnityEngine;

namespace Game.Framework.Time
{
    /// <summary>
    /// 固定步长驱动器。所有"随时间产出"的逻辑都必须挂在这里，而不是散落在 Update 里。
    ///
    /// 为什么要固定步长：
    /// 1. 帧率波动（30/60/120fps）不能改变收益结果；
    /// 2. 切后台时 requestAnimationFrame 会被浏览器节流，固定步长才能算出正确的累计时间；
    /// 3. 离线结算复用同一套 Tick，保证"在线 8 小时 ≈ 离线 8 小时"。
    /// </summary>
    public sealed class TickSystem
    {
        readonly List<Action<double>> _listeners = new List<Action<double>>(8);

        double _accumulator;

        /// <summary>固定步长（秒）。默认 0.2 秒，即每秒 5 次逻辑推进。</summary>
        public double FixedStep { get; }

        /// <summary>单帧最多补几次 Tick。防止卡顿后一次性补太多步造成雪崩。</summary>
        public int MaxStepsPerFrame { get; }

        public bool IsPaused { get; set; }

        /// <summary>上一帧实际执行了几步，用于调试卡顿。</summary>
        public int LastFrameSteps { get; private set; }

        /// <summary>累计推进的步数。</summary>
        public long TotalSteps { get; private set; }

        /// <summary>监听器抛异常时的兜底处理，默认打 Console。</summary>
        public Action<Exception> ErrorHandler { get; set; } = Debug.LogException;

        public TickSystem(double fixedStep = 0.2, int maxStepsPerFrame = 10)
        {
            if (fixedStep <= 0) throw new ArgumentOutOfRangeException(nameof(fixedStep), "固定步长必须大于 0");
            if (maxStepsPerFrame < 1) throw new ArgumentOutOfRangeException(nameof(maxStepsPerFrame));

            FixedStep = fixedStep;
            MaxStepsPerFrame = maxStepsPerFrame;
        }

        /// <summary>注册 Tick 监听器。返回句柄 Dispose 即移除。</summary>
        public IDisposable AddListener(Action<double> listener)
        {
            if (listener == null) throw new ArgumentNullException(nameof(listener));
            _listeners.Add(listener);
            return new ListenerHandle(this, listener);
        }

        public bool RemoveListener(Action<double> listener) => _listeners.Remove(listener);

        /// <summary>
        /// 由 MonoBehaviour.Update 每帧调用，传入 unscaledDeltaTime（不受 Time.timeScale 影响）。
        /// 暂停时不累积时间：恢复后不该出现"补票"式的收益爆发。
        /// </summary>
        public void Update(double unscaledDeltaTime)
        {
            if (IsPaused || unscaledDeltaTime <= 0) return;

            _accumulator += unscaledDeltaTime;

            int steps = (int)(_accumulator / FixedStep);
            if (steps <= 0) return;

            if (steps > MaxStepsPerFrame)
            {
                // 卡顿/切前台恢复：宁可丢时间也不追帧，否则越补越卡形成雪崩
                steps = MaxStepsPerFrame;
                _accumulator = 0;
            }
            else
            {
                _accumulator -= steps * FixedStep;
            }

            LastFrameSteps = steps;
            for (int i = 0; i < steps; i++) Dispatch(FixedStep);
        }

        /// <summary>
        /// 直接推进指定秒数（离线结算、数值模拟、单测用）。
        /// 与 Update 不同：这里不受 MaxStepsPerFrame 限制，但会按固定步长切分，保证与在线结果一致。
        /// </summary>
        public void Advance(double seconds)
        {
            if (seconds <= 0) return;

            int steps = (int)(seconds / FixedStep);
            double remainder = seconds - steps * FixedStep;

            for (int i = 0; i < steps; i++) Dispatch(FixedStep);

            // 尾巴不足一步时也补一次，避免离线时长被系统性少算
            if (remainder > 1e-9) Dispatch(remainder);
        }

        /// <summary>清空累积器与计数器（重开一局时用）。</summary>
        public void Reset()
        {
            _accumulator = 0;
            LastFrameSteps = 0;
            TotalSteps = 0;
        }

        void Dispatch(double step)
        {
            TotalSteps++;

            // 快照数量：本轮新增的监听器不参与本次派发
            int count = _listeners.Count;
            for (int i = 0; i < count; i++)
            {
                try { _listeners[i](step); }
                catch (Exception e) { ErrorHandler?.Invoke(e); } // 一个系统出错不能阻断其它系统的产出
            }
        }

        sealed class ListenerHandle : IDisposable
        {
            readonly TickSystem _system;
            readonly Action<double> _listener;
            bool _disposed;

            public ListenerHandle(TickSystem system, Action<double> listener)
            {
                _system = system;
                _listener = listener;
            }

            public void Dispose()
            {
                if (_disposed) return;
                _disposed = true;
                _system.RemoveListener(_listener);
            }
        }
    }
}
