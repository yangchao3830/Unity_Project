using System;
using System.Collections.Generic;
using Game.Framework.UI;
using UnityEngine.UIElements;

namespace Game.UI
{
    /// <summary>
    /// 通用双按钮列表面板：丹药坊 / 坊市 / 秘境 / 镇妖塔 / 设置共用；行结构与样式来自 ActionRow.uxml。
    /// 行实例按行数复用：行数不变只更新文本与回调、不销毁按钮 —— 面板 0.1s 刷一次，
    /// 整列重建会把「按下还没抬起」的 clicked 静默吞掉（清空存档点了没反应就是这个坑）。
    /// </summary>
    public sealed class ActionListPanel : UIPanel
    {
        /// <summary>一行数据。</summary>
        public struct RowModel
        {
            public string Name;
            public string Extra;
            public string Desc;
            public string Cost;
            public string PrimaryText;
            public string SecondaryText;
            public bool PrimaryEnabled;
            public bool SecondaryEnabled;

            /// <summary>可选样式类（如秘境按境界分档 secret-row-N），Apply 时挂到行根元素。</summary>
            public string RowClass;

            /// <summary>可选行图标样式类（如 market-icon-pill_juqi）；为空则标题行不显示图标。</summary>
            public string IconClass;

            public Action OnPrimary;
            public Action OnSecondary;
        }

        /// <summary>已建行的视图 + 当前挂着的回调（复用刷新时先解绑再重绑，闭包每次都是新的）。</summary>
        sealed class RowBinding
        {
            public ActionRowView View;
            public Action OnPrimary;
            public Action OnSecondary;
        }

        readonly VisualElement _root;
        readonly ScrollView _list;
        readonly VisualElement _footerBadge;
        readonly Label _footerValue;
        readonly Label _summary;
        readonly VisualTreeAsset _rowTemplate;
        readonly Func<List<RowModel>> _buildRows;
        readonly Func<string> _buildFooter;
        readonly Func<string> _buildStatus;
        readonly List<RowBinding> _bindings = new List<RowBinding>();

        public ActionListPanel(
            string id,
            string title,
            VisualElement root,
            VisualTreeAsset rowTemplate,
            Func<List<RowModel>> buildRows,
            Func<string> buildFooter = null,
            Func<string> buildStatus = null)
            : base(id)
        {
            _root = root ?? throw new ArgumentNullException(nameof(root));
            _rowTemplate = rowTemplate;
            _buildRows = buildRows;
            _buildFooter = buildFooter;
            _buildStatus = buildStatus;

            _root.style.display = DisplayStyle.None;
            _list = root.Q<ScrollView>("panel-list");
            // 列表只纵向滚动：关掉模板默认的水平滚动条（面板底部那条多余滑条）
            if (_list != null) _list.horizontalScrollerVisibility = ScrollerVisibility.Hidden;
            // 灵石徽章（图标+数字）在标题匾下方的 meta 行；buildFooter 为空时整枚隐藏
            _footerBadge = root.Q<VisualElement>("panel-stone");
            _footerValue = _footerBadge?.Q<Label>("panel-stone-value");
            // 长状态文案走标题条下方的摘要行，不挤标题匾
            _summary = root.Q<Label>("panel-summary");
            if (_buildFooter == null && _footerBadge != null) _footerBadge.style.display = DisplayStyle.None;

            var titleLabel = root.Q<Label>("panel-title");
            if (titleLabel != null) titleLabel.text = title;

            var close = root.Q<Button>("panel-close");
            if (close != null) close.clicked += () => CloseRequested?.Invoke();
            var back = root.Q<Button>("panel-back");
            if (back != null) back.clicked += () => CloseRequested?.Invoke();

            // 通用列表用不到「一键升级」「挖矿」：次级按钮有实体底图，不隐藏会在面板底部露出空按钮
            var primary = root.Q<Button>("panel-primary");
            if (primary != null) primary.style.display = DisplayStyle.None;
            var secondary = root.Q<Button>("panel-secondary");
            if (secondary != null) secondary.style.display = DisplayStyle.None;
        }

        public event Action CloseRequested;

        protected override void OnOpen()
        {
            _root.style.display = DisplayStyle.Flex;
            Refresh();
        }

        protected override void OnClose() => _root.style.display = DisplayStyle.None;

        public void Refresh()
        {
            if (!IsVisible || _list == null || _rowTemplate == null) return;

            List<RowModel> rows = _buildRows?.Invoke();
            int count = rows?.Count ?? 0;

            if (count != _bindings.Count)
            {
                // 行数变了（解锁/库存增减）：整体重建，实例与回调一并换新
                _list.Clear();
                _bindings.Clear();
                if (rows != null)
                {
                    for (int i = 0; i < rows.Count; i++) AddRow(rows[i]);
                }
            }
            else if (rows != null)
            {
                // 行数没变：复用行实例，只更新文本并重绑回调，保住进行中的点击
                for (int i = 0; i < rows.Count; i++) BindRow(_bindings[i], rows[i]);
            }

            if (_footerBadge != null)
            {
                string footerText = _buildFooter?.Invoke();
                bool showFooter = !string.IsNullOrEmpty(footerText);
                _footerBadge.style.display = showFooter ? DisplayStyle.Flex : DisplayStyle.None;
                if (showFooter && _footerValue != null) _footerValue.text = footerText;
            }
            if (_summary is Label summaryLabel && _buildStatus != null)
                summaryLabel.text = _buildStatus();

            UIFonts.Apply(_list);
            PanelListFitter.Update(_list);
        }

        void AddRow(RowModel model)
        {
            var binding = new RowBinding { View = ActionRowView.Create(_rowTemplate) };
            BindRow(binding, model);
            _bindings.Add(binding);
            _list.Add(binding.View.Root);
        }

        static void BindRow(RowBinding binding, RowModel model)
        {
            // buildRows 每次产出新闭包：先解掉旧回调，否则一次点击会触发多份
            if (binding.View.Primary != null && binding.OnPrimary != null)
                binding.View.Primary.clicked -= binding.OnPrimary;
            if (binding.View.Secondary != null && binding.OnSecondary != null)
                binding.View.Secondary.clicked -= binding.OnSecondary;

            binding.View.Apply(model);
            binding.OnPrimary = model.OnPrimary;
            binding.OnSecondary = model.OnSecondary;

            if (binding.View.Primary != null && model.OnPrimary != null && !string.IsNullOrEmpty(model.PrimaryText))
                binding.View.Primary.clicked += model.OnPrimary;

            if (binding.View.Secondary != null && model.OnSecondary != null && !string.IsNullOrEmpty(model.SecondaryText))
                binding.View.Secondary.clicked += model.OnSecondary;
        }
    }
}
