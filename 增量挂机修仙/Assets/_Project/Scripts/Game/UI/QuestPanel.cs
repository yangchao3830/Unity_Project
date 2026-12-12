using System;
using System.Collections.Generic;
using Game.Core;
using Game.Data;
using Game.Framework.UI;
using UnityEngine.UIElements;

namespace Game.UI
{
    /// <summary>
    /// 成就任务面板：按指标类型聚合成组行，点组行在面板内弹出该组的子集列表。
    ///
    /// 为什么不再平铺：Quest.csv 已有 17 类 / 59 条成就，整表铺出来要翻很久才能找到
    /// 同一类里可领的那条；同指标的 200/2000/10000 本来就是同一类递进档位，收成一行更好找。
    /// 组行只聚合不领取，领取仍在子集里逐条进行（子集也提供本组「全部领取」）。
    /// </summary>
    public sealed class QuestPanel : UIPanel
    {
        const int Category = QuestCategories.Achievement;

        readonly VisualElement _root;
        readonly GameSession _session;
        readonly VisualTreeAsset _rowTemplate;
        readonly ScrollView _list;
        readonly Label _status;
        readonly Label _summary;
        readonly Button _bulk;

        // 子集弹层（盖在列表区上，标题与底部操作仍在外层）：只在打开某一组时创建内容
        VisualElement _detail;
        VisualElement _panel;
        Label _detailTitle;
        Label _detailSummary;
        ScrollView _detailList;
        Button _detailBulk;
        string _detailMetric;
        bool _detailOpen;
        float _detailTop = float.NaN;

        readonly List<QuestGroup> _groups = new List<QuestGroup>();
        readonly List<ActionListPanel.RowModel> _groupModels = new List<ActionListPanel.RowModel>();
        readonly List<ActionRowView> _groupViews = new List<ActionRowView>();
        readonly List<ActionListPanel.RowModel> _detailModels = new List<ActionListPanel.RowModel>();
        readonly List<ActionRowView> _detailViews = new List<ActionRowView>();

        public QuestPanel(string id, string title, GameSession session, VisualElement root, VisualTreeAsset rowTemplate)
            : base(id)
        {
            _root = root ?? throw new ArgumentNullException(nameof(root));
            _session = session ?? throw new ArgumentNullException(nameof(session));
            _rowTemplate = rowTemplate;

            _root.style.display = DisplayStyle.None;

            _list = root.Q<ScrollView>("panel-list");
            if (_list != null) _list.horizontalScrollerVisibility = ScrollerVisibility.Hidden;
            _status = root.Q<Label>("panel-status");
            _summary = root.Q<Label>("panel-summary");
            _bulk = root.Q<Button>("panel-bulk");
            if (_bulk != null) _bulk.clicked += ClaimAllGroups;

            var titleLabel = root.Q<Label>("panel-title");
            if (titleLabel != null) titleLabel.text = title;

            // 任务只剩成就一个分类，页签条整条隐藏，避免一颗悬空的分段按钮
            var tabsBar = root.Q<VisualElement>("panel-tabs");
            if (tabsBar != null) tabsBar.style.display = DisplayStyle.None;

            // 返回/关闭：子集打开时先收起子集，再按一次才退出任务面板（和玩家的心理预期一致）
            var back = root.Q<Button>("panel-back");
            if (back != null) back.clicked += OnShellCloseClicked;
            var close = root.Q<Button>("panel-close");
            if (close != null) close.clicked += OnShellCloseClicked;

            BuildDetail();
        }

        public event Action CloseRequested;

        /// <summary>领取奖励后通知主界面刷新（货币/红点/其他面板）。</summary>
        public event Action RefreshRequested;

        public event Action<string, string, string, Action> DialogRequested;

        /// <summary>当前弹出的子集所属指标（null = 未打开子集）。调试/验证用。</summary>
        public string OpenGroupMetric => _detailOpen ? _detailMetric : null;

        protected override void OnOpen()
        {
            _root.style.display = DisplayStyle.Flex;
            CloseGroup();
            Refresh();
        }

        protected override void OnClose()
        {
            CloseGroup();
            _root.style.display = DisplayStyle.None;
        }

        public void Refresh()
        {
            if (!IsVisible) return;

            _groups.Clear();
            _groups.AddRange(QuestGroups.Build(_session.Quests, Category));

            _groupModels.Clear();
            _groupModels.AddRange(BuildGroupRows(_groups));
            if (_groupModels.Count != _groupViews.Count) RebuildGroupViews();

            for (int i = 0; i < _groupViews.Count && i < _groupModels.Count; i++)
                _groupViews[i].Apply(_groupModels[i]);

            RefreshStatus();
            RefreshSummary();
            RefreshBulk();
            RefreshDetail();

            PanelListFitter.Update(_list);
        }

        // ---------------- 组行 ----------------

        List<ActionListPanel.RowModel> BuildGroupRows(List<QuestGroup> groups)
        {
            var rows = new List<ActionListPanel.RowModel>(groups.Count);

            foreach (QuestGroup group in groups)
            {
                string metric = group.Metric;
                rows.Add(new ActionListPanel.RowModel
                {
                    Name = group.Label,
                    Extra = $"已领 {group.ClaimedCount}/{group.Total}",
                    Desc = DescribeGroup(group),
                    Cost = group.ClaimableCount > 0 ? $"可领取 {group.ClaimableCount} 项" : string.Empty,
                    PrimaryText = "查看",
                    PrimaryEnabled = true,
                    RowClass = group.ClaimableCount > 0 ? "quest-group-claimable" : null,
                    OnPrimary = () => OpenGroup(metric)
                });
            }

            if (rows.Count == 0)
            {
                rows.Add(new ActionListPanel.RowModel
                {
                    Name = "暂无成就",
                    Desc = "在 ConfigSource/Export/Quest.csv 里配置成就条目"
                });
            }

            return rows;
        }

        string DescribeGroup(QuestGroup group)
        {
            if (group.ClaimableCount > 0) return $"可领取 {group.ClaimableCount} 项成就奖励";

            QuestRow next = group.NextRow;
            if (next == null) return "全部达成 · 奖励已领取";
            if (!_session.Quests.IsUnlocked(next)) return $"达到「{RealmName(next.unlockRealm)}」后解锁下一档";

            int progress = _session.Quests.GetProgress(next);
            return $"下一目标：{next.name}（{progress}/{next.target}）";
        }

        void RebuildGroupViews()
        {
            _list.Clear();
            _groupViews.Clear();

            for (int i = 0; i < _groupModels.Count; i++)
            {
                int index = i; // 闭包捕获：不能直接用循环变量
                ActionRowView view = ActionRowView.Create(_rowTemplate);
                view.Apply(_groupModels[i]);

                if (view.Primary != null) view.Primary.clicked += () => InvokeGroup(index);

                _groupViews.Add(view);
                _list.Add(view.Root);
            }

            UIFonts.Apply(_list);
        }

        /// <summary>点击时再取当前模型：模型每 0.1s 重建，闭包不能捕获旧对象。</summary>
        void InvokeGroup(int index)
        {
            if (index < 0 || index >= _groupModels.Count) return;

            _groupModels[index].OnPrimary?.Invoke();
            Refresh();
        }

        // ---------------- 子集弹层 ----------------

        void BuildDetail()
        {
            _panel = _root.Q(className: "overlay-panel") ?? _root;

            _detail = new VisualElement { name = "quest-detail" };
            _detail.AddToClassList("quest-detail");
            _detail.style.display = DisplayStyle.None;

            var head = new VisualElement();
            head.AddToClassList("quest-detail-head");

            _detailTitle = new Label();
            _detailTitle.AddToClassList("quest-detail-title");
            head.Add(_detailTitle);

            _detailSummary = new Label();
            _detailSummary.AddToClassList("quest-detail-summary");
            head.Add(_detailSummary);

            var backButton = new Button(CloseGroup) { text = "返回" };
            backButton.AddToClassList("upgrade-button");
            backButton.AddToClassList("small");
            head.Add(backButton);

            _detail.Add(head);

            _detailList = new ScrollView();
            _detailList.mode = ScrollViewMode.Vertical;
            _detailList.horizontalScrollerVisibility = ScrollerVisibility.Hidden;
            _detailList.verticalScrollerVisibility = ScrollerVisibility.Auto;
            _detailList.AddToClassList("quest-detail-list");
            _detail.Add(_detailList);

            _detailBulk = new Button(ClaimDetailGroup);
            _detailBulk.AddToClassList("panel-primary");
            _detailBulk.AddToClassList("quest-detail-bulk");
            _detail.Add(_detailBulk);

            _panel.Add(_detail);
            UIFonts.Apply(_detail);
        }

        void OpenGroup(string metric)
        {
            if (_detail == null || metric == null) return;
            if (_detailOpen && _detailMetric == metric) return; // 已打开同一组：不重建，避免打断进行中的点击

            _detailMetric = metric;
            _detailOpen = true;
            _detail.style.display = DisplayStyle.Flex;
            // 面板刚从 display:none 打开时布局还没算出来，等下一帧再按标题/徽章行的实际底边定位
            _detail.schedule.Execute(PositionDetail).StartingIn(0);
            Refresh();
        }

        /// <summary>
        /// 子集卡片顶边贴住标题徽章行下方：安全区会让顶部留白随设备变化，写死像素会在有刘海/无刘海的机型上穿帮。
        /// 布局未就绪（量到 0）时保留 USS 兜底值。
        /// </summary>
        void PositionDetail()
        {
            if (_detail == null || _panel == null) return;

            // 顶部批量操作行在徽章行下方，锚点要取两者中更靠下的那个，否则弹层会盖住「全部领取」
            VisualElement topActions = _panel.Q("panel-top-actions");
            VisualElement meta = _panel.Q("panel-meta");
            VisualElement anchor = topActions != null && topActions.layout.height > 1f
                ? topActions
                : (meta != null && meta.layout.height > 1f ? meta : _panel.Q("panel-header"));
            if (anchor == null || anchor.layout.height <= 1f) return;

            float top = anchor.worldBound.yMax - _panel.worldBound.yMin + 12f;
            if (top < 150f) return;
            if (!float.IsNaN(_detailTop) && Math.Abs(_detailTop - top) < 0.5f) return;

            _detailTop = top;
            _detail.style.top = top;
        }

        void CloseGroup()
        {
            bool wasOpen = _detailOpen;
            _detailOpen = false;
            _detailMetric = null;

            if (_detail != null) _detail.style.display = DisplayStyle.None;
            if (!wasOpen) return;

            _detailList?.Clear();
            _detailViews.Clear();
            _detailModels.Clear();
        }

        void RefreshDetail()
        {
            if (_detail == null || !_detailOpen) return;

            QuestGroup group = FindGroup(_detailMetric);
            if (group == null || group.Rows.Count == 0)
            {
                CloseGroup();
                return;
            }

            _detailTitle.text = group.Label + " · 成就";
            _detailSummary.text = group.ClaimableCount > 0
                ? $"已领 {group.ClaimedCount}/{group.Total} · 可领 {group.ClaimableCount}"
                : $"已领 {group.ClaimedCount}/{group.Total}";

            _detailModels.Clear();
            _detailModels.AddRange(BuildDetailRows(group.Rows));
            if (_detailModels.Count != _detailViews.Count) RebuildDetailViews();

            for (int i = 0; i < _detailViews.Count && i < _detailModels.Count; i++)
                _detailViews[i].Apply(_detailModels[i]);

            _detailBulk.text = group.ClaimableCount > 0 ? $"全部领取 ({group.ClaimableCount})" : "全部领取";
            _detailBulk.SetEnabled(group.ClaimableCount > 0);

            PositionDetail();
            PanelListFitter.Update(_detailList);
        }

        List<ActionListPanel.RowModel> BuildDetailRows(List<QuestRow> quests)
        {
            var rows = new List<ActionListPanel.RowModel>(quests.Count);

            foreach (QuestRow quest in quests)
            {
                QuestRow target = quest;
                bool unlocked = _session.Quests.IsUnlocked(target);
                bool claimed = _session.Quests.IsClaimed(target);
                bool canClaim = _session.Quests.CanClaim(target);
                int progress = _session.Quests.GetProgress(target);

                string desc = unlocked
                    ? target.desc
                    : "达到「" + RealmName(target.unlockRealm) + "」后解锁";

                rows.Add(new ActionListPanel.RowModel
                {
                    Name = unlocked ? target.name : "？？？",
                    Extra = unlocked ? $"{progress}/{target.target}" : "未解锁",
                    Desc = desc + " · 奖励 " + _session.Quests.DescribeReward(target),
                    Cost = !unlocked ? "达到境界后解锁" : (claimed ? "已领取" : (canClaim ? "奖励可领取" : "进行中")),
                    // 未解锁的行连按钮一起收起，避免留一颗点了没反应的灰按钮
                    PrimaryText = unlocked ? (claimed ? "已领" : "领取") : null,
                    PrimaryEnabled = canClaim,
                    OnPrimary = () =>
                    {
                        bool claimedNow = _session.Quests.Claim(target.id);
                        GameAudio.PlaySfx(claimedNow ? SfxId.QuestClaim : SfxId.ActionFail);
                        if (claimedNow) RefreshRequested?.Invoke();
                    }
                });
            }

            return rows;
        }

        void RebuildDetailViews()
        {
            _detailList.Clear();
            _detailViews.Clear();

            for (int i = 0; i < _detailModels.Count; i++)
            {
                int index = i;
                ActionRowView view = ActionRowView.Create(_rowTemplate);
                view.Apply(_detailModels[i]);

                if (view.Primary != null) view.Primary.clicked += () => InvokeDetail(index);

                _detailViews.Add(view);
                _detailList.Add(view.Root);
            }

            UIFonts.Apply(_detailList);
        }

        void InvokeDetail(int index)
        {
            if (index < 0 || index >= _detailModels.Count) return;

            _detailModels[index].OnPrimary?.Invoke();
            Refresh();
        }

        // ---------------- 领取 ----------------

        void ClaimAllGroups()
        {
            var grants = new List<QuestSystem.RewardGrant>();
            int claimed = _session.Quests.ClaimAll(Category, grants);
            GameAudio.PlaySfx(claimed > 0 ? SfxId.QuestClaim : SfxId.ActionFail);
            RefreshRequested?.Invoke();
            Refresh();
            if (claimed > 0) ShowClaimResult(claimed, grants);
        }

        void ClaimDetailGroup()
        {
            if (!_detailOpen) return;

            QuestGroup group = FindGroup(_detailMetric);
            if (group == null) return;

            var grants = new List<QuestSystem.RewardGrant>();
            int claimed = 0;
            foreach (QuestRow row in group.Rows)
            {
                if (_session.Quests.Claim(row.id, grants)) claimed++;
            }

            GameAudio.PlaySfx(claimed > 0 ? SfxId.QuestClaim : SfxId.ActionFail);
            RefreshRequested?.Invoke();
            Refresh();
            if (claimed > 0) ShowClaimResult(claimed, grants);
        }

        /// <summary>领取后提示具体获得了什么：货币按实际入账数额合并显示，法宝显示中文名。</summary>
        void ShowClaimResult(int claimed, List<QuestSystem.RewardGrant> grants)
        {
            string detail = _session.Quests.DescribeGrants(grants);
            string message = string.IsNullOrEmpty(detail)
                ? $"已领取 {claimed} 项任务奖励。"
                : $"已领取 {claimed} 项任务奖励：\n{detail}";
            DialogRequested?.Invoke("任务奖励", message, "确定", null);
        }

        // ---------------- 标题区状态 ----------------

        void RefreshStatus()
        {
            if (_status == null) return;

            int claimable = _session.Quests.ClaimableCount;
            _status.text = claimable > 0 ? "可领 " + claimable : string.Empty;
            _status.style.display = string.IsNullOrEmpty(_status.text) ? DisplayStyle.None : DisplayStyle.Flex;
        }

        void RefreshSummary()
        {
            if (_summary == null) return;

            int total = 0;
            int claimed = 0;
            foreach (QuestGroup group in _groups)
            {
                total += group.Total;
                claimed += group.ClaimedCount;
            }

            _summary.text = $"成就永久累积（飞升不清空） · 已领 {claimed}/{total}";
        }

        void RefreshBulk()
        {
            if (_bulk == null) return;

            int claimable = _session.Quests.ClaimableCount;
            _bulk.text = claimable > 0 ? $"全部领取 ({claimable})" : "全部领取";
            _bulk.SetEnabled(claimable > 0);
        }

        void OnShellCloseClicked()
        {
            if (_detailOpen)
            {
                CloseGroup();
                return;
            }

            CloseRequested?.Invoke();
        }

        QuestGroup FindGroup(string metric)
        {
            if (metric == null) return null;

            for (int i = 0; i < _groups.Count; i++)
            {
                if (string.Equals(_groups[i].Metric, metric, StringComparison.Ordinal)) return _groups[i];
            }
            return null;
        }

        string RealmName(string realmId)
            => !string.IsNullOrEmpty(realmId) && _session.Configs.Realms.TryGet(realmId, out RealmRow realm)
                ? realm.name
                : realmId;
    }
}
