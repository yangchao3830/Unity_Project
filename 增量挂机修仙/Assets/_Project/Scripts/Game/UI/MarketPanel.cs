using System;
using System.Collections.Generic;
using System.Linq;
using Game.Core;
using Game.Data;
using Game.Framework.Numbers;
using Game.Framework.UI;
using UnityEngine;
using UnityEngine.UIElements;

namespace Game.UI
{
    /// <summary>
    /// Market panel v2 (user rework 2026-12-04).
    /// Rows show an item icon (pills icon_pill_*, artifacts ui_artifact_*, skills skill-icon-*) plus the effect in a second column (pill = timed buff, artifact = main stat, skill = per-level growth).
    /// Shop and inventory are separated: panel-list holds tabs + refresh bar + 5 shelves;
    /// market-inv-pane is a sibling node in the panel shell with its own scroll and icon grid;
    /// each tab shows the matching owned items; the exchange tab hides the inventory pane.
    /// Clicking an icon opens an info box (name / tier / count / effect + sell button).
    /// Artifact inventory lists every instance separately (random affixes differ, so same-name pieces never stack);
    /// artifacts and skills are sellable: artifact = 30% of tier price (equipped instances protected, sold by uid),
    /// skill = 80% of total upgrade cost (purchase price is sunk, which prevents arbitrage).
    /// </summary>
    public sealed class MarketPanel : UIPanel
    {
        static readonly string[] TabTitles = { "丹药", "法宝", "功法", "兑换" };
        static readonly string[] ConvertNames = { "小额（60 秒修为）", "中额（10 分钟修为）", "大额（60 分钟修为）" };

        readonly GameSession _session;
        readonly VisualElement _root;
        readonly ScrollView _list;
        readonly Label _stoneValue;
        readonly VisualElement _invPane;
        readonly ScrollView _invScroll;
        readonly Label _invTitle;
        readonly List<DynBinding> _dynamic = new List<DynBinding>(16);

        int _activeTab;
        int _seenVersion = -1;
        int _seenTab = -1;

        // Inventory item detail overlay (matches skill-detail styling; not a DialogPanel message box).
        MarketEntryKind _detailKind;
        string _detailId;
        /// <summary>Artifact detail target: the concrete instance uid (same-name pieces have different affixes).</summary>
        long _detailArtifactUid;
        VisualElement _detailOverlay;
        bool _sellArmed;
        IVisualElementScheduledItem _sellArmReset;

        // 丹药详情专用：使用按钮，由 Refresh 每帧驱动冷却倒计时。
        Button _detailUseButton;

        // 坊市货架商品详情：非空表示当前详情来自货架（操作行显示购买而非出售）。
        MarketSystem.StockItem _detailShelfItem;
        Button _detailBuyButton;

        readonly struct DynBinding
        {
            public readonly TextElement Target;
            public readonly Func<string> Text;
            public readonly Func<bool> Enabled;

            public DynBinding(TextElement target, Func<string> text, Func<bool> enabled = null)
            {
                Target = target;
                Text = text;
                Enabled = enabled;
            }
        }

        public MarketPanel(string id, string title, GameSession session, VisualElement root)
            : base(id)
        {
            _session = session ?? throw new ArgumentNullException(nameof(session));
            _root = root ?? throw new ArgumentNullException(nameof(root));
            _root.style.display = DisplayStyle.None;

            _list = root.Q<ScrollView>("panel-list");
            _stoneValue = root.Q<VisualElement>("panel-stone")?.Q<Label>("panel-stone-value");

            var titleLabel = root.Q<Label>("panel-title");
            if (titleLabel != null) titleLabel.text = title;

            var close = root.Q<Button>("panel-close");
            if (close != null) close.clicked += () => CloseRequested?.Invoke();

            var back = root.Q<Button>("panel-back");
            if (back != null) back.clicked += () => CloseRequested?.Invoke();

            var primary = root.Q<Button>("panel-primary");
            if (primary != null) primary.style.display = DisplayStyle.None;
            var secondary = root.Q<Button>("panel-secondary");
            if (secondary != null) secondary.style.display = DisplayStyle.None;

            // Inventory pane: sibling of panel-list (shop and inventory scroll independently).
            if (_list != null && _list.parent != null)
            {
                _invPane = new VisualElement();
                _invPane.AddToClassList("market-inv-pane");

                _invTitle = new Label("背包");
                _invTitle.AddToClassList("market-inv-title");
                _invPane.Add(_invTitle);

                // Inventory pane has a fixed height (USS .market-inv-pane) and scrolls internally when cells overflow,
                // so the shelf above is no longer squeezed (real bug 2026-12-05: shelf compressed to 436px at 30 items).
                _invScroll = new ScrollView();
                _invScroll.AddToClassList("market-inv-scroll");
                _invScroll.horizontalScrollerVisibility = ScrollerVisibility.Hidden;
                _invScroll.verticalScrollerVisibility = ScrollerVisibility.Auto;
                _invPane.Add(_invScroll);

                _list.parent.Add(_invPane);
            }
        }

        public event Action CloseRequested;

        /// <summary>Result / info dialog (shown by MainScreenController.ShowDialog): title, body, button text, button callback (null = OK only).</summary>
        public event Action<string, string, string, Action> DialogRequested;

        protected override void OnOpen()
        {
            _activeTab = MarketSystem.TabPills;
            _root.style.display = DisplayStyle.Flex;
            RebuildAll();
        }

        protected override void OnClose() => _root.style.display = DisplayStyle.None;

        public void Refresh()
        {
            if (!IsVisible) return;

            if (_stoneValue != null)
                _stoneValue.text = NumberFormatter.Format(_session.Currencies.Get(CurrencyIds.SpiritStone), 0);

            // 免费刷新到期：主动补货并重置倒计时（EnsureStockReady 内部完成），否则界面只显示「免费刷新已就绪」但货架不会自动更新。
            if (_session.Market.FreeRefreshDue)
                _session.Market.EnsureStockReady();

            if (_session.Market.Version != _seenVersion || _seenTab != _activeTab)
            {
                RebuildAll();
                return;
            }

            UpdateDetailUseButton();
            UpdateDetailBuyButton();

            foreach (DynBinding binding in _dynamic)
            {
                if (binding.Text != null && binding.Target != null) binding.Target.text = binding.Text();
                if (binding.Enabled != null && binding.Target is Button button) button.SetEnabled(binding.Enabled());
            }
        }

        void Bind(TextElement target, Func<string> text, Func<bool> enabled = null)
        {
            _dynamic.Add(new DynBinding(target, text, enabled));
            if (text != null) target.text = text();
            if (enabled != null && target is Button button) button.SetEnabled(enabled());
        }

        void RebuildAll()
        {
            if (_list == null) return;

            _list.Clear();
            _dynamic.Clear();
            CloseDetail();

            AddTabBar();
            if (_activeTab == MarketSystem.TabExchange)
            {
                AddExchangeSection();
                // Exchange tab has no inventory pane, so the shop area takes all remaining height.
                _list.style.flexGrow = 1;
                _list.style.flexShrink = 1;
                if (_invPane != null) _invPane.style.display = DisplayStyle.None;
            }
            else
            {
                // The refresh bar is added only once inside AddShopSections (calling from both places caused a duplicate-bar bug).
                AddShopSections();
                // Shop area takes the remaining height: 5 shelves (658px) still fit inside the viewport, so the scroll range stays 0;
                // the fixed-height inventory pane scrolls internally and no longer squeezes the shelf.
                _list.style.flexGrow = 1;
                _list.style.flexShrink = 1;
                // Clear the scroll-lock min-height left over by the exchange tab (inline styles are not reset by RebuildAll).
                _list.contentContainer.style.minHeight = 0;
                if (_invPane != null)
                {
                    _invPane.style.display = DisplayStyle.Flex;
                    _invPane.style.flexGrow = 0;
                    _invPane.style.flexShrink = 0;
                    BuildInventoryPane();
                }
            }

            UIFonts.Apply(_root);
            // Shop tabs must not call PanelListFitter: it inflates the content min-height to the viewport,
            // which feeds back into the list and pushes the panel out of bounds (observed 2026-12-05).
            // The exchange tab fills the panel and may underflow one screen, so it keeps the scroll lock to prevent free dragging.
            if (_activeTab == MarketSystem.TabExchange) PanelListFitter.Update(_list);

            _seenVersion = _session.Market.Version;
            _seenTab = _activeTab;
        }

        void AddTabBar()
        {
            var bar = new VisualElement();
            bar.AddToClassList("market-tab-bar");

            for (int i = 0; i < TabTitles.Length; i++)
            {
                int index = i;
                var tab = new Button(() =>
                {
                    if (_activeTab == index) return;
                    _activeTab = index;
                    RebuildAll();
                });
                tab.text = TabTitles[i];
                tab.AddToClassList("market-tab");
                if (i == _activeTab) tab.AddToClassList("market-tab-active");
                bar.Add(tab);
            }

            _list.Add(bar);
        }

        void AddShopSections()
        {
            AddRefreshBar();
            AddTitle(_activeTab == MarketSystem.TabPills ? "坊市 · 丹药"
                : _activeTab == MarketSystem.TabArtifacts ? "坊市 · 法宝" : "坊市 · 功法");

            List<MarketSystem.StockItem> stock = _session.Market.GetStock(_activeTab);

            // 功法货架全空只可能是当前境界没有任何已解锁功法；已拥有的功法会重复上架，不再出现「全收集」死路。
            if (_activeTab == MarketSystem.TabSkills && stock.TrueForAll(i => i.Kind == MarketEntryKind.Empty))
            {
                AddHint("当前境界暂无已解锁功法，提升境界可解锁更多功法。");
                return;
            }

            foreach (MarketSystem.StockItem item in stock)
                AddStockRow(item);
        }

        void AddTitle(string text)
        {
            var label = new Label(text);
            label.AddToClassList("group-title");
            _list.Add(label);
        }

        void AddHint(string text)
        {
            var label = new Label(text);
            label.AddToClassList("market-hint");
            _list.Add(label);
        }

        void AddRefreshBar()
        {
            var bar = new VisualElement();
            bar.AddToClassList("market-refresh-bar");

            var refresh = new Button(() =>
            {
                bool refreshed = _session.Market.TryManualRefresh();
                GameAudio.PlaySfx(refreshed ? SfxId.Refresh : SfxId.ActionFail);
                if (!refreshed)
                    ShowInfo("灵石不足", "手动刷新需要更多灵石，稍后再试。");
                RebuildAll();
            });
            refresh.AddToClassList("market-refresh-button");
            Bind(refresh,
                () => $"刷新 ◇{NumberFormatter.Format(_session.Market.GetRefreshCost(), 0)}",
                () => _session.Market.GetRefreshCost() <= _session.Currencies.Get(CurrencyIds.SpiritStone));
            bar.Add(refresh);

            var free = new Label();
            free.AddToClassList("market-refresh-free");
            Bind(free, () =>
            {
                long remainTicks = _session.Market.FreeRefreshAtTicks - DateTime.UtcNow.Ticks;
                if (remainTicks <= 0) return "免费刷新已就绪";
                TimeSpan t = TimeSpan.FromTicks(remainTicks);
                return $"免费刷新 {t.Hours:00}:{t.Minutes:00}:{t.Seconds:00}";
            });
            bar.Add(free);

            _list.Add(bar);
        }

        /// <summary>Shelf row: icon + name / tier + effect + price + buy.</summary>
        void AddStockRow(MarketSystem.StockItem item)
        {
            var row = new VisualElement();
            row.AddToClassList("market-row");
            if (item.Kind == MarketEntryKind.Empty) row.AddToClassList("market-row-empty");

            if (item.Kind != MarketEntryKind.Empty)
            {
                var icon = new VisualElement();
                icon.AddToClassList("market-row-icon");
                var iconClass = IconClassOf(item.Kind, item.ItemId);
                if (!string.IsNullOrEmpty(iconClass)) icon.AddToClassList(iconClass);
                row.Add(icon);
            }

            var info = new VisualElement();
            info.AddToClassList("market-row-info");
            var name = new Label(item.Kind == MarketEntryKind.Empty || item.Tier <= 0
                ? item.Name
                : $"{item.Name} · {SkillLoadoutSystem.QualityNames[item.Tier]}");
            name.AddToClassList("market-row-name");
            name.AddToClassList("market-q" + Math.Max(item.Tier, 1));
            var desc = new Label(StockEffectText(item));
            desc.AddToClassList("market-row-desc");
            info.Add(name);
            info.Add(desc);
            row.Add(info);

            if (item.Kind != MarketEntryKind.Empty)
            {
                // 整行可点击：与背包格子一致，点击打开详情浮层；购买按钮自身不触发。
                row.AddToClassList("market-row-clickable");
                row.RegisterCallback<ClickEvent>(evt =>
                {
                    if (IsInsideButton(evt.target as VisualElement)) return;
                    OpenShelfDetail(item);
                });

                var price = new Label($"◇{NumberFormatter.Format(item.Price, 0)}{(item.Amount > 1 ? $" ×{item.Amount}" : string.Empty)}");
                price.AddToClassList("market-row-price");
                row.Add(price);

                var buy = new Button(() =>
                {
                    bool bought = _session.Market.TryBuy(_activeTab, item.Slot);
                    GameAudio.PlaySfx(bought ? SfxId.Buy : SfxId.ActionFail);
                    if (!bought)
                        ShowInfo("无法购买", "灵石不足、背包已满或商品已售出。");
                    RebuildAll();
                });
                buy.AddToClassList("market-buy-button");
                buy.text = "购买";
                Bind(buy, null, () => item.Price <= _session.Currencies.Get(CurrencyIds.SpiritStone) && item.CanBuy);
                row.Add(buy);
            }

            _list.Add(row);
        }

        /// <summary>Shelf icon class: pills / artifacts use the generated market-icon-*; skills reuse SkillPanel's skill-icon-*.</summary>
        string IconClassOf(MarketEntryKind kind, string itemId)
        {
            switch (kind)
            {
                case MarketEntryKind.Pill:
                case MarketEntryKind.Artifact:
                    return "market-icon-" + itemId;
                case MarketEntryKind.Skill:
                    return "skill-icon-" + itemId;
                default:
                    return null; // 空货架无专属图标，保留底座样式
            }
        }

        /// <summary>Shelf second column: effect information of the item (user rework requirement).</summary>
        string StockEffectText(MarketSystem.StockItem item)
        {
            switch (item.Kind)
            {
                case MarketEntryKind.Pill:
                    string effect = _session.Configs.Pills.TryGet(item.ItemId, out PillRow pill)
                        ? PillEffectText(pill)
                        : string.Empty;
                    double ratio = 1;
                    var entry = _session.Save.run.marketStock?.FirstOrDefault(e => e != null && e.tab == _activeTab && e.slot == item.Slot);
                    if (entry != null && entry.priceRatio > 0) ratio = entry.priceRatio;
                    return string.IsNullOrEmpty(effect) ? $"炼制价 ×{ratio:0.#}" : $"{effect} · 炼制价 ×{ratio:0.#}";

                case MarketEntryKind.Artifact:
                    return _session.Configs.Artifacts.TryGet(item.ItemId, out ArtifactRow artifact)
                        ? $"主属性：{StatIds.DisplayName(artifact.mainStatId)}"
                        : "成品法宝";

                case MarketEntryKind.Skill:
                    return _session.Configs.Skills.TryGet(item.ItemId, out SkillRow skill)
                        ? SkillEffectText(skill.effectStatId, skill.effectValuePerLevel, skill.effectKind)
                        : "功法成长线";

                default:
                    return "该品级暂无满足条件的商品";
            }
        }

        string PillEffectText(PillRow pill)
        {
            IReadOnlyList<PillEffectRow> effects = _session.Pills.EffectsOf(pill.id);
            if (effects.Count == 0) return string.Empty;

            var parts = new List<string>(effects.Count);
            for (int i = 0; i < effects.Count; i++)
            {
                PillEffectRow effect = effects[i];
                if (effect == null || string.IsNullOrEmpty(effect.statId)) continue;

                string value = effect.effectKind == 2
                    ? $"+{effect.effectValue * 100:0.#}%"
                    : $"+{effect.effectValue:0.##}";
                parts.Add($"{StatIds.DisplayName(effect.statId)} {value}");
            }

            return parts.Count == 0 ? string.Empty : $"{string.Join("、", parts)} / {pill.durationSeconds:0} 秒";
        }

        string SkillEffectText(string statId, double perLevel, int effectKind)
        {
            string value = effectKind == 2 ? $"+{perLevel * 100:0.#}%" : $"+{perLevel:0.##}";
            return $"{StatIds.DisplayName(statId)} 每级 {value}";
        }

        void ShowInfo(string title, string message)
            => DialogRequested?.Invoke(title, message, "确定", null);

        // ---------------- Inventory pane (icon grid) ----------------

        void BuildInventoryPane()
        {
            if (_invScroll == null || _invTitle == null) return;

            _invScroll.Clear();
            // Return to the top after a tab switch / rebuild; otherwise the previous tab's scroll offset leaves blank space.
            _invScroll.scrollOffset = Vector2.zero;
            var grid = new VisualElement();
            grid.AddToClassList("market-inv-grid");
            _invScroll.Add(grid);

            switch (_activeTab)
            {
                case MarketSystem.TabPills:
                    _invTitle.text = "背包 · 丹药（点击图标查看与卖出）";
                    BuildPillTiles(grid);
                    break;
                case MarketSystem.TabArtifacts:
                    _invTitle.text = "背包 · 法宝（点击图标查看与卖出）";
                    BuildArtifactTiles(grid);
                    break;
                default:
                    _invTitle.text = "背包 · 功法（点击图标查看与卖出）";
                    BuildSkillTiles(grid);
                    break;
            }
        }

        void AddTile(VisualElement grid, string iconClass, string name, string badge, bool equipped, int tier, Action onClick)
        {
            var tile = new Button(onClick);
            tile.AddToClassList("market-tile");

            var icon = new VisualElement();
            icon.AddToClassList("market-tile-icon");
            if (!string.IsNullOrEmpty(iconClass)) icon.AddToClassList(iconClass);
            tile.Add(icon);

            // 底部显示物品名字；等级 / 数量 / 词条数作为徽章叠在图标左上，上阵角标在右上
            var nameLabel = new Label(name ?? string.Empty);
            nameLabel.AddToClassList("market-tile-name");
            tile.Add(nameLabel);

            if (!string.IsNullOrEmpty(badge))
            {
                var count = new Label(badge);
                count.AddToClassList("market-tile-count");
                tile.Add(count);
            }

            if (equipped)
            {
                var mark = new Label("阵");
                mark.AddToClassList("market-tile-mark");
                tile.Add(mark);
            }

            if (tier >= 1 && tier <= 4) tile.AddToClassList("market-tile-q" + tier);
            grid.Add(tile);
        }

        void BuildPillTiles(VisualElement grid)
        {
            bool any = false;
            foreach (PillRow pill in _session.Configs.Pills.Rows)
            {
                int count = _session.Inventory.Get(pill.id);
                if (count <= 0) continue;
                any = true;
                AddTile(grid, "market-icon-" + pill.id, pill.name, "×" + count, false, 0, () => OpenItemDetail(MarketEntryKind.Pill, pill.id));
            }
            if (!any) _invScroll.Add(MakeHint("背包里还没有丹药。"));
        }

        /// <summary>
        /// One tile per artifact instance: affixes are rolled per piece, so same-name artifacts never merge into a ×N stack.
        /// The badge shows the equip mark or the affix count instead of a quantity.
        /// </summary>
        void BuildArtifactTiles(VisualElement grid)
        {
            bool any = false;
            foreach (ArtifactInstanceSave inst in _session.GetArtifactInventory())
            {
                if (inst == null || !_session.Configs.Artifacts.TryGet(inst.id, out ArtifactRow artifact)) continue;

                any = true;
                int affixCount = inst.affixes != null ? inst.affixes.Count : 0;
                bool equipped = _session.IsArtifactEquipped(inst.uid);
                string badge = affixCount > 0 ? "词" + affixCount : null;

                long uid = inst.uid;
                AddTile(grid, "market-icon-" + artifact.id, artifact.name, badge, equipped, Math.Clamp(artifact.qualityTier, 1, 4),
                    () => OpenItemDetail(MarketEntryKind.Artifact, artifact.id, uid));
            }
            if (!any) _invScroll.Add(MakeHint("尚未收集法宝：去秘境挑战 Boss，或在货架购买成品。"));
        }

        /// <summary>
        /// 功法按「本」逐本展示：每本一个图标，不在单个格子里累计 ×N；
        /// 上阵中的功法同样显示，并在其中一本上标「阵」角标。
        /// </summary>
        void BuildSkillTiles(VisualElement grid)
        {
            bool any = false;
            foreach (SkillRow skill in _session.Configs.Skills.Rows)
            {
                int copies = _session.SkillLoadout.GetCopies(skill.id);
                if (copies <= 0) continue;

                any = true;
                int level = _session.Upgrades.GetLevel(skill.id);
                bool equipped = _session.SkillLoadout.IsEquipped(skill.id);
                for (int i = 0; i < copies; i++)
                {
                    AddTile(grid, "skill-icon-" + skill.id, skill.name, "Lv." + level, equipped && i == 0,
                        Math.Clamp(skill.quality, 1, 4),
                        () => OpenItemDetail(MarketEntryKind.Skill, skill.id));
                }
            }
            if (!any) _invScroll.Add(MakeHint("尚未拥有功法，可在上方货架购买。"));
        }

        VisualElement MakeHint(string text)
        {
            var label = new Label(text);
            label.AddToClassList("market-hint");
            return label;
        }

        // ---------------- Inventory info overlay (skill-detail styling; not a DialogPanel message box) ----------------

        /// <summary>Open the item overlay: header icon + name / tier, effect description in the middle, sell (two-step) / close at bottom right.</summary>
        void OpenItemDetail(MarketEntryKind kind, string itemId, long artifactUid = 0)
        {
            _detailKind = kind;
            _detailId = itemId;
            _detailArtifactUid = artifactUid;
            _detailShelfItem = null;
            _sellArmed = false;
            RefreshDetail();
        }

        /// <summary>货架商品详情：复用背包详情浮层，只是把出售操作换成购买。</summary>
        void OpenShelfDetail(MarketSystem.StockItem item)
        {
            if (item == null || item.Kind == MarketEntryKind.Empty) return;

            _detailKind = item.Kind;
            _detailId = item.ItemId;
            _detailArtifactUid = 0;
            _detailShelfItem = item;
            _sellArmed = false;
            RefreshDetail();
        }

        void CloseDetail()
        {
            _detailId = null;
            _detailArtifactUid = 0;
            _detailShelfItem = null;
            _sellArmed = false;
            _sellArmReset?.Pause();
            _sellArmReset = null;
            _detailUseButton = null;
            _detailBuyButton = null;
            _detailOverlay?.RemoveFromHierarchy();
            _detailOverlay = null;
        }

        void RefreshDetail()
        {
            if (_detailOverlay == null && _detailId == null) return;

            _detailOverlay?.RemoveFromHierarchy();
            _detailOverlay = null;
            _detailUseButton = null;
            _detailBuyButton = null;
            _sellArmed = false;

            if (_detailId == null || !IsVisible) return;

            _detailOverlay = BuildItemDetailOverlay();
            if (_detailOverlay == null) return;

            // Same as SkillPanel: mount inside the drawer overlay-panel (mounting on the wrapper would cover the top bar).
            var parent = _root.Q(className: "overlay-panel") ?? _root;
            parent.Add(_detailOverlay);
            UIFonts.Apply(_detailOverlay);
        }

        VisualElement BuildItemDetailOverlay()
        {
            if (_detailShelfItem != null) return BuildShelfDetail();

            switch (_detailKind)
            {
                case MarketEntryKind.Pill: return BuildPillDetail();
                case MarketEntryKind.Artifact: return BuildArtifactDetail();
                default: return BuildSkillDetail();
            }
        }

        // ---------------- Shelf (shop) info overlay ----------------

        /// <summary>货架详情：标题/图标/正文取自商品模板，底部是购买 + 关闭（与背包详情同一套样式）。</summary>
        VisualElement BuildShelfDetail()
        {
            switch (_detailKind)
            {
                case MarketEntryKind.Pill: return BuildShelfPillDetail();
                case MarketEntryKind.Artifact: return BuildShelfArtifactDetail();
                case MarketEntryKind.Skill: return BuildShelfSkillDetail();
                default: return null;
            }
        }

        VisualElement BuildShelfPillDetail()
        {
            MarketSystem.StockItem item = _detailShelfItem;
            if (item == null || !_session.Configs.Pills.TryGet(item.ItemId, out PillRow pill)) return null;

            int tier = Math.Clamp(item.Tier, 1, 4);
            int owned = _session.Inventory.Get(pill.id);
            VisualElement body, actions;
            var overlay = BuildDetailShell("market-icon-" + pill.id, tier,
                $"{pill.name} · {SkillLoadoutSystem.QualityNames[tier]}",
                $"坊市在售 · 售价 ◇{NumberFormatter.Format(item.Price, 0)}{(item.Amount > 1 ? $" ×{item.Amount}" : string.Empty)}",
                out body, out actions);

            var effectLine = new Label($"加成：{PillEffectText(pill)}\n服用冷却 {pill.cooldownSeconds:0} 秒");
            effectLine.AddToClassList("skill-detail-line");
            body.Add(effectLine);

            var note = new Label($"说明：购买后进入背包（当前 {owned}/{pill.maxCarry}），可在背包中使用或出售。");
            note.AddToClassList("skill-detail-note");
            body.Add(note);

            AddShelfBuyAction(actions, item);
            return overlay;
        }

        VisualElement BuildShelfArtifactDetail()
        {
            MarketSystem.StockItem item = _detailShelfItem;
            if (item == null || !_session.Configs.Artifacts.TryGet(item.ItemId, out ArtifactRow artifact)) return null;

            int tier = Math.Clamp(item.Tier, 1, 4);
            VisualElement body, actions;
            var overlay = BuildDetailShell("market-icon-" + artifact.id, tier,
                $"{artifact.name} · {SkillLoadoutSystem.QualityNames[tier]}",
                $"坊市在售 · 售价 ◇{NumberFormatter.Format(item.Price, 0)}",
                out body, out actions);

            var statLine = new Label($"加成：主属性 {StatIds.DisplayName(artifact.mainStatId)} {ArtifactMainValueText(artifact)}");
            statLine.AddToClassList("skill-detail-line");
            body.Add(statLine);

            var note = new Label("说明：购买后生成一件独立法宝并随机词条；同名法宝按件独立存放、词条不叠加；上阵中的法宝不可卖出。");
            note.AddToClassList("skill-detail-note");
            body.Add(note);

            AddShelfBuyAction(actions, item);
            return overlay;
        }

        VisualElement BuildShelfSkillDetail()
        {
            MarketSystem.StockItem item = _detailShelfItem;
            if (item == null || !_session.Configs.Skills.TryGet(item.ItemId, out SkillRow row)) return null;

            int tier = Math.Clamp(item.Tier, 1, 4);
            int copies = _session.SkillLoadout.GetCopies(row.id);
            bool owned = copies > 0;
            VisualElement body, actions;
            var overlay = BuildDetailShell("skill-icon-" + row.id, tier,
                $"{row.name} · {SkillLoadoutSystem.QualityNames[tier]}",
                $"坊市在售 · 售价 ◇{NumberFormatter.Format(item.Price, 0)}",
                out body, out actions);

            string per = row.effectKind == 2 ? $"+{row.effectValuePerLevel * 100:0.#}%" : $"+{row.effectValuePerLevel:0.##}";
            var effectLine = new Label($"加成：{StatIds.DisplayName(row.effectStatId)} 每级 {per}（上限 Lv.{row.maxLevel}）");
            effectLine.AddToClassList("skill-detail-line");
            body.Add(effectLine);

            var mates = new List<string>();
            foreach (SkillRow mate in _session.Configs.Skills.Rows)
            {
                if (mate.setId == row.setId) mates.Add(mate.name);
            }
            SkillSetRow setRow = _session.SkillLoadout.GetSet(row.setId);
            string setName = SkillPanel.SetDisplayNames.TryGetValue(row.setId, out string sn) ? sn : row.setId;
            var setLine = new Label(
                $"套装：{setName}（{string.Join("/", mates)}）\n" +
                $"三件佩戴成套：{SkillLoadoutSystem.DescribeSetBonus(setRow)}");
            setLine.AddToClassList("skill-detail-line");
            body.Add(setLine);

            string noteText = owned
                ? $"说明：已拥有该功法（{copies} 本），仍可继续购买副本囤积；副本不影响等级与装备。"
                : "说明：购买后自动装备到功法栏（若有空槽），可继续用灵石升级；功法不设境界门槛，价格即购买门槛。";
            var note = new Label(noteText);
            note.AddToClassList("skill-detail-note");
            body.Add(note);

            AddShelfBuyAction(actions, item);
            return overlay;
        }

        /// <summary>货架详情的操作行：购买（受灵石/可购状态限制）+ 关闭。</summary>
        void AddShelfBuyAction(VisualElement actions, MarketSystem.StockItem item)
        {
            var buy = new Button(() =>
            {
                bool bought = _session.Market.TryBuy(_activeTab, item.Slot);
                GameAudio.PlaySfx(bought ? SfxId.Buy : SfxId.ActionFail);
                if (!bought)
                {
                    ShowInfo("无法购买", "灵石不足、背包已满或商品已售出。");
                    UpdateDetailBuyButton();
                    return;
                }
                CloseDetail();
                RebuildAll();
            });
            buy.AddToClassList("skill-action-button");
            _detailBuyButton = buy;
            actions.Add(buy);
            UpdateDetailBuyButton();

            var close = new Button { text = "关闭" };
            close.AddToClassList("skill-action-button");
            close.clicked += CloseDetail;
            actions.Add(close);
        }

        /// <summary>购买按钮文案/可点状态（灵石每秒变化，由 Refresh 驱动）。</summary>
        void UpdateDetailBuyButton()
        {
            if (_detailBuyButton == null || _detailShelfItem == null) return;
            _detailBuyButton.text = $"购买 ◇{NumberFormatter.Format(_detailShelfItem.Price, 0)}";
            _detailBuyButton.SetEnabled(_detailShelfItem.CanBuy
                && _detailShelfItem.Price <= _session.Currencies.Get(CurrencyIds.SpiritStone));
        }

        /// <summary>点击是否落在按钮（含内部文本）上：用于让行点击在购买按钮上不重复触发。</summary>
        static bool IsInsideButton(VisualElement target)
        {
            for (VisualElement element = target; element != null; element = element.parent)
            {
                if (element is Button) return true;
            }
            return false;
        }

        /// <summary>Detail card skeleton: reuses SkillPanel's skill-detail layout (icon box + title / subtitle + body + action row).</summary>
        VisualElement BuildDetailShell(string iconClass, int qualityTier, string title, string subtitle,
            out VisualElement body, out VisualElement actions)
        {
            var overlay = new VisualElement { name = "market-detail" };
            overlay.AddToClassList("skill-detail");

            var head = new VisualElement();
            head.AddToClassList("skill-detail-head");
            var frame = new VisualElement();
            frame.AddToClassList("skill-slot-frame");
            if (qualityTier >= 1 && qualityTier <= 4) frame.AddToClassList("skill-quality-" + qualityTier);
            var icon = new VisualElement();
            icon.AddToClassList("market-detail-icon");
            if (!string.IsNullOrEmpty(iconClass)) icon.AddToClassList(iconClass);
            frame.Add(icon);
            head.Add(frame);

            var titleBox = new VisualElement();
            titleBox.AddToClassList("skill-detail-titlebox");
            var titleLabel = new Label(title);
            titleLabel.AddToClassList("skill-name");
            if (qualityTier >= 1 && qualityTier <= 4) titleLabel.AddToClassList("skill-name-q" + qualityTier);
            titleLabel.AddToClassList("skill-detail-title");
            var subtitleLabel = new Label(subtitle);
            subtitleLabel.AddToClassList("skill-detail-subtitle");
            titleBox.Add(titleLabel);
            titleBox.Add(subtitleLabel);
            head.Add(titleBox);
            overlay.Add(head);

            // 正文改为滚动区：字号放大后，功法套装说明 / 法宝词条可能超出一屏，交给滚动而不是压住按钮行
            var bodyScroll = new ScrollView { mode = ScrollViewMode.Vertical };
            bodyScroll.horizontalScrollerVisibility = ScrollerVisibility.Hidden;
            bodyScroll.verticalScrollerVisibility = ScrollerVisibility.Auto;
            bodyScroll.AddToClassList("skill-detail-body");
            bodyScroll.AddToClassList("gold-scroll");
            overlay.Add(bodyScroll);

            body = bodyScroll.contentContainer;

            actions = new VisualElement();
            actions.AddToClassList("skill-detail-actions");
            overlay.Add(actions);
            return overlay;
        }

        /// <summary>Action row: sell (two-step: the first click becomes "Confirm sell?" and reverts after 3s) + close.</summary>
        void BuildDetailActions(VisualElement actions, string sellText, Func<bool> canSell, Func<bool> doSell)
        {
            if (!string.IsNullOrEmpty(sellText))
            {
                var sellButton = new Button();
                sellButton.AddToClassList("skill-action-button");
                sellButton.text = sellText;
                sellButton.SetEnabled(canSell());
                sellButton.clicked += () =>
                {
                    if (!_sellArmed)
                    {
                        _sellArmed = true;
                        sellButton.text = "确认出售？";
                        _sellArmReset?.Pause();
                        _sellArmReset = sellButton.schedule.Execute(() =>
                        {
                            _sellArmed = false;
                            sellButton.text = sellText;
                        }).StartingIn(3000);
                        return;
                    }

                    _sellArmReset?.Pause();
                    _sellArmReset = null;
                    bool ok = doSell();
                    GameAudio.PlaySfx(ok ? SfxId.Sell : SfxId.ActionFail);
                    if (ok)
                    {
                        CloseDetail();
                        RebuildAll();
                    }
                    else
                    {
                        _sellArmed = false;
                        sellButton.text = sellText;
                        ShowInfo("无法卖出", "物品状态已变化（可能已上阵或已用完）。");
                    }
                };
                actions.Add(sellButton);
            }

            var closeButton = new Button { text = "关闭" };
            closeButton.AddToClassList("skill-action-button");
            closeButton.clicked += CloseDetail;
            actions.Add(closeButton);
        }

        VisualElement BuildPillDetail()
        {
            if (!_session.Configs.Pills.TryGet(_detailId, out PillRow pill)) return null;
            int count = _session.Inventory.Get(pill.id);

            VisualElement body, actions;
            var overlay = BuildDetailShell("market-icon-" + pill.id, 0, pill.name,
                $"持有 ×{count} · 携带上限 {pill.maxCarry}", out body, out actions);

            var effectLine = new Label($"加成：{PillEffectText(pill)}\n服用冷却 {pill.cooldownSeconds:0} 秒");
            effectLine.AddToClassList("skill-detail-line");
            body.Add(effectLine);

            var note = new Label("说明：服用立即生效并进入冷却（可在本框直接使用）；卖出按炼制价的 30% 回收灵石，每次卖出 1 颗。");
            note.AddToClassList("skill-detail-note");
            body.Add(note);

            // 先挂使用按钮，BuildDetailActions 随后追加出售 / 关闭，按钮顺序即 使用 | 出售 | 关闭。
            var useButton = new Button(OnUsePillClicked);
            useButton.AddToClassList("skill-action-button");
            _detailUseButton = useButton;
            actions.Add(useButton);

            BuildDetailActions(actions,
                $"出售 ◇{NumberFormatter.Format(_session.Shop.GetSellValue(pill.id, 1), 0)}",
                () => _session.Inventory.Get(pill.id) > 0,
                () => _session.SellShopItem(pill.id, 1));

            UpdateDetailUseButton();
            return overlay;
        }

        /// <summary>服用当前详情里的丹药；成功后重开卡片以刷新持有数与冷却，数量归零则直接关闭。</summary>
        void OnUsePillClicked()
        {
            string pillId = _detailId;
            if (string.IsNullOrEmpty(pillId)) return;

            double cooldown = _session.Pills.CooldownRemaining(pillId);
            if (cooldown > 0)
            {
                GameAudio.PlaySfx(SfxId.ActionFail);
                ShowInfo("无法服用", $"丹药仍在冷却中，还需 {cooldown:0} 秒。");
                UpdateDetailUseButton();
                return;
            }

            if (_session.Inventory.Get(pillId) <= 0)
            {
                GameAudio.PlaySfx(SfxId.ActionFail);
                ShowInfo("无法服用", "背包里已经没有这颗丹药了。");
                CloseDetail();
                RebuildAll();
                return;
            }

            if (!_session.UsePill(pillId))
            {
                GameAudio.PlaySfx(SfxId.ActionFail);
                ShowInfo("无法服用", "服用失败，请稍后再试。");
                UpdateDetailUseButton();
                return;
            }

            GameAudio.PlaySfx(SfxId.PillUse);
            bool stillOwned = _session.Inventory.Get(pillId) > 0;
            RebuildAll();
            if (stillOwned) OpenItemDetail(MarketEntryKind.Pill, pillId);
        }

        /// <summary>使用按钮的实时文案/可点状态（冷却期间每帧倒计时，由 Refresh 驱动）。</summary>
        void UpdateDetailUseButton()
        {
            if (_detailUseButton == null || _detailKind != MarketEntryKind.Pill || string.IsNullOrEmpty(_detailId)) return;

            double cooldown = _session.Pills.CooldownRemaining(_detailId);
            bool owned = _session.Inventory.Get(_detailId) > 0;
            _detailUseButton.text = !owned ? "使用" : cooldown > 0 ? $"冷却 {cooldown:0}s" : "使用";
            _detailUseButton.SetEnabled(owned && cooldown <= 0);
        }

        /// <summary>
        /// Detail of one concrete artifact instance (not the template): shows that piece's affix rolls and sells only that uid.
        /// Same-name artifacts are never aggregated because their random affixes differ.
        /// </summary>
        VisualElement BuildArtifactDetail()
        {
            ArtifactInstanceSave inst = _session.GetArtifactInstance(_detailArtifactUid);
            if (inst == null || string.IsNullOrEmpty(inst.id) ||
                !_session.Configs.Artifacts.TryGet(inst.id, out ArtifactRow artifact)) return null;

            int tier = Math.Clamp(artifact.qualityTier, 1, 4);
            int equipSlot = _session.GetArtifactEquipSlot(inst.uid);
            bool equipped = equipSlot >= 0;
            int affixCount = inst.affixes != null ? inst.affixes.Count : 0;
            BigNumber sellValue = _session.Market.GetArtifactSellValue(artifact.id);

            VisualElement body, actions;
            var overlay = BuildDetailShell("market-icon-" + artifact.id, tier,
                $"{artifact.name} · {SkillLoadoutSystem.QualityNames[tier]}",
                equipped
                    ? $"已上阵第 {equipSlot + 1} 位 · 词条 {affixCount} 条"
                    : $"库中单件 · 词条 {affixCount} 条",
                out body, out actions);

            var statLine = new Label(
                $"加成：主属性 {StatIds.DisplayName(artifact.mainStatId)} {ArtifactMainValueText(artifact)}");
            statLine.AddToClassList("skill-detail-line");
            body.Add(statLine);

            if (affixCount > 0)
            {
                foreach (ArtifactAffixSave affix in inst.affixes)
                {
                    if (affix == null || string.IsNullOrEmpty(affix.statId)) continue;
                    var line = new Label("· " + ArtifactAffixText(affix));
                    line.AddToClassList("skill-detail-line");
                    body.Add(line);
                }
            }
            else
            {
                var empty = new Label("· 暂无随机词条（可作融合素材吸附词条）");
                empty.AddToClassList("skill-detail-line");
                body.Add(empty);
            }

            var note = new Label("说明：同名法宝按件独立存放，词条各自随机、不叠加；卖出只结算这一件，回收品级定价的 30%；上阵中的法宝不可卖出。");
            note.AddToClassList("skill-detail-note");
            body.Add(note);

            long uid = inst.uid;
            BuildDetailActions(actions,
                equipped ? null : $"出售 ◇{NumberFormatter.Format(sellValue, 0)}",
                () => _session.GetArtifactInstance(uid) != null && !_session.IsArtifactEquipped(uid),
                () => _session.Market.TrySellArtifact(uid));
            return overlay;
        }

        VisualElement BuildSkillDetail()
        {
            if (!_session.Configs.Skills.TryGet(_detailId, out SkillRow row)) return null;
            var loadout = _session.SkillLoadout;
            int tier = Math.Clamp(row.quality, 1, 4);
            int level = _session.Upgrades.GetLevel(row.id);
            int copies = loadout.GetCopies(row.id);
            int equippedSlot = loadout.GetEquippedSlot(row.id);
            string slotText = equippedSlot != 0 ? $" · {SkillLoadoutSystem.SlotName(equippedSlot)}" : " · 库中";
            string copiesText = copies > 1 ? $" · ×{copies} 本" : string.Empty;

            VisualElement body, actions;
            var overlay = BuildDetailShell("skill-icon-" + row.id, tier,
                $"{row.name} · {SkillLoadoutSystem.QualityNames[tier]}",
                $"Lv.{level}/{row.maxLevel}{copiesText}{slotText}" + (loadout.IsEquipped(row.id) ? " · 装备中" : string.Empty),
                out body, out actions);

            string per = row.effectKind == 2 ? $"+{row.effectValuePerLevel * 100:0.#}%" : $"+{row.effectValuePerLevel:0.##}";
            double setBonus = loadout.GetActiveBonus(row.effectStatId);
            double withSet = row.effectValuePerLevel * (1.0 + setBonus);
            string perWithSet = row.effectKind == 2 ? $"+{withSet * 100:0.#}%" : $"+{withSet:0.##}";
            double total = row.effectValuePerLevel * level * (1.0 + setBonus);
            string totalText = row.effectKind == 2 ? $"+{total * 100:0.#}%" : $"+{total:0.##}";

            var effectLine = new Label(
                $"加成：{StatIds.DisplayName(row.effectStatId)} 每级 {per}（成套时 {perWithSet}）\n" +
                (level > 0
                    ? $"当前 Lv.{level}：{StatIds.DisplayName(row.effectStatId)} {totalText}"
                    : $"获得后升级生效：{StatIds.DisplayName(row.effectStatId)} 每级 {per}"));
            effectLine.AddToClassList("skill-detail-line");
            body.Add(effectLine);

            var mates = new List<string>();
            int worn = 0;
            foreach (SkillRow mate in _session.Configs.Skills.Rows)
            {
                if (mate.setId != row.setId) continue;
                mates.Add(mate.name);
                if (loadout.IsEquipped(mate.id)) worn++;
            }
            SkillSetRow setRow = loadout.GetSet(row.setId);
            string setName = SkillPanel.SetDisplayNames.TryGetValue(row.setId, out string sn) ? sn : row.setId;
            var setLine = new Label(
                $"套装：{setName}（{string.Join("/", mates)}）\n" +
                $"三件佩戴成套：{SkillLoadoutSystem.DescribeSetBonus(setRow)}（当前佩戴 {worn}/3，{(worn >= 3 ? "已激活" : "未激活")}）");
            setLine.AddToClassList("skill-detail-line");
            body.Add(setLine);

            var note = new Label(
                $"说明：功法按「本」持有，重复购买只增加副本、不影响等级与装备；每次卖出 1 本，" +
                $"回收获得价的 {ShopSystem.SellRatio * 100:0}%，卖最后一本时额外返还累计升级消耗的 " +
                $"{SkillLoadoutSystem.RefundRatio * 100:0}% 并自动下槽清级。");
            note.AddToClassList("skill-detail-note");
            body.Add(note);

            BuildDetailActions(actions,
                $"出售 ◇{NumberFormatter.Format(loadout.GetSellValue(row), 0)}",
                () => loadout.IsOwned(row.id),
                () => loadout.TrySell(row.id));
            return overlay;
        }

        static bool IsCritChanceStat(string statId)
            => statId == StatIds.CultivationCritChance || statId == StatIds.SpiritStoneCritChance;

        static bool IsCritMultiplierStat(string statId)
            => statId == StatIds.CultivationCritMultiplier || statId == StatIds.SpiritStoneCritMultiplier;

        static string ArtifactMainValueText(ArtifactRow row)
            => IsCritChanceStat(row.mainStatId)
                ? "+" + row.mainCritChance.ToString("0.#") + "%"
                : "+" + row.mainPercent.ToString("0.#") + "%";

        /// <summary>Affix line: stat name + rolled value + tier name, matching the artifact panel's wording.</summary>
        string ArtifactAffixText(ArtifactAffixSave affix)
        {
            AffixTierRow tierRow = FindAffixTier(affix.tier);
            string value = "?";
            if (tierRow != null)
            {
                value = IsCritMultiplierStat(affix.statId)
                    ? "+" + tierRow.critChancePercent.ToString("0.##")
                    : IsCritChanceStat(affix.statId)
                        ? "+" + tierRow.critChancePercent.ToString("0.#") + "%"
                        : "+" + tierRow.percentBonus.ToString("0.#") + "%";
            }
            string tierName = tierRow != null && !string.IsNullOrEmpty(tierRow.name) ? tierRow.name : "普通";
            return $"{StatIds.DisplayName(affix.statId)}  {value}    {tierName}";
        }

        AffixTierRow FindAffixTier(int tier)
        {
            if (_session.Configs.ArtifactAffixTiers == null) return null;
            foreach (AffixTierRow row in _session.Configs.ArtifactAffixTiers.Rows)
            {
                if (row != null && row.tier == tier) return row;
            }
            return null;
        }

        // ---------------- Exchange tab ----------------

        void AddExchangeSection()
        {
            AddTitle("灵石 → 修为（单向兑换）");
            for (int tier = 0; tier < ConvertNames.Length; tier++)
                AddConvertRow(tier);

            AddTitle("灵石摸奖");

            var gachaButton = new Button(OnGachaClicked);
            gachaButton.AddToClassList("market-gacha-button");
            Bind(gachaButton,
                () => $"单抽 ◇{NumberFormatter.Format(_session.Market.GetGachaCost(), 0)}",
                () => _session.Market.GetGachaCost() <= _session.Currencies.Get(CurrencyIds.SpiritStone));
            _list.Add(gachaButton);

            var pity = new Label();
            pity.AddToClassList("market-pity-label");
            Bind(pity, () =>
                $"上品功法保底还差 {_session.Market.PitySkillLeft} 抽 · 法宝保底还差 {_session.Market.PityArtifactLeft} 抽");
            _list.Add(pity);

            AddHint("奖池：灵石返现 / 丹药 / 成品法宝 / 大奖（仙品优先）。每 10 抽保底固定一本上品（蓝）功法；摸奖为高方差渠道，商店货架更适合定向购买。");
        }

        void AddConvertRow(int tier)
        {
            var row = new VisualElement();
            row.AddToClassList("market-convert-row");

            var info = new VisualElement();
            info.AddToClassList("market-row-info");
            var name = new Label(ConvertNames[tier]);
            name.AddToClassList("market-row-name");
            var desc = new Label();
            desc.AddToClassList("market-row-desc");
            // 收益按「当前大境界突破需求 × 比例」结算，随境界/进度实时变化，必须走 Bind 而不是写死文案。
            // 最高境界没有突破需求，收益为 0，这条途径直接失效（按钮同步禁用），避免玩家白花灵石。
            Bind(desc, () => _session.Market.GetConvertGain(tier).IsZero
                ? "已至最高境界，无突破需求，无需兑换"
                : $"立即获得 {NumberFormatter.Format(_session.Market.GetConvertGain(tier), 0)} 修为"
                  + $"（当前境界突破需求的 {_session.Market.GetConvertGainRatio(tier) * 100:0.###}%）");
            info.Add(name);
            info.Add(desc);
            row.Add(info);

            var price = new Label();
            price.AddToClassList("market-row-price");
            Bind(price, () => $"◇{NumberFormatter.Format(_session.Market.GetConvertCost(tier), 0)}");
            row.Add(price);

            var button = new Button(() =>
            {
                bool converted = _session.Market.TryConvert(tier, out BigNumber gain);
                GameAudio.PlaySfx(converted ? SfxId.Buy : SfxId.ActionFail);
                if (converted)
                    DialogRequested?.Invoke("兑换成功", $"获得 {NumberFormatter.Format(gain, 0)} 修为。", "确定", null);
                else
                    ShowInfo("无法兑换", "灵石不足或兑换仍在冷却中。");
                RebuildAll();
            });
            button.AddToClassList("market-convert-button");
            Bind(button,
                () => _session.Market.ConvertOnCooldown(tier) ? CooldownText(_session.Market.GetConvertReadyTicks(tier)) : "兑换",
                () => !_session.Market.ConvertOnCooldown(tier)
                      && !_session.Market.GetConvertGain(tier).IsZero
                      && _session.Market.GetConvertCost(tier) <= _session.Currencies.Get(CurrencyIds.SpiritStone));
            row.Add(button);

            _list.Add(row);
        }

        static string CooldownText(long readyTicks)
        {
            long remain = readyTicks - DateTime.UtcNow.Ticks;
            if (remain <= 0) return "兑换";
            TimeSpan t = TimeSpan.FromTicks(remain);
            return t.TotalHours >= 1 ? $"冷却 {t.Hours:00}:{t.Minutes:00}:{t.Seconds:00}" : $"冷却 {t.Minutes:00}:{t.Seconds:00}";
        }

        void OnGachaClicked()
        {
            MarketSystem.GachaResult result = _session.Market.TryGacha();
            if (result == null)
            {
                GameAudio.PlaySfx(SfxId.ActionFail);
                ShowInfo("灵石不足", "摸奖需要更多灵石。");
                return;
            }

            GameAudio.PlaySfx(result.IsRarePlus ? SfxId.GachaRare : SfxId.GachaCommon);
            string message = result.Detail;
            if (result.StoneGain > BigNumber.Zero)
                message += $"\n获得 ◇{NumberFormatter.Format(result.StoneGain, 0)}。";
            DialogRequested?.Invoke($"摸奖 · {result.Title}", message, "确定", null);
            RebuildAll();
        }
    }
}
