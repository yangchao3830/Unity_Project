using System;
using System.Collections.Generic;
using Game.Core;
using Game.Framework.Numbers;
using Game.Framework.UI;
using UnityEngine.UIElements;

namespace Game.UI
{
    /// <summary>
    /// 通用升级面板（竖屏 v2.0 稿第三节规范）：
    /// 标题栏（返回 / 标题 / 关闭）+ 标题下方灵石徽章行 + 单列卡片列表 + 可选底部主操作。
    ///
    /// 三个成长面板共用它，差异只在「传入哪些升级项」和「是否有底部操作」。
    /// </summary>
    public sealed class UpgradePanel : UIPanel
    {
        readonly GameSession _session;
        readonly VisualElement _root;
        readonly ScrollView _list;
        readonly Label _stoneValue;
        readonly Button _primaryButton;
        readonly Button _secondaryButton;

        readonly List<string> _upgradeIds = new List<string>();
        readonly Dictionary<string, Label> _levelLabels = new Dictionary<string, Label>();
        readonly Dictionary<string, Label> _costLabels = new Dictionary<string, Label>();
        readonly Dictionary<string, Button> _buttons = new Dictionary<string, Button>();

        readonly Func<string, string> _describe;
        readonly Action _onPrimary;
        readonly VisualTreeAsset _rowTemplate;
        readonly Func<string, int> _groupOf;
        readonly string[] _groupTitles;

        public UpgradePanel(
            string id,
            string title,
            GameSession session,
            VisualElement root,
            IEnumerable<string> upgradeIds,
            Func<string, string> describe = null,
            string primaryText = null,
            Action onPrimary = null,
            VisualTreeAsset rowTemplate = null,
            Func<string, int> groupOf = null,
            string[] groupTitles = null,
            string secondaryText = null,
            Action onSecondary = null)
            : base(id)
        {
            _session = session ?? throw new ArgumentNullException(nameof(session));
            _root = root ?? throw new ArgumentNullException(nameof(root));
            _root.style.display = DisplayStyle.None;

            _describe = describe;
            _onPrimary = onPrimary;
            _rowTemplate = rowTemplate;
            _groupOf = groupOf;
            _groupTitles = groupTitles;

            _list = root.Q<ScrollView>("panel-list");
            _stoneValue = root.Q<VisualElement>("panel-stone")?.Q<Label>("panel-stone-value");
            _primaryButton = root.Q<Button>("panel-primary");
            _secondaryButton = root.Q<Button>("panel-secondary");

            var titleLabel = root.Q<Label>("panel-title");
            if (titleLabel != null) titleLabel.text = title;

            var close = root.Q<Button>("panel-close");
            if (close != null) close.clicked += () => CloseRequested?.Invoke();

            var back = root.Q<Button>("panel-back");
            if (back != null) back.clicked += () => CloseRequested?.Invoke();

            if (_primaryButton != null)
            {
                if (string.IsNullOrEmpty(primaryText))
                {
                    _primaryButton.style.display = DisplayStyle.None;
                }
                else
                {
                    _primaryButton.text = primaryText;
                    _primaryButton.clicked += OnPrimaryClicked;
                }
            }

            if (_secondaryButton != null)
            {
                if (string.IsNullOrEmpty(secondaryText))
                {
                    _secondaryButton.style.display = DisplayStyle.None;
                }
                else
                {
                    _secondaryButton.text = secondaryText;
                    if (onSecondary != null) _secondaryButton.clicked += onSecondary;
                }
            }

            if (upgradeIds != null) _upgradeIds.AddRange(upgradeIds);
        }

        public event Action CloseRequested;

        protected override void OnOpen()
        {
            _root.style.display = DisplayStyle.Flex;
            RebuildRows();
        }

        protected override void OnClose() => _root.style.display = DisplayStyle.None;

        public void Refresh()
        {
            if (!IsVisible) return;

            if (_stoneValue != null)
            {
                BigNumber stone = _session.Currencies.Get(CurrencyIds.SpiritStone);
                _stoneValue.text = NumberFormatter.Format(stone, 0);
            }

            for (int i = 0; i < _upgradeIds.Count; i++)
            {
                string id = _upgradeIds[i];
                if (!_buttons.TryGetValue(id, out var button) || button == null) continue;

                bool atMax = _session.Upgrades.IsMaxLevel(id);
                button.SetEnabled(!atMax && _session.Upgrades.CanUpgrade(id));

                if (_levelLabels.TryGetValue(id, out var levelLabel) && levelLabel != null)
                {
                    int level = _session.Upgrades.GetLevel(id);
                    int maxLevel = _session.Upgrades.GetDefinition(id).MaxLevel;
                    levelLabel.text = atMax ? $"Lv.{level} / {maxLevel} · 满" : $"Lv.{level} / {maxLevel}";
                }

                if (_costLabels.TryGetValue(id, out var costLabel) && costLabel != null)
                {
                    costLabel.text = atMax
                        ? "已满级"
                        : "升级需 ◆" + NumberFormatter.Format(_session.Upgrades.GetNextCost(id), 0);
                }
            }

            if (_primaryButton != null && _primaryButton.style.display != DisplayStyle.None)
                _primaryButton.SetEnabled(AnyAffordable());

            PanelListFitter.Update(_list);
        }

        bool AnyAffordable()
        {
            for (int i = 0; i < _upgradeIds.Count; i++)
            {
                if (!IsUnlocked(_upgradeIds[i])) continue;
                if (_session.Upgrades.CanUpgrade(_upgradeIds[i])) return true;
            }
            return false;
        }

        void RebuildRows()
        {
            if (_list == null) return;

            _list.Clear();
            _levelLabels.Clear();
            _costLabels.Clear();
            _buttons.Clear();

            int lastGroup = int.MinValue;
            for (int i = 0; i < _upgradeIds.Count; i++)
            {
                string id = _upgradeIds[i];
                if (!_session.Upgrades.HasDefinition(id)) continue;
                if (!IsUnlocked(id)) continue;

                if (_groupOf != null)
                {
                    int group = _groupOf(id);
                    if (group != lastGroup)
                    {
                        AddGroupTitle(group);
                        lastGroup = group;
                    }
                }

                AddRow(id, _session.Upgrades.GetDefinition(id).DisplayName);
            }

            // 行是运行时克隆的，创建完再套一次统一字体
            UIFonts.Apply(_list);
            PanelListFitter.Update(_list);
        }

        void AddGroupTitle(int group)
        {
            if (_list == null) return;

            string title = _groupTitles != null && group >= 0 && group < _groupTitles.Length
                ? _groupTitles[group]
                : null;
            if (string.IsNullOrEmpty(title)) return;

            var label = new Label(title);
            label.AddToClassList("group-title");
            _list.Add(label);
        }

        void AddRow(string upgradeId, string displayName)
        {
            // 行结构来自 UpgradeRow.uxml（可在 UI Builder 里直接调），代码只负责填数据
            VisualElement card;
            Label name;
            Label level;
            Label desc;
            Label cost;
            Button button;

            if (_rowTemplate != null)
            {
                card = _rowTemplate.Instantiate();
                name = card.Q<Label>("row-name");
                level = card.Q<Label>("row-level");
                desc = card.Q<Label>("row-desc");
                cost = card.Q<Label>("row-cost");
                button = card.Q<Button>("row-button");
            }
            else
            {
                // 模板缺失时的兜底：纯代码搭一行，保证功能不中断
                card = new VisualElement();
                card.AddToClassList("upgrade-row");

                var titleRow = new VisualElement();
                titleRow.AddToClassList("row-title-line");
                name = new Label();
                name.AddToClassList("upgrade-name");
                level = new Label();
                level.AddToClassList("upgrade-level");
                titleRow.Add(name);
                titleRow.Add(level);

                desc = new Label();
                desc.AddToClassList("upgrade-desc");

                var actionRow = new VisualElement();
                actionRow.AddToClassList("row-action-line");
                cost = new Label();
                cost.AddToClassList("upgrade-cost");
                button = new Button();
                button.AddToClassList("upgrade-button");
                actionRow.Add(cost);
                actionRow.Add(button);

                card.Add(titleRow);
                card.Add(desc);
                card.Add(actionRow);
            }

            if (name != null) name.text = displayName;
            if (level != null) level.text = "Lv.0";
            if (desc != null) desc.text = _describe != null ? _describe(upgradeId) : string.Empty;
            if (cost != null) cost.text = "升级需 ◆0";

            if (level != null) _levelLabels[upgradeId] = level;
            if (cost != null) _costLabels[upgradeId] = cost;

            if (button != null)
            {
                button.clicked += () => OnUpgradeClicked(upgradeId);
                _buttons[upgradeId] = button;
            }

            _list.Add(card);
        }

        void OnUpgradeClicked(string upgradeId)
        {
            bool ok = _session.Upgrades.TryUpgrade(upgradeId);
            GameAudio.PlaySfx(ok ? SfxId.Upgrade : SfxId.ActionFail);
            if (ok) Refresh();
        }

        void OnPrimaryClicked()
        {
            // 一键升级：按列表顺序把当前买得起的都升掉（刷新时自然重算下一级花费）
            bool any = false;
            for (int i = 0; i < _upgradeIds.Count; i++)
            {
                string id = _upgradeIds[i];
                if (!IsUnlocked(id)) continue;
                while (_session.Upgrades.CanUpgrade(id))
                {
                    if (!_session.Upgrades.TryUpgrade(id)) break;
                    any = true;
                }
            }

            if (any) Refresh();
            GameAudio.PlaySfx(any ? SfxId.Upgrade : SfxId.ActionFail);
            _onPrimary?.Invoke();
        }

        bool IsUnlocked(string upgradeId) => _session.IsUpgradeUnlocked(upgradeId);
    }
}
