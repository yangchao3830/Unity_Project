using System;
using Game.Framework.UI;
using UnityEngine.UIElements;

namespace Game.UI
{
    /// <summary>
    /// 通用弹窗：标题 + 正文 + 两个按钮。
    /// 渡劫确认、战斗结算、飞升确认都用它，避免每加一个弹窗就新建一份 UXML。
    ///
    /// 按钮顺序约定：左「次要」（取消/关闭），右「主要」（确认）。
    /// 点击顺序是「先关闭弹窗，再执行回调」，这样回调里可以立刻弹出下一个弹窗。
    /// </summary>
    public sealed class DialogPanel : UIPanel
    {
        readonly VisualElement _root;
        readonly Label _title;
        readonly Label _message;
        readonly Button _primary;
        readonly Button _secondary;
        readonly Button _extra;

        Action _onPrimary;
        Action _onSecondary;
        Action _onExtra;
        string _variantClass;

        public DialogPanel(string id, VisualElement root) : base(id)
        {
            _root = root ?? throw new ArgumentNullException(nameof(root));
            _root.style.display = DisplayStyle.None;

            _title = root.Q<Label>("dialog-title");
            _message = root.Q<Label>("dialog-message");
            _primary = root.Q<Button>("dialog-primary");
            _secondary = root.Q<Button>("dialog-secondary");
            _extra = root.Q<Button>("dialog-extra");

            if (_primary != null) _primary.clicked += OnPrimaryClicked;
            if (_secondary != null) _secondary.clicked += OnSecondaryClicked;
            if (_extra != null) _extra.clicked += OnExtraClicked;
        }

        public event Action CloseRequested;

        float _autoAcceptRemaining;
        string _autoAcceptBaseText;
        UnityEngine.UIElements.IVisualElementScheduledItem _autoAcceptTask;

        /// <summary>
        /// 配置弹窗内容。空字符串的按钮会被隐藏（例如只要一个「确定」）。
        /// extraText 用于第三个"附加操作"按钮（小境界突破的「服用筑基丹」），放在两个主按钮上方。
        /// autoAcceptSeconds &gt; 0 时启动倒计时：超时未选择就按主按钮处理（奇遇弹窗=自动领取资源并关闭）。
        /// variantClass 给这一次弹窗挂专属样式类（例如广告加成的放大窗），下次 Show 传空即自动摘掉。
        /// </summary>
        public void Show(
            string title,
            string message,
            string primaryText = "确定",
            Action onPrimary = null,
            string secondaryText = null,
            Action onSecondary = null,
            string extraText = null,
            Action onExtra = null,
            float autoAcceptSeconds = 0f,
            string variantClass = null)
        {
            ApplyVariant(variantClass);

            if (_title != null) _title.text = title;
            if (_message != null) _message.text = message;

            _onPrimary = onPrimary;
            _onSecondary = onSecondary;
            _onExtra = onExtra;

            if (_primary != null)
            {
                _primary.text = string.IsNullOrEmpty(primaryText) ? "确定" : primaryText;
                _primary.style.display = DisplayStyle.Flex;
            }

            if (_secondary != null)
            {
                bool showSecondary = !string.IsNullOrEmpty(secondaryText);
                _secondary.style.display = showSecondary ? DisplayStyle.Flex : DisplayStyle.None;
                if (showSecondary) _secondary.text = secondaryText;
            }

            if (_extra != null)
            {
                bool showExtra = !string.IsNullOrEmpty(extraText);
                _extra.style.display = showExtra ? DisplayStyle.Flex : DisplayStyle.None;
                if (showExtra) _extra.text = extraText;
            }

            StartAutoAccept(autoAcceptSeconds);
        }

        /// <summary>切换这一次弹窗的专属样式类：先摘上一次的，再挂新的（null/空 = 回到通用样式）。</summary>
        void ApplyVariant(string variantClass)
        {
            if (!string.IsNullOrEmpty(_variantClass)) _root.RemoveFromClassList(_variantClass);
            _variantClass = variantClass;
            if (!string.IsNullOrEmpty(variantClass)) _root.AddToClassList(variantClass);
        }

        /// <summary>倒计时挂在主按钮的 scheduler 上：主按钮隐藏/面板关掉时必须停表，避免跨弹窗串触发。</summary>
        void StartAutoAccept(float seconds)
        {
            StopAutoAccept();
            if (seconds <= 0f || _primary == null || _primary.style.display == DisplayStyle.None) return;

            _autoAcceptRemaining = seconds;
            _autoAcceptBaseText = _primary.text;
            UpdateAutoAcceptText(seconds);
            _autoAcceptTask = _primary.schedule.Execute(TickAutoAccept).StartingIn(250).Every(250);
        }

        void TickAutoAccept()
        {
            if (!IsVisible)
            {
                StopAutoAccept();
                return;
            }

            _autoAcceptRemaining -= 0.25f;
            if (_autoAcceptRemaining <= 0f)
            {
                StopAutoAccept();
                OnPrimaryClicked(); // 超时视为默认选择：领取资源并关闭
                return;
            }
            UpdateAutoAcceptText(_autoAcceptRemaining);
        }

        void UpdateAutoAcceptText(float remaining)
        {
            if (_primary != null && _autoAcceptBaseText != null)
                _primary.text = _autoAcceptBaseText + " " + UnityEngine.Mathf.CeilToInt(remaining) + "s";
        }

        void StopAutoAccept()
        {
            if (_autoAcceptTask != null)
            {
                _autoAcceptTask.Pause();
                _autoAcceptTask = null;
            }
            _autoAcceptRemaining = 0f;
            _autoAcceptBaseText = null;
        }

        protected override void OnOpen() => _root.style.display = DisplayStyle.Flex;

        protected override void OnClose()
        {
            StopAutoAccept();
            _root.style.display = DisplayStyle.None;
            _onPrimary = null;
            _onSecondary = null;
            _onExtra = null;
        }

        void OnPrimaryClicked()
        {
            Action callback = _onPrimary;
            CloseRequested?.Invoke(); // 先关，回调里可以弹下一个
            callback?.Invoke();
        }

        void OnSecondaryClicked()
        {
            Action callback = _onSecondary;
            CloseRequested?.Invoke();
            callback?.Invoke();
        }

        void OnExtraClicked()
        {
            Action callback = _onExtra;
            CloseRequested?.Invoke();
            callback?.Invoke();
        }
    }
}
