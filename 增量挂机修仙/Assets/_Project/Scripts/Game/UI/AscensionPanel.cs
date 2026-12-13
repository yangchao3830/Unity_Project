using System;
using System.Collections.Generic;
using Game.Core;
using Game.Data;
using Game.Framework.Numbers;
using Game.Framework.UI;
using UnityEngine.UIElements;

namespace Game.UI
{
    /// <summary>
    /// 飞升台（设计稿 2.6）：展示本轮成就、天赋点收益、天赋树，并触发飞升确认。
    ///
    /// 飞升不可撤销，所以这里只负责"算给玩家看 + 发请求"，
    /// 真正的二次确认交给主界面的 DialogPanel（设计稿 3.6）。
    /// 入口常驻可点：没到化神也能进来查看条件、用已有的天赋点升级天赋。
    /// </summary>
    public sealed class AscensionPanel : UIPanel
    {
        readonly GameSession _session;
        readonly VisualElement _root;
        readonly ScrollView _list;
        readonly Label _summary;
        readonly Label _reward;
        readonly Button _confirm;

        readonly Dictionary<string, TalentRow> _rowConfigs = new Dictionary<string, TalentRow>();
        readonly Dictionary<string, Label> _levelLabels = new Dictionary<string, Label>();
        readonly Dictionary<string, Label> _costLabels = new Dictionary<string, Label>();
        readonly Dictionary<string, Button> _buttons = new Dictionary<string, Button>();

        readonly Dictionary<string, CodexRow> _codexRows = new Dictionary<string, CodexRow>();
        readonly Dictionary<string, Label> _codexCostLabels = new Dictionary<string, Label>();
        readonly Dictionary<string, Button> _codexButtons = new Dictionary<string, Button>();

        readonly Button _tabTalents;
        readonly Button _tabCodex;

        readonly VisualElement _codexDrawBar;
        readonly Label _codexDrawInfo;
        readonly Button _codexDrawButton;

        /// <summary>上一次随机兑换结果文案；为空时兑换条显示默认花费说明。</summary>
        string _drawResultText;

        /// <summary>当前页签：false=天赋，true=修炼图鉴。</summary>
        bool _codexMode;

        public AscensionPanel(GameSession session, VisualElement root) : base("ascension")
        {
            _session = session ?? throw new ArgumentNullException(nameof(session));
            _root = root ?? throw new ArgumentNullException(nameof(root));
            _root.style.display = DisplayStyle.None;

            _list = root.Q<ScrollView>("panel-list");
            _summary = root.Q<Label>("ascension-summary");
            _reward = root.Q<Label>("ascension-reward");
            _confirm = root.Q<Button>("ascension-confirm");

            _tabTalents = root.Q<Button>("ascension-tab-talents");
            _tabCodex = root.Q<Button>("ascension-tab-codex");
            if (_tabTalents != null) _tabTalents.clicked += () => SetCodexMode(false);
            if (_tabCodex != null) _tabCodex.clicked += () => SetCodexMode(true);

            _codexDrawBar = root.Q<VisualElement>("ascension-codex-draw");
            _codexDrawInfo = root.Q<Label>("ascension-codex-draw-info");
            _codexDrawButton = root.Q<Button>("ascension-codex-draw-button");
            if (_codexDrawButton != null) _codexDrawButton.clicked += OnDrawCodexClicked;
            if (_codexDrawBar != null) _codexDrawBar.style.display = DisplayStyle.None;

            var close = root.Q<Button>("panel-close");
            if (close != null) close.clicked += () => CloseRequested?.Invoke();
            if (_confirm != null) _confirm.clicked += () => AscendRequested?.Invoke();
        }

        public event Action CloseRequested;
        public event Action AscendRequested;

        protected override void OnOpen()
        {
            _root.style.display = DisplayStyle.Flex;
            if (_codexDrawBar != null)
                _codexDrawBar.style.display = _codexMode ? DisplayStyle.Flex : DisplayStyle.None;
            RebuildList();
            Refresh();
        }

        protected override void OnClose() => _root.style.display = DisplayStyle.None;

        void RebuildList()
        {
            if (_codexMode) RebuildCodex();
            else RebuildTalents();
        }

        void SetCodexMode(bool codexMode)
        {
            if (_codexMode == codexMode) return;

            _codexMode = codexMode;
            _drawResultText = null;
            if (_codexDrawBar != null)
                _codexDrawBar.style.display = codexMode ? DisplayStyle.Flex : DisplayStyle.None;
            _tabTalents?.EnableInClassList("selected", !codexMode);
            _tabCodex?.EnableInClassList("selected", codexMode);
            RebuildList();
            Refresh();
        }

        public void Refresh()
        {
            if (!IsVisible) return;

            BigNumber totalGained = _session.TotalCultivationGained;
            BigNumber requirement = _session.AscensionRequirement;
            BigNumber talentPoints = _session.Currencies.Get(CurrencyIds.TalentPoints);
            int ascensions = _session.Save.meta.ascensionCount;

            if (_summary != null)
            {
                // 底部抽屉纵向空间紧：5 项信息并成 3 行（每行两组），给下方天赋/图鉴列表多留高度
                _summary.text =
                    $"当前境界：{_session.Realms.DisplayName}　　累计获得修为：{NumberFormatter.Format(totalGained, 1)}\n" +
                    $"飞升门槛：{NumberFormatter.Format(requirement, 1)}　　累计飞升：{ascensions} 次\n" +
                    $"天赋点：{NumberFormatter.Format(talentPoints, 1)}　　修炼图鉴：{_session.AscensionCodex.OwnedCount}/{_session.AscensionCodex.TotalCount}";
            }

            if (_reward != null)
            {
                BigNumber preview = _session.ComputeAscensionReward();
                _reward.text = _session.CanAscend
                    ? $"飞升可获得天赋点 +{NumberFormatter.Format(preview, 0)}"
                    : "尚未满足飞升条件：" + _session.GetAscensionHint();
            }

            if (_confirm != null) _confirm.SetEnabled(_session.CanAscend);

            if (_codexMode)
            {
                RefreshCodex();
                RefreshCodexDrawBar();
            }
            else
            {
                foreach (var pair in _buttons)
                {
                    string id = pair.Key;
                    Button button = pair.Value;
                    if (button == null) continue;

                    bool atMax = _session.Talents.IsMaxLevel(id);
                    button.SetEnabled(!atMax && _session.Talents.CanUpgrade(id));

                    if (_levelLabels.TryGetValue(id, out Label levelLabel) && levelLabel != null)
                    {
                        levelLabel.text = $"Lv.{_session.Talents.GetLevel(id)} / {GetMaxLevel(id)}";
                    }

                    if (_costLabels.TryGetValue(id, out Label costLabel) && costLabel != null)
                    {
                        costLabel.text = atMax
                            ? "已满级"
                            : $"升级需 {NumberFormatter.Format(_session.Talents.GetNextCost(id), 0)} 天赋点";
                    }
                }
            }

            PanelListFitter.Update(_list);
        }

        int GetMaxLevel(string talentId)
            => _rowConfigs.TryGetValue(talentId, out TalentRow row)
                ? row.maxLevel
                : _session.Talents.GetDefinition(talentId).MaxLevel;

        void RebuildTalents()
        {
            if (_list == null) return;

            _list.Clear();
            _rowConfigs.Clear();
            _levelLabels.Clear();
            _costLabels.Clear();
            _buttons.Clear();

            int ascensions = _session.Save.meta.ascensionCount;

            foreach (TalentRow row in _session.Configs.Talents.Rows)
            {
                // 未解锁的天赋不显示，避免一次飞升就看到一堆灰按钮
                if (ascensions < row.unlockAscension) continue;
                AddTalentRow(row);
            }

            UIFonts.Apply(_list);
        }

        void AddTalentRow(TalentRow row)
        {
            // 与 UpgradeRow.uxml 同一套卡片结构：标题行（图标 + 名称 + Lv.x / 上限）、说明行、操作行
            _rowConfigs[row.id] = row;

            var card = new VisualElement();
            card.AddToClassList("upgrade-row");

            var titleLine = new VisualElement();
            titleLine.AddToClassList("row-title-line");

            var nameLine = new VisualElement();
            nameLine.AddToClassList("row-name-line");

            // 图标底图走 USS 逐名规则：#talent-icon-<天赋ID>
            var icon = new VisualElement();
            icon.name = "talent-icon-" + row.id;
            icon.AddToClassList("talent-icon");

            var name = new Label(row.name);
            name.AddToClassList("upgrade-name");

            nameLine.Add(icon);
            nameLine.Add(name);

            var level = new Label($"Lv.0 / {row.maxLevel}");
            level.AddToClassList("upgrade-level");
            _levelLabels[row.id] = level;

            titleLine.Add(nameLine);
            titleLine.Add(level);

            var desc = new Label(DescribeEffect(row));
            desc.AddToClassList("upgrade-desc");

            var actionLine = new VisualElement();
            actionLine.AddToClassList("row-action-line");

            var cost = new Label("升级需 1 天赋点");
            cost.AddToClassList("upgrade-cost");
            _costLabels[row.id] = cost;

            var button = new Button(() => OnTalentClicked(row.id)) { text = "升级" };
            button.AddToClassList("upgrade-button");
            _buttons[row.id] = button;

            actionLine.Add(cost);
            actionLine.Add(button);

            card.Add(titleLine);
            card.Add(desc);
            card.Add(actionLine);
            _list.Add(card);
        }

        void RebuildCodex()
        {
            if (_list == null) return;

            _list.Clear();
            _codexRows.Clear();
            _codexCostLabels.Clear();
            _codexButtons.Clear();

            foreach (CodexRow row in _session.AscensionCodex.Definitions)
            {
                AddCodexRow(row);
            }

            UIFonts.Apply(_list);
        }

        void AddCodexRow(CodexRow row)
        {
            // 与天赋行同一套卡片结构；图鉴无等级概念，标题行 = 图标 + 名称
            _codexRows[row.id] = row;

            var card = new VisualElement();
            card.AddToClassList("upgrade-row");

            var titleLine = new VisualElement();
            titleLine.AddToClassList("row-title-line");

            var nameLine = new VisualElement();
            nameLine.AddToClassList("row-name-line");

            // 图标底图走 USS 逐名规则：#codex-icon-<图鉴ID>
            var icon = new VisualElement();
            icon.name = "codex-icon-" + row.id;
            icon.AddToClassList("codex-icon");

            var name = new Label(row.name);
            name.AddToClassList("upgrade-name");

            nameLine.Add(icon);
            nameLine.Add(name);
            titleLine.Add(nameLine);

            var desc = new Label(DescribeEffect(row));
            desc.AddToClassList("upgrade-desc");

            var actionLine = new VisualElement();
            actionLine.AddToClassList("row-action-line");

            var cost = new Label(CostText(row));
            cost.AddToClassList("upgrade-cost");
            _codexCostLabels[row.id] = cost;

            var button = new Button(() => OnCodexClicked(row.id)) { text = "兑换" };
            button.AddToClassList("upgrade-button");
            _codexButtons[row.id] = button;

            actionLine.Add(cost);
            actionLine.Add(button);

            card.Add(titleLine);
            card.Add(desc);
            card.Add(actionLine);
            _list.Add(card);
        }

        void RefreshCodex()
        {
            foreach (var pair in _codexButtons)
            {
                string id = pair.Key;
                Button button = pair.Value;
                if (button == null || !_codexRows.TryGetValue(id, out CodexRow row) || row == null) continue;

                bool owned = _session.AscensionCodex.IsOwned(id);
                bool affordable = _session.Currencies.CanAfford(
                    CurrencyIds.TalentPoints, new BigNumber(row.cost));

                button.SetEnabled(!owned && affordable);
                button.text = owned ? "已收录" : "兑换";

                if (_codexCostLabels.TryGetValue(id, out Label costLabel) && costLabel != null)
                {
                    costLabel.text = owned ? "永久生效" : CostText(row);
                }
            }
        }

        void OnCodexClicked(string codexId)
        {
            bool ok = _session.AscensionCodex.TryPurchase(codexId);
            GameAudio.PlaySfx(ok ? SfxId.CodexUnlock : SfxId.ActionFail);
            if (ok)
            {
                // 图鉴与天赋同为永久修饰器，必须走 session 统一重算入口
                _session.RebuildStats();
                Refresh();
            }
        }

        /// <summary>随机兑换条：集齐或天赋点不足时按钮置灰，文案展示花费 / 上次抽取结果。</summary>
        void RefreshCodexDrawBar()
        {
            if (_codexDrawButton == null) return;

            AscensionCodexSystem codex = _session.AscensionCodex;
            BigNumber cost = codex.DrawCost;
            bool affordable = _session.Currencies.CanAfford(CurrencyIds.TalentPoints, cost);

            _codexDrawButton.SetEnabled(!codex.IsComplete && affordable);
            _codexDrawButton.text = codex.IsComplete ? "已集齐" : "随机兑换";

            if (_codexDrawInfo != null)
            {
                _codexDrawInfo.text = _drawResultText ?? DrawHintText(cost, codex.DrawRefundRatio);
            }
        }

        static string DrawHintText(BigNumber cost, double refundRatio)
        {
            BigNumber refund = cost * new BigNumber(refundRatio);
            return $"随机抽取 1 件图鉴 · {NumberFormatter.Format(cost, 0)} 天赋点 · " +
                   $"重复收录返还 {NumberFormatter.Format(refund, 0)} 天赋点";
        }

        void OnDrawCodexClicked()
        {
            AscensionCodexSystem.DrawResult result = _session.AscensionCodex.TryDrawRandom();
            if (result == null)
            {
                GameAudio.PlaySfx(SfxId.ActionFail);
                Refresh();
                return;
            }

            GameAudio.PlaySfx(result.IsNew ? SfxId.CodexUnlock : SfxId.GachaCommon);
            if (result.IsNew)
            {
                // 新图鉴是永久修饰器，走 session 统一重算入口
                _session.RebuildStats();
            }

            _drawResultText = result.IsNew
                ? $"随机兑换获得：{result.Row.name}"
                : $"重复收录：{result.Row.name}，返还 {NumberFormatter.Format(result.Refund, 0)} 天赋点";
            Refresh();
        }

        /// <summary>图鉴兑换价文案。</summary>
        static string CostText(CodexRow row)
            => $"兑换需 {NumberFormatter.Format(new BigNumber(row.cost), 0)} 天赋点";

        /// <summary>图鉴加成说明：与天赋同一套 effectKind 语义，但买断制无 /级 后缀。</summary>
        static string DescribeEffect(CodexRow row)
        {
            string statName = StatIds.DisplayName(row.effectStatId);
            string value = row.effectValue.ToString("0.##");

            switch (row.effectKind)
            {
                case 1: // 加值
                    return $"{statName} +{value}";
                case 3: // 乘法
                case 4: // 最终乘法
                    return $"{statName} ×{value}";
                default: // 2 = 百分比
                    return $"{statName} +{(row.effectValue * 100).ToString("0.##")}%";
            }
        }

        /// <summary>天赋说明：属性名走中文映射，加成类型决定 +/× 与百分号，不直接露出英文 ID。</summary>
        static string DescribeEffect(TalentRow row)
        {
            string statName = StatIds.DisplayName(row.effectStatId);
            string value = row.effectValuePerLevel.ToString("0.##");

            switch (row.effectKind)
            {
                case 1: // 加值
                    return $"{statName} +{value}/级";
                case 3: // 乘法
                case 4: // 最终乘法
                    return $"{statName} ×{value}/级";
                default: // 2 = 百分比
                    return $"{statName} +{(row.effectValuePerLevel * 100).ToString("0.##")}%/级";
            }
        }

        void OnTalentClicked(string talentId)
        {
            bool ok = _session.Talents.TryUpgrade(talentId);
            GameAudio.PlaySfx(ok ? SfxId.Upgrade : SfxId.ActionFail);
            if (ok)
            {
                // 天赋是本轮也生效的永久修饰器，必须重算属性；
                // 走 session 的统一入口，避免丢掉 buff/塔里程碑/洞府加成（批次⑤）
                _session.RebuildStats();
                Refresh();
            }
        }
    }
}
