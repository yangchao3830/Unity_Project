using System;
using Game.Framework.UI;
using UnityEngine.UIElements;

namespace Game.UI
{
    /// <summary>
    /// 占位面板：用于「设计稿已定、系统还没做」的入口（丹药坊/坊市/飞升台/任务/图鉴…）。
    ///
    /// 先让导航关系通起来，玩家点进去看到明确提示，比按钮点了没反应要好；
    /// 后续每个系统落地时，把对应的 SimplePanel 换成真正的面板即可。
    /// </summary>
    public sealed class SimplePanel : UIPanel
    {
        readonly VisualElement _root;

        public SimplePanel(string id, string title, string message, VisualElement root) : base(id)
        {
            _root = root ?? throw new ArgumentNullException(nameof(root));
            _root.style.display = DisplayStyle.None;

            var titleLabel = root.Q<Label>("panel-title");
            if (titleLabel != null) titleLabel.text = title;

            var messageLabel = root.Q<Label>("panel-message");
            if (messageLabel != null) messageLabel.text = message;

            var closeButton = root.Q<Button>("panel-close");
            if (closeButton != null) closeButton.clicked += () => CloseRequested?.Invoke();
        }

        public event Action CloseRequested;

        protected override void OnOpen() => _root.style.display = DisplayStyle.Flex;

        protected override void OnClose() => _root.style.display = DisplayStyle.None;
    }
}
