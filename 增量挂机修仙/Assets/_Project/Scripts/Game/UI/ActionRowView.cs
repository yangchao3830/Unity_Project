using System;
using UnityEngine.UIElements;

namespace Game.UI
{
    /// <summary>
    /// 通用「双按钮行」视图（ActionRow.uxml 的读写封装）。
    ///
    /// 控件名只在这里出现一次：改 UXML 里的名字，同步改这里即可，
    /// 面板层只跟 RowModel 打交道。ActionListPanel 与 TabbedListPanel 共用。
    /// </summary>
    internal sealed class ActionRowView
    {
        public VisualElement Root { get; private set; }

        /// <summary>真正带 .upgrade-row 卡片样式的元素：模板实例的外层包装无样式，卡片是其内部 row-root。</summary>
        public VisualElement Card { get; private set; }

        public VisualElement ActionLine { get; private set; }
        public VisualElement Icon { get; private set; }
        public Label Name { get; private set; }
        public Label Extra { get; private set; }
        public Label Desc { get; private set; }
        public Label Cost { get; private set; }
        public Button Primary { get; private set; }
        public Button Secondary { get; private set; }

        public static ActionRowView Create(VisualTreeAsset template)
        {
            if (template == null) throw new ArgumentNullException(nameof(template));

            VisualElement root = template.Instantiate();
            return new ActionRowView
            {
                Root = root,
                Card = root.Q<VisualElement>("row-root") ?? root,
                ActionLine = root.Q<VisualElement>("row-action-line"),
                Icon = root.Q<VisualElement>("row-icon"),
                Name = root.Q<Label>("row-name"),
                Extra = root.Q<Label>("row-extra"),
                Desc = root.Q<Label>("row-desc"),
                Cost = root.Q<Label>("row-cost"),
                Primary = root.Q<Button>("row-primary"),
                Secondary = root.Q<Button>("row-secondary")
            };
        }

        /// <summary>当前已挂到行根的模型样式类（行实例复用刷新时模型可能换档）。</summary>
        string _appliedRowClass;

        /// <summary>当前已挂到行图标的底图类（复用刷新时丹药可能换位）。</summary>
        string _appliedIconClass;

        /// <summary>把行数据写进控件（不绑定点击，绑定时机由各面板决定）。</summary>
        public void Apply(ActionListPanel.RowModel model)
        {
            SetText(Name, model.Name);
            SetText(Extra, model.Extra);
            SetText(Desc, model.Desc);
            SetText(Cost, model.Cost);
            ApplyRowClass(model.RowClass);
            ApplyIcon(model.IconClass);

            bool primaryVisible = ApplyButton(Primary, model.PrimaryText, model.PrimaryEnabled);
            bool secondaryVisible = ApplyButton(Secondary, model.SecondaryText, model.SecondaryEnabled);

            // 纯展示行（图鉴）没有底部操作：整条操作行收起来，否则卡片底下会多一截空白
            if (ActionLine != null)
            {
                bool hasContent = primaryVisible || secondaryVisible || !string.IsNullOrEmpty(model.Cost);
                ActionLine.style.display = hasContent ? DisplayStyle.Flex : DisplayStyle.None;
            }
        }

        static void SetText(Label label, string value)
        {
            if (label != null) label.text = value ?? string.Empty;
        }

        /// <summary>按模型换挂行卡片样式类（挂到 Card 而非外层包装，旧类先摘掉避免复用时残留上一档底图）。</summary>
        void ApplyRowClass(string rowClass)
        {
            var target = Card != null ? Card : Root;
            if (rowClass == _appliedRowClass) return;

            if (!string.IsNullOrEmpty(_appliedRowClass)) target.EnableInClassList(_appliedRowClass, false);
            _appliedRowClass = rowClass;
            if (!string.IsNullOrEmpty(rowClass)) target.EnableInClassList(rowClass, true);
        }

        /// <summary>可选行图标：传了 IconClass 才显示（底图来自 DesignSystem.uss 的 market-icon-* 等类）。</summary>
        void ApplyIcon(string iconClass)
        {
            if (Icon == null) return;

            if (iconClass != _appliedIconClass)
            {
                if (!string.IsNullOrEmpty(_appliedIconClass)) Icon.EnableInClassList(_appliedIconClass, false);
                _appliedIconClass = iconClass;
                if (!string.IsNullOrEmpty(iconClass)) Icon.EnableInClassList(iconClass, true);
            }

            Icon.style.display = string.IsNullOrEmpty(iconClass) ? DisplayStyle.None : DisplayStyle.Flex;
        }

        /// <summary>返回按钮是否可见（没文字 = 不显示）。</summary>
        static bool ApplyButton(Button button, string text, bool enabled)
        {
            if (button == null) return false;

            bool visible = !string.IsNullOrEmpty(text);
            button.style.display = visible ? DisplayStyle.Flex : DisplayStyle.None;
            if (!visible) return false;

            button.text = text;
            button.SetEnabled(enabled);
            return true;
        }
    }
}
