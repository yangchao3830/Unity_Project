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
    /// Artifact panel (T9).
    /// Equipped slots stay fixed inside the drawer; inventory scrolls in its own ScrollView.
    /// Inventory lists owned instances only (meta.artifactInstances by uid); duplicates take separate cells.
    /// Click a cell to open details: main stat / affix tier (common white, rare green, perfect gold) / equip / unequip / fuse / salvage.
    /// Fuse switches the overlay into material picking; TryFuseArtifact runs only after confirmation.
    /// Refresh polls every frame: text-only updates when structure is unchanged; the overlay uses a signature to avoid rebuilding (which would split press and release across instances).
    /// </summary>
    public sealed class ArtifactPanel : UIPanel
    {
        readonly GameSession _session;
        readonly VisualElement _root;
        readonly ScrollView _list;
        readonly Label _stoneValue;
        readonly Label _summaryLabel;

        /// <summary>Uid of the instance whose details are open; 0 = overlay closed.</summary>
        long _detailUid;

        /// <summary>True while the detail overlay is picking fuse material.</summary>
        bool _fusePicking;

        VisualElement _fixedZone;
        VisualElement _detailOverlay;

        /// <summary>Overlay signature: rebuild only when level / equipped / affix count changes (keeps mouse down and up on the same button instance).</summary>
        string _detailSignature;

        /// <summary>Inventory signature: rebuild only when the count or the uid set changes.</summary>
        string _inventorySignature;

        public ArtifactPanel(string id, string title, GameSession session, VisualElement root)
            : base(id)
        {
            _session = session ?? throw new ArgumentNullException(nameof(session));
            _root = root ?? throw new ArgumentNullException(nameof(root));
            _root.style.display = DisplayStyle.None;

            _list = root.Q<ScrollView>("panel-list");
            _summaryLabel = root.Q<Label>("panel-summary");

            // Resource badge beside the title: spirit-stone balance (the salvage currency), consistent with other panels.
            _stoneValue = root.Q<Label>("panel-stone-value");

            var titleLabel = root.Q<Label>("panel-title");
            if (titleLabel != null) titleLabel.text = title;

            var close = root.Q<Button>("panel-close");
            if (close != null) close.clicked += () => CloseRequested?.Invoke();
            var back = root.Q<Button>("panel-back");
            if (back != null) back.clicked += () => CloseRequested?.Invoke();

            // This panel has no footer buttons; leaving them visible steals ~242px (footer defaults to Flex).
            var primary = root.Q<Button>("panel-primary");
            if (primary != null) primary.style.display = DisplayStyle.None;
            var secondary = root.Q<Button>("panel-secondary");
            if (secondary != null) secondary.style.display = DisplayStyle.None;
        }

        public event Action CloseRequested;

        /// <summary>Raised when a confirm dialog is needed (fuse / salvage); MainScreenController shows it via ShowDialog.</summary>
        public event Action<string, string, string, Action> DialogRequested;

        protected override void OnOpen()
        {
            _root.style.display = DisplayStyle.Flex;
            _detailUid = 0;
            _fusePicking = false;
            _inventorySignature = null;
            RebuildAll();
        }

        protected override void OnClose()
        {
            _root.style.display = DisplayStyle.None;
            _detailUid = 0;
            _fusePicking = false;
            _detailSignature = null;
            RemoveDetail();
        }

        public void Refresh()
        {
            if (!IsVisible) return;

            if (_stoneValue != null)
                _stoneValue.text = NumberFormatter.Format(_session.Currencies.Get(CurrencyIds.SpiritStone), 0);

            string signature = BuildInventorySignature();
            if (signature != _inventorySignature)
            {
                _inventorySignature = signature;
                RebuildAll();
                return;
            }

            if (_summaryLabel != null) _summaryLabel.text = BuildSummary();
            RefreshDetail();

            // Scroll lock must be re-applied in the per-frame poll: the first RebuildAll may run before layout settles (viewport = 0).
            PanelListFitter.Update(_list);
        }

        // ---------------- Fixed area (equipped slots) ----------------

        void RebuildAll()
        {
            if (_list == null) return;

            RebuildFixedZone();
            RebuildBag();

            UIFonts.Apply(_list);
            PanelListFitter.Update(_list);

            RefreshDetail();
        }

        void RebuildFixedZone()
        {
            _fixedZone?.RemoveFromHierarchy();

            _fixedZone = new VisualElement();
            _fixedZone.AddToClassList("artifact-fixed-zone");

            var slotsRow = new VisualElement();
            slotsRow.AddToClassList("artifact-slots-row");
            for (int slot = 0; slot < ArtifactInstanceSave.EquippedSlotCount; slot++)
                slotsRow.Add(BuildSlot(slot));
            _fixedZone.Add(slotsRow);

            var parent = _list.parent;
            if (parent != null) parent.Insert(parent.IndexOf(_list), _fixedZone);
            UIFonts.Apply(_fixedZone);

            if (_summaryLabel != null) _summaryLabel.text = BuildSummary();
        }

        VisualElement BuildSlot(int slot)
        {
            ArtifactInstanceSave inst = _session.GetEquippedArtifact(slot);
            ArtifactRow row = ResolveRow(inst);

            var box = new VisualElement();
            box.AddToClassList("artifact-slot");

            var frame = new VisualElement();
            frame.AddToClassList("artifact-slot-frame");
            if (row != null)
            {
                frame.AddToClassList("artifact-quality-" + Math.Clamp(row.qualityTier, 1, 4));
                frame.Add(BuildIcon(row, "artifact-slot-icon"));
            }
            else
            {
                frame.AddToClassList("artifact-slot-empty");
                var hint = new Label("空");
                hint.AddToClassList("artifact-slot-empty-hint");
                frame.Add(hint);
            }
            box.Add(frame);

            var name = new Label(row != null ? row.name : "放入法宝");
            name.AddToClassList(row != null ? "artifact-slot-name" : "artifact-slot-name-empty");
            box.Add(name);

            var sub = new Label(row != null ? MainStatText(row) : "槽位 " + (slot + 1));
            sub.AddToClassList("artifact-slot-sub");
            box.Add(sub);

            if (row != null)
            {
                var mark = new Label("阵");
                mark.AddToClassList("artifact-slot-mark");
                frame.Add(mark);

                long uid = inst.uid;
                box.RegisterCallback<ClickEvent>(_ => OpenDetail(uid));
            }

            return box;
        }

        // ---------------- Inventory grid ----------------

        void RebuildBag()
        {
            _list.Clear();

            List<ArtifactInstanceSave> inventory = _session.GetArtifactInventory();
            if (inventory.Count == 0)
            {
                var empty = new Label("尚未获得法宝\n秘境 / 坊市 / 任务 / 奇遇可得，重复件可作融合素材或分解");
                empty.AddToClassList("artifact-bag-empty");
                _list.Add(empty);
                UIFonts.Apply(_list);
                return;
            }

            var grid = new VisualElement();
            grid.AddToClassList("artifact-bag-grid");

            foreach (ArtifactInstanceSave inst in inventory)
            {
                ArtifactRow row = ResolveRow(inst);
                if (row == null) continue;
                grid.Add(BuildBagCell(inst, row));
            }

            _list.Add(grid);
            UIFonts.Apply(grid);
        }

        VisualElement BuildBagCell(ArtifactInstanceSave inst, ArtifactRow row)
        {
            var cell = new Button { name = "artifact-bag-" + inst.uid };
            cell.AddToClassList("artifact-bag-cell");
            cell.AddToClassList("artifact-quality-border-" + Math.Clamp(row.qualityTier, 1, 4));

            cell.Add(BuildIcon(row, "artifact-bag-icon"));

            if (_session.IsArtifactEquipped(inst.uid))
            {
                var mark = new Label("阵");
                mark.AddToClassList("artifact-bag-mark");
                cell.Add(mark);
            }

            int affixCount = inst.affixes != null ? inst.affixes.Count : 0;
            if (affixCount > 0)
            {
                var count = new Label("词 " + affixCount);
                count.AddToClassList("artifact-bag-count");
                cell.Add(count);
            }

            long uid = inst.uid;
            cell.clicked += () => OpenDetail(uid);
            return cell;
        }

        static VisualElement BuildIcon(ArtifactRow row, string sizeClass)
        {
            var icon = new VisualElement();
            icon.AddToClassList("artifact-icon");
            icon.AddToClassList(sizeClass);
            icon.AddToClassList("artifact-icon-" + row.id);
            return icon;
        }

        // ---------------- Detail overlay ----------------

        void OpenDetail(long uid)
        {
            _detailUid = uid;
            _fusePicking = false;
            _detailSignature = null;
            RefreshDetail();
        }

        void RefreshDetail()
        {
            if (_detailUid == 0)
            {
                RemoveDetail();
                return;
            }

            ArtifactInstanceSave inst = _session.GetArtifactInstance(_detailUid);
            ArtifactRow row = ResolveRow(inst);
            if (row == null)
            {
                _detailUid = 0;
                _fusePicking = false;
                RemoveDetail();
                return;
            }

            int affixCount = inst.affixes != null ? inst.affixes.Count : 0;
            int slots = ArtifactAffixGenerator.SlotCount(row.qualityTier);
            int equipSlot = _session.GetArtifactEquipSlot(_detailUid);
            string signature = $"{_detailUid}|{equipSlot}|{affixCount}|{slots}|{(_fusePicking ? 1 : 0)}";

            if (_detailOverlay != null && signature == _detailSignature)
            {
                RefreshDetailButtons(inst, row);
                return;
            }

            // RemoveDetail also clears the signature, so assign it afterwards: otherwise every frame rebuilds the
            // overlay and a press/release pair lands on two different button instances, so Clickable never fires.
            RemoveDetail();
            _detailSignature = signature;
            if (!IsVisible) return;

            _detailOverlay = _fusePicking ? BuildFusePicker(inst, row) : BuildDetail(inst, row);

            // Mount inside the drawer (overlay-panel): mounting on the outer wrapper would cover the title bar and push buttons behind the bottom bar.
            var parent = _root.Q(className: "overlay-panel") ?? _root;
            parent.Add(_detailOverlay);
            UIFonts.Apply(_detailOverlay);
        }

        void RemoveDetail()
        {
            _detailOverlay?.RemoveFromHierarchy();
            _detailOverlay = null;
            _detailSignature = null;
        }

        VisualElement BuildDetail(ArtifactInstanceSave inst, ArtifactRow row)
        {
            int tier = Math.Clamp(row.qualityTier, 1, 4);
            int equipSlot = _session.GetArtifactEquipSlot(inst.uid);
            int slots = ArtifactAffixGenerator.SlotCount(tier);
            int used = inst.affixes != null ? inst.affixes.Count : 0;

            var overlay = new VisualElement { name = "artifact-detail" };
            overlay.AddToClassList("artifact-detail");

            var head = new VisualElement();
            head.AddToClassList("artifact-detail-head");
            var frame = new VisualElement();
            frame.AddToClassList("artifact-slot-frame");
            frame.AddToClassList("artifact-quality-" + tier);
            frame.Add(BuildIcon(row, "artifact-slot-icon"));
            head.Add(frame);

            var titleBox = new VisualElement();
            titleBox.AddToClassList("artifact-detail-titlebox");
            var title = new Label($"{row.name} · {QualityName(tier)}");
            title.AddToClassList("artifact-detail-title");
            title.AddToClassList("artifact-quality-text-" + tier);
            var subtitle = new Label(
                $"{StatIds.DisplayName(row.mainStatId)} · {(equipSlot >= 0 ? "上阵第 " + (equipSlot + 1) + " 位" : "库中")} · 词条 {used}/{slots}");
            subtitle.AddToClassList("artifact-detail-subtitle");
            titleBox.Add(title);
            titleBox.Add(subtitle);
            head.Add(titleBox);
            overlay.Add(head);

            // 正文区可滚动：抽屉只有 700px 高，词条多时正文会溢出到按钮行并挡住「关闭」。
            var body = new ScrollView();
            body.mode = ScrollViewMode.Vertical;
            body.horizontalScrollerVisibility = ScrollerVisibility.Hidden;
            body.verticalScrollerVisibility = ScrollerVisibility.Auto;
            body.AddToClassList("artifact-detail-body");
            VisualElement bodyContent = body.contentContainer;

            var mainLine = new Label($"主属性：{StatIds.DisplayName(row.mainStatId)} {MainStatValueText(row)}");
            mainLine.AddToClassList("artifact-detail-line");
            bodyContent.Add(mainLine);

            if (inst.affixes != null)
            {
                foreach (ArtifactAffixSave affix in inst.affixes)
                {
                    if (affix == null || string.IsNullOrEmpty(affix.statId)) continue;
                    bodyContent.Add(BuildAffixLine(affix.statId, affix.tier));
                }
            }

            for (int i = used; i < slots; i++)
            {
                var empty = new Label("· 空词条槽（可融合吸附）");
                empty.AddToClassList("artifact-affix-empty");
                bodyContent.Add(empty);
            }

            var note = new Label(equipSlot >= 0
                ? "上阵生效中 · 卸下后属性立即失效；上阵件不可分解、不可作融合素材。"
                : "未上阵不生效 · 可作融合素材或分解。融合：词条转移到主法宝，同属性不叠加，素材被消耗。");
            note.AddToClassList("artifact-detail-note");
            bodyContent.Add(note);

            overlay.Add(body);

            var actions = new VisualElement();
            actions.AddToClassList("artifact-detail-actions");
            BuildMainActions(actions, inst, row, equipSlot);
            overlay.Add(actions);

            var extra = new VisualElement();
            extra.AddToClassList("artifact-detail-actions");
            int usedNow = used;
            BuildExtraActions(extra, inst, row, equipSlot, usedNow, slots);
            overlay.Add(extra);

            return overlay;
        }

        /// <summary>Primary action row: equip / unequip / replace (1 / 2 / 3) when all three slots are full.</summary>
        void BuildMainActions(VisualElement actions, ArtifactInstanceSave inst, ArtifactRow row, int equipSlot)
        {
            if (equipSlot >= 0)
            {
                var unequip = new Button { text = "卸下" };
                unequip.AddToClassList("skill-action-button");
                unequip.clicked += () =>
                {
                    _session.TryUnequipArtifact(equipSlot);
                    AfterChange();
                };
                actions.Add(unequip);
                return;
            }

            int empty = _session.GetFirstEmptyArtifactSlot();
            if (empty >= 0)
            {
                var equip = new Button { text = "上阵" };
                equip.AddToClassList("skill-action-button");
                equip.AddToClassList("primary");
                equip.clicked += () =>
                {
                    _session.TryEquipArtifact(inst.uid, empty);
                    AfterChange();
                };
                actions.Add(equip);
                return;
            }

            // All three slots full: offer three explicit replace targets instead of another selection layer.
            for (int slot = 0; slot < ArtifactInstanceSave.EquippedSlotCount; slot++)
            {
                int target = slot;
                var replace = new Button { text = "替换" + SlotMark(target) };
                replace.AddToClassList("skill-action-button");
                replace.clicked += () =>
                {
                    _session.TryEquipArtifact(inst.uid, target);
                    AfterChange();
                };
                actions.Add(replace);
            }
        }

        void BuildExtraActions(VisualElement actions, ArtifactInstanceSave inst, ArtifactRow row, int equipSlot, int used, int slots)
        {
            bool equipped = equipSlot >= 0;
            bool full = used >= slots;

            var fuse = new Button { text = full ? "融合（槽满）" : "融合" };
            fuse.AddToClassList("skill-action-button");
            fuse.SetEnabled(!full && HasFusableMaterial(inst));
            fuse.clicked += () =>
            {
                _fusePicking = true;
                _detailSignature = null;
                RefreshDetail();
            };
            actions.Add(fuse);

            int stone = DecomposeStone(row.qualityTier);
            var decompose = new Button { text = equipped ? "分解（上阵中）" : "分解 ◆" + stone };
            decompose.AddToClassList("skill-action-button");
            decompose.SetEnabled(!equipped);
            decompose.clicked += () => ConfirmDecompose(inst, row);
            actions.Add(decompose);

            var close = new Button { text = "关闭" };
            close.AddToClassList("skill-action-button");
            close.clicked += () =>
            {
                _detailUid = 0;
                _fusePicking = false;
                RemoveDetail();
            };
            actions.Add(close);
        }

        /// <summary>Light refresh: when the signature is unchanged, update only button states without touching the tree.</summary>
        void RefreshDetailButtons(ArtifactInstanceSave inst, ArtifactRow row)
        {
            if (_detailOverlay == null) return;

            int tier = Math.Clamp(row.qualityTier, 1, 4);
            int slots = ArtifactAffixGenerator.SlotCount(tier);
            int used = inst.affixes != null ? inst.affixes.Count : 0;

            foreach (var button in _detailOverlay.Query<Button>(className: "skill-action-button").ToList())
            {
                if (button.text.StartsWith("融合") && !button.text.Contains("槽满"))
                {
                    if (used >= slots)
                    {
                        button.text = "融合（槽满）";
                        button.SetEnabled(false);
                    }
                    else
                    {
                        button.SetEnabled(HasFusableMaterial(inst));
                    }
                }
            }
        }

        // ---------------- Fuse material picking ----------------

        VisualElement BuildFusePicker(ArtifactInstanceSave main, ArtifactRow mainRow)
        {
            int tier = Math.Clamp(mainRow.qualityTier, 1, 4);
            int slots = ArtifactAffixGenerator.SlotCount(tier);
            int used = main.affixes != null ? main.affixes.Count : 0;
            int free = slots - used;

            var overlay = new VisualElement { name = "artifact-detail" };
            overlay.AddToClassList("artifact-detail");

            var head = new Label($"选择素材 · 主：{mainRow.name}（空槽 {free}）");
            head.AddToClassList("artifact-detail-title");
            overlay.Add(head);

            var hint = new Label("素材词条按「同属性不叠加」转移；素材整件消耗，融合不消耗货币。上阵件不可作素材。");
            hint.AddToClassList("artifact-detail-note");
            overlay.Add(hint);

            var scroll = new ScrollView();
            scroll.AddToClassList("artifact-fuse-list");
            var list = scroll.contentContainer;

            int candidates = 0;
            foreach (ArtifactInstanceSave inst in _session.GetArtifactInventory())
            {
                if (inst.uid == main.uid) continue;
                if (_session.IsArtifactEquipped(inst.uid)) continue;

                ArtifactRow row = ResolveRow(inst);
                if (row == null) continue;

                candidates++;
                list.Add(BuildFuseRow(main, inst, row, free));
            }

            if (candidates == 0)
            {
                var empty = new Label("没有可作素材的法宝（重复件才会进入库存）");
                empty.AddToClassList("artifact-bag-empty");
                list.Add(empty);
            }

            overlay.Add(scroll);

            var actions = new VisualElement();
            actions.AddToClassList("artifact-detail-actions");
            var back = new Button { text = "返回详情" };
            back.AddToClassList("skill-action-button");
            back.clicked += () =>
            {
                _fusePicking = false;
                _detailSignature = null;
                RefreshDetail();
            };
            actions.Add(back);
            overlay.Add(actions);

            return overlay;
        }

        VisualElement BuildFuseRow(ArtifactInstanceSave main, ArtifactInstanceSave material, ArtifactRow row, int free)
        {
            int transferable = CountTransferable(main, material, free);
            var button = new Button { name = "fuse-" + material.uid };
            button.AddToClassList("artifact-fuse-row");
            button.SetEnabled(transferable > 0);

            var iconFrame = new VisualElement();
            iconFrame.AddToClassList("artifact-slot-frame");
            iconFrame.AddToClassList("artifact-fuse-frame");
            iconFrame.AddToClassList("artifact-quality-" + Math.Clamp(row.qualityTier, 1, 4));
            iconFrame.Add(BuildIcon(row, "artifact-fuse-icon"));
            button.Add(iconFrame);

            var textBox = new VisualElement();
            textBox.AddToClassList("artifact-fuse-textbox");
            var name = new Label($"{row.name} · {QualityName(row.qualityTier)}");
            name.AddToClassList("artifact-fuse-name");
            name.AddToClassList("artifact-quality-text-" + Math.Clamp(row.qualityTier, 1, 4));
            int total = material.affixes != null ? material.affixes.Count : 0;
            var detail = new Label(total == 0
                ? "无词条 · 融合只会消耗素材"
                : $"词条 {total} 条 · 预计转移 {transferable} 条");
            detail.AddToClassList("artifact-fuse-sub");
            textBox.Add(name);
            textBox.Add(detail);
            button.Add(textBox);

            long materialUid = material.uid;
            button.clicked += () => ConfirmFuse(main, material, row, transferable);
            return button;
        }

        void ConfirmFuse(ArtifactInstanceSave main, ArtifactInstanceSave material, ArtifactRow materialRow, int transferable)
        {
            ArtifactRow mainRow = ResolveRow(main);
            string mainName = mainRow != null ? mainRow.name : main.id;
            string mainQuality = mainRow != null ? QualityName(mainRow.qualityTier) : string.Empty;

            string message =
                $"主法宝：{mainName}（{mainQuality}）\n" +
                $"素材：{materialRow.name}（{QualityName(materialRow.qualityTier)}）\n" +
                $"可转移词条：{transferable} 条" + (transferable == 0 ? "（同属性不叠加）" : string.Empty) + "\n\n" +
                "素材将被消耗，融合不消耗货币。";

            if (DialogRequested == null)
            {
                DoFuse(main.uid, material.uid);
                return;
            }

            DialogRequested("确认融合？", message, "确认融合", () => DoFuse(main.uid, material.uid));
        }

        void DoFuse(long mainUid, long materialUid)
        {
            bool ok = _session.TryFuseArtifact(mainUid, materialUid);
            if (!ok && DialogRequested != null)
            {
                string reason = "主法宝词条槽已满";
                DialogRequested("融合失败", reason + "，未发生任何变化。", "确定", null);
                return;
            }

            _fusePicking = false;
            AfterChange();
        }

        void ConfirmDecompose(ArtifactInstanceSave inst, ArtifactRow row)
        {
            int stone = DecomposeStone(row.qualityTier);
            string message =
                $"分解：{row.name}（{QualityName(row.qualityTier)}）\n" +
                $"将获得灵石 ◆{stone}，实例与全部词条一并消失。\n\n上阵件不可分解。";

            if (DialogRequested == null)
            {
                DoDecompose(inst.uid);
                return;
            }

            DialogRequested("确认分解？", message, "确认分解", () => DoDecompose(inst.uid));
        }

        void DoDecompose(long uid)
        {
            if (!_session.TryDecomposeArtifact(uid)) return;
            if (_detailUid == uid)
            {
                _detailUid = 0;
                _fusePicking = false;
                RemoveDetail();
            }
            AfterChange();
        }

        /// <summary>After equip / fuse / salvage: rebuild immediately (signature changes; Refresh also backstops).</summary>
        void AfterChange()
        {
            _detailSignature = null;
            _inventorySignature = BuildInventorySignature();
            RebuildAll();
        }

        // ---------------- Text helpers ----------------

        ArtifactRow ResolveRow(ArtifactInstanceSave inst)
        {
            if (inst == null || string.IsNullOrEmpty(inst.id)) return null;
            return _session.Configs.Artifacts.TryGet(inst.id, out ArtifactRow row) ? row : null;
        }

        static string QualityName(int tier)
            => tier >= 1 && tier < SkillLoadoutSystem.QualityNames.Length
                ? SkillLoadoutSystem.QualityNames[tier]
                : "凡品";

        static string SlotMark(int slot)
        {
            switch (slot)
            {
                case 0: return "①";
                case 1: return "②";
                default: return "③";
            }
        }

        static bool IsCritStat(string statId)
            => statId == StatIds.CultivationCritMultiplier || statId == StatIds.SpiritStoneCritMultiplier;

        static string MainStatText(ArtifactRow row)
            => StatIds.DisplayName(row.mainStatId);

        static string MainStatValueText(ArtifactRow row)
            => IsCritStat(row.mainStatId)
                ? "+" + row.mainCrit.ToString("0.##")
                : "+" + row.mainPercent.ToString("0.#") + "%";

        Label BuildAffixLine(string statId, int tier)
        {
            AffixTierRow tierRow = FindAffixTier(tier);
            string tierName = tierRow != null && !string.IsNullOrEmpty(tierRow.name) ? tierRow.name : "普通";
            string value = "?";
            if (tierRow != null)
            {
                value = IsCritStat(statId)
                    ? "+" + tierRow.critBonus.ToString("0.##")
                    : "+" + tierRow.percentBonus.ToString("0.#") + "%";
            }

            var line = new Label($"· {StatIds.DisplayName(statId)}  {value}    {tierName}");
            line.AddToClassList("artifact-affix-line");
            line.AddToClassList("artifact-affix-" + Math.Clamp(tier, 1, 3));
            return line;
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

        int DecomposeStone(int qualityTier)
        {
            DecomposeRuleRow rule = FindDecomposeRule(qualityTier);
            return rule != null ? rule.decomposeStone : 0;
        }

        DecomposeRuleRow FindDecomposeRule(int qualityTier)
        {
            if (_session.Configs.ArtifactDecomposeRules == null) return null;
            foreach (DecomposeRuleRow row in _session.Configs.ArtifactDecomposeRules.Rows)
            {
                if (row != null && row.tier == qualityTier) return row;
            }
            return null;
        }

        /// <summary>Number of statIds the main artifact lacks, capped by the remaining empty slots.</summary>
        static int CountTransferable(ArtifactInstanceSave main, ArtifactInstanceSave material, int free)
        {
            if (free <= 0 || material.affixes == null) return 0;

            int count = 0;
            foreach (ArtifactAffixSave affix in material.affixes)
            {
                if (count >= free) break;
                if (affix == null || string.IsNullOrEmpty(affix.statId)) continue;

                bool duplicated = false;
                if (main.affixes != null)
                {
                    foreach (ArtifactAffixSave existing in main.affixes)
                    {
                        if (existing != null && existing.statId == affix.statId) { duplicated = true; break; }
                    }
                }

                if (!duplicated) count++;
            }

            return count;
        }

        bool HasFusableMaterial(ArtifactInstanceSave main)
        {
            int tier = Math.Clamp(ResolveRow(main)?.qualityTier ?? 1, 1, 4);
            int slots = ArtifactAffixGenerator.SlotCount(tier);
            int used = main.affixes != null ? main.affixes.Count : 0;
            int free = slots - used;
            if (free <= 0) return false;

            foreach (ArtifactInstanceSave inst in _session.GetArtifactInventory())
            {
                if (inst.uid == main.uid || _session.IsArtifactEquipped(inst.uid)) continue;
                if (CountTransferable(main, inst, free) > 0) return true;
            }
            return false;
        }

        string BuildSummary()
        {
            int equipped = 0;
            for (int slot = 0; slot < ArtifactInstanceSave.EquippedSlotCount; slot++)
            {
                if (_session.GetEquippedArtifact(slot) != null) equipped++;
            }

            int inventory = _session.GetArtifactInventory().Count;
            return $"上阵 {equipped}/{ArtifactInstanceSave.EquippedSlotCount} · 库存 {inventory} 件 · 上阵法宝属性已生效";
        }

        string BuildInventorySignature()
        {
            var parts = new List<string>();
            for (int slot = 0; slot < ArtifactInstanceSave.EquippedSlotCount; slot++)
            {
                ArtifactInstanceSave inst = _session.GetEquippedArtifact(slot);
                parts.Add(inst != null ? inst.uid.ToString() : "-");
            }
            parts.Add("|");
            foreach (ArtifactInstanceSave inst in _session.GetArtifactInventory())
            {
                int count = inst.affixes != null ? inst.affixes.Count : 0;
                parts.Add(inst.uid + ":" + inst.id + ":" + count);
            }
            return string.Join(",", parts);
        }
    }
}
