using System;
using System.Collections.Generic;
using Game.Framework.UI;
using UnityEngine.UIElements;

namespace Game.UI
{
    /// <summary>
    /// 带页签的通用列表面板：任务（日常/成就）、图鉴（境界/法宝/Boss）共用。
    ///
    /// 与 ActionListPanel 的区别：
    /// 1. 顶栏下方多一条分段控件，切换页签即切换数据源；
    /// 2. 行只创建一次，Refresh 时只改文字与按钮状态 —— 列表比秘境/镇妖塔长，
    ///    每 0.1 秒重建整表会把滚动位置顶回顶部，玩家根本没法往下翻。
    /// </summary>
    public sealed class TabbedListPanel : UIPanel
    {
        const int MaxTabs = 4;

        /// <summary>底部常驻批量操作（如任务「全部领取」）。Text 为空则隐藏按钮。</summary>
        public struct BulkAction
        {
            public string Text;
            public bool Enabled;
            public Action OnClick;
        }

        readonly VisualElement _root;
        readonly ScrollView _list;
        readonly Label _statusLabel;
        readonly Label _summaryLabel;
        readonly VisualTreeAsset _rowTemplate;
        readonly Func<int, List<ActionListPanel.RowModel>> _buildRows;
        readonly Func<int, string> _buildStatus;
        readonly Func<int, string> _buildSummary;
        readonly Func<int, BulkAction> _buildBulk;
        readonly Button _bulkButton;
        readonly Button[] _tabs = new Button[MaxTabs];
        readonly string[] _tabTitles;
        readonly List<ActionRowView> _views = new List<ActionRowView>();

        List<ActionListPanel.RowModel> _models = new List<ActionListPanel.RowModel>();
        Action _bulkClick;
        int _active;

        public TabbedListPanel(
            string id,
            string title,
            VisualElement root,
            VisualTreeAsset rowTemplate,
            string[] tabTitles,
            Func<int, List<ActionListPanel.RowModel>> buildRows,
            Func<int, string> buildStatus = null,
            Func<int, string> buildSummary = null,
            Func<int, BulkAction> buildBulk = null)
            : base(id)
        {
            _root = root ?? throw new ArgumentNullException(nameof(root));
            _rowTemplate = rowTemplate;
            _tabTitles = tabTitles ?? new string[0];
            _buildRows = buildRows;
            _buildStatus = buildStatus;
            _buildSummary = buildSummary;
            _buildBulk = buildBulk;

            _root.style.display = DisplayStyle.None;

            _list = root.Q<ScrollView>("panel-list");
            _statusLabel = root.Q<Label>("panel-status");
            _summaryLabel = root.Q<Label>("panel-summary");
            _bulkButton = root.Q<Button>("panel-bulk");
            // 徽章样式有底色：没有 buildStatus 时留空会渲染成空胶囊，直接隐藏
            if (_statusLabel != null && _buildStatus == null) _statusLabel.style.display = DisplayStyle.None;
            // 没有批量操作的页签（图鉴）整颗按钮连同顶部操作行一起隐藏，不留空位
            if (_buildBulk == null)
            {
                if (_bulkButton != null) _bulkButton.style.display = DisplayStyle.None;
                VisualElement bulkRow = root.Q("panel-top-actions");
                if (bulkRow != null) bulkRow.style.display = DisplayStyle.None;
            }

            var titleLabel = root.Q<Label>("panel-title");
            if (titleLabel != null) titleLabel.text = title;

            var close = root.Q<Button>("panel-close");
            if (close != null) close.clicked += () => CloseRequested?.Invoke();
            var back = root.Q<Button>("panel-back");
            if (back != null) back.clicked += () => CloseRequested?.Invoke();

            BindTabs(root);

            // 只有一个页签时（任务面板只剩成就）整条分段控件隐藏，避免出现单颗悬空按钮
            var tabsBar = root.Q<VisualElement>("panel-tabs");
            if (tabsBar != null && _tabTitles.Length <= 1) tabsBar.style.display = DisplayStyle.None;
        }

        public event Action CloseRequested;

        /// <summary>当前页签下标（0 起）。</summary>
        public int ActiveTab => _active;

        public int TabCount => _tabTitles.Length;

        protected override void OnOpen()
        {
            _root.style.display = DisplayStyle.Flex;
            SelectTab(_active);
        }

        protected override void OnClose() => _root.style.display = DisplayStyle.None;

        /// <summary>切换页签。越界会被夹到合法范围，重复点同一个页签只刷新不重建。</summary>
        public void SelectTab(int index)
        {
            if (_tabTitles.Length == 0) return;

            _active = index < 0 ? 0 : (index >= _tabTitles.Length ? _tabTitles.Length - 1 : index);

            for (int i = 0; i < _tabs.Length; i++)
            {
                Button tab = _tabs[i];
                if (tab == null) continue;

                bool selected = i == _active;
                tab.EnableInClassList("selected", selected);
            }

            RebuildRows();
            Refresh();
        }

        /// <summary>只更新内容，不重建控件（主循环每 0.1 秒调一次）。</summary>
        public void Refresh()
        {
            if (!IsVisible) return;

            _models = _buildRows?.Invoke(_active) ?? new List<ActionListPanel.RowModel>();

            // 行数变了（例如任务解锁/图鉴条目变化）才重建，其余情况原地改字
            if (_models.Count != _views.Count) RebuildRows();

            for (int i = 0; i < _views.Count && i < _models.Count; i++)
            {
                _views[i].Apply(_models[i]);
            }

            if (_statusLabel != null && _buildStatus != null)
            {
                _statusLabel.text = _buildStatus(_active) ?? string.Empty;
                // 空文本时隐藏徽章，避免渲染空胶囊
                _statusLabel.style.display = string.IsNullOrEmpty(_statusLabel.text) ? DisplayStyle.None : DisplayStyle.Flex;
            }
            if (_summaryLabel != null && _buildSummary != null) _summaryLabel.text = _buildSummary(_active) ?? string.Empty;

            RefreshBulkAction();

            PanelListFitter.Update(_list);
        }

        /// <summary>底部批量操作：文本/可用状态每帧刷新，回调只在闭包换新时重绑。</summary>
        void RefreshBulkAction()
        {
            if (_bulkButton == null || _buildBulk == null) return;

            BulkAction bulk = _buildBulk(_active);
            bool visible = !string.IsNullOrEmpty(bulk.Text);
            _bulkButton.style.display = visible ? DisplayStyle.Flex : DisplayStyle.None;
            if (!visible) return;

            _bulkButton.text = bulk.Text;
            _bulkButton.SetEnabled(bulk.Enabled);

            // 每次 build 产出新闭包：先解掉旧回调，否则一次点击会触发多份
            if (_bulkClick != bulk.OnClick)
            {
                if (_bulkClick != null) _bulkButton.clicked -= _bulkClick;
                _bulkClick = bulk.OnClick;
                if (_bulkClick != null) _bulkButton.clicked += _bulkClick;
            }
        }

        void BindTabs(VisualElement root)
        {
            for (int i = 0; i < MaxTabs; i++)
            {
                Button tab = root.Q<Button>("tab-" + i);
                if (tab == null) continue;

                _tabs[i] = tab;

                if (i >= _tabTitles.Length)
                {
                    tab.style.display = DisplayStyle.None;
                    continue;
                }

                tab.text = _tabTitles[i];
                int index = i; // 闭包捕获：不能直接用循环变量
                tab.clicked += () => SelectTab(index);
            }
        }

        void RebuildRows()
        {
            if (_list == null || _rowTemplate == null) return;

            _list.Clear();
            _views.Clear();

            _models = _buildRows?.Invoke(_active) ?? new List<ActionListPanel.RowModel>();

            for (int i = 0; i < _models.Count; i++)
            {
                ActionRowView view = ActionRowView.Create(_rowTemplate);
                view.Apply(_models[i]);

                int index = i;
                if (view.Primary != null) view.Primary.clicked += () => Invoke(index, true);
                if (view.Secondary != null) view.Secondary.clicked += () => Invoke(index, false);

                _views.Add(view);
                _list.Add(view.Root);
            }

            // 行是运行时克隆的，创建完再套一次统一字体
            UIFonts.Apply(_list);
        }

        /// <summary>点击时再取当前模型：模型每帧重建，闭包不能捕获旧对象。</summary>
        void Invoke(int index, bool primary)
        {
            if (index < 0 || index >= _models.Count) return;

            Action action = primary ? _models[index].OnPrimary : _models[index].OnSecondary;
            action?.Invoke();

            Refresh();
        }
    }
}
