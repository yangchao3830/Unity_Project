using System;
using UnityEngine;
using UnityEngine.UIElements;

namespace Game.UI
{
    /// <summary>
    /// UI Toolkit 长按识别：按住达到 delayMs 且位移不超过容差时触发一次回调。
    /// 长按触发后随后的抬手通常还会产生一次 click，调用方在 click 回调里用
    /// ConsumeClickSuppression() 吃掉这次点击即可（例如长按拾取后不要顺手打开详情）。
    /// 计时器挂在目标元素上，元素被重建/销毁时自动停止。
    /// </summary>
    public sealed class LongPressManipulator : PointerManipulator
    {
        readonly Action _onLongPress;
        readonly int _delayMs;
        readonly float _moveTolerance;
        readonly float _clickSuppressSeconds;

        IVisualElementScheduledItem _timer;
        Vector3 _startPosition;
        int _pointerId = -1;
        bool _fired;
        float _firedAt = -1f;

        public LongPressManipulator(Action onLongPress, int delayMs = 450, float moveTolerance = 12f,
            float clickSuppressSeconds = 0.35f)
        {
            _onLongPress = onLongPress ?? throw new ArgumentNullException(nameof(onLongPress));
            _delayMs = Mathf.Max(120, delayMs);
            _moveTolerance = Mathf.Max(0f, moveTolerance);
            _clickSuppressSeconds = Mathf.Max(0f, clickSuppressSeconds);
        }

        /// <summary>
        /// 长按刚触发过则返回 true 并复位，调用方应直接忽略这次 click。
        /// 带回时间窗：手指滑出元素导致 click 未产生时，不会吞掉之后的正常点击。
        /// </summary>
        public bool ConsumeClickSuppression()
        {
            if (_firedAt < 0f) return false;
            bool suppress = Time.unscaledTime - _firedAt <= _clickSuppressSeconds;
            _firedAt = -1f;
            return suppress;
        }

        protected override void RegisterCallbacksOnTarget()
        {
            target.RegisterCallback<PointerDownEvent>(OnPointerDown);
            target.RegisterCallback<PointerMoveEvent>(OnPointerMove);
            target.RegisterCallback<PointerUpEvent>(OnPointerUp);
            target.RegisterCallback<PointerCancelEvent>(OnPointerCancel);
            // Deliberately no PointerCaptureOut handling: a ScrollView may take the capture on touch-drag,
            // and cancelling there would break long-press inside the scrolling inventory.
        }

        protected override void UnregisterCallbacksFromTarget()
        {
            target.UnregisterCallback<PointerDownEvent>(OnPointerDown);
            target.UnregisterCallback<PointerMoveEvent>(OnPointerMove);
            target.UnregisterCallback<PointerUpEvent>(OnPointerUp);
            target.UnregisterCallback<PointerCancelEvent>(OnPointerCancel);
            CancelTimer();
        }

        void OnPointerDown(PointerDownEvent evt)
        {
            if (evt.button != 0) return;

            CancelTimer();
            _pointerId = evt.pointerId;
            _startPosition = evt.position;
            _fired = false;
            _timer = target.schedule.Execute(Fire).StartingIn(_delayMs);
        }

        void OnPointerMove(PointerMoveEvent evt)
        {
            if (_timer == null || _fired || evt.pointerId != _pointerId) return;
            if ((evt.position - _startPosition).sqrMagnitude > _moveTolerance * _moveTolerance) CancelTimer();
        }

        void OnPointerUp(PointerUpEvent evt)
        {
            if (evt.pointerId != _pointerId) return;
            CancelTimer();
        }

        void OnPointerCancel(PointerCancelEvent evt) => CancelTimer();

        void Fire()
        {
            CancelTimer();
            if (_fired) return;
            _fired = true;
            _firedAt = Time.unscaledTime;
            _onLongPress();
        }

        void CancelTimer()
        {
            _timer?.Pause();
            _timer = null;
            _pointerId = -1;
        }
    }
}
