using System;
using System.Collections.Generic;
using Game.Core;
using Game.Data;
using Game.Framework.Numbers;
using Game.Framework.UI;
using UnityEngine;
using UnityEngine.UIElements;

namespace Game.UI
{
    /// <summary>
    /// Artifact panel (T9).
    /// Equipped slots stay fixed inside the drawer; inventory scrolls in its own ScrollView.
    /// Inventory lists owned instances only (meta.artifactInstances by uid); duplicates take separate cells.
    /// Click a cell to open details: main stat / affix tier (common white, rare green, perfect gold) / equip / unequip / fuse / salvage.
    /// Fuse switches the overlay into material picking; each affix rolls independently (ArtifactFuseRate) and FuseArtifact runs only after confirmation.
    /// A full main artifact can swap one affix for a different-stat material affix chosen by the player.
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

        /// <summary>True while the fuse overlay is choosing a swap pair (full main artifact).</summary>
        bool _swapPicking;

        /// <summary>Material instance whose swap pair is being chosen; 0 = none.</summary>
        long _swapMaterialUid;

        /// <summary>Selected swap source / target statIds; null = not selected.</summary>
        string _swapSourceStatId;
        string _swapTargetStatId;

        /// <summary>Pending fuse confirmation rendered in-panel (artifact-detail shell); null = none.</summary>
        FuseRequest _fuseConfirm;

        /// <summary>Last fuse result rendered in-panel; null = none.</summary>
        ArtifactFuseResult _fuseResult;

        /// <summary>Captured fuse parameters so the in-panel confirm overlay can execute without re-resolving.</summary>
        sealed class FuseRequest
        {
            public long mainUid;
            public long materialUid;
            public ArtifactRow materialRow;
            public ArtifactFusePlan plan;
            public string swapSource;
            public string swapTarget;
        }

        VisualElement _fixedZone;
        VisualElement _detailOverlay;

        /// <summary>Drag banner below the slots; rebuilt by RebuildAll.</summary>
        VisualElement _pickupHint;
        Label _pickupHintLabel;

        /// <summary>Slot roots by index, kept for drag hit-testing and highlights without rebuilding.</summary>
        readonly Dictionary<int, VisualElement> _slotViews = new Dictionary<int, VisualElement>();

        /// <summary>Highlight cache: rebuilds of cell instances clear it so the new elements get restyled.</summary>
        string _highlightSignature;

        /// <summary>Drag state: the artifact being dragged and the slot it came from (-1 = inventory).</summary>
        bool _dragging;
        long _dragArtifactUid;
        int _dragFromSlot = -1;
        int _dragPointerId = -1;
        VisualElement _dragGhost;
        Vector3 _dragPosition;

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

            // Long-press starts a drag; the panel root captures the pointer so every move / release lands here.
            _root.RegisterCallback<PointerMoveEvent>(OnDragMove);
            _root.RegisterCallback<PointerUpEvent>(OnDragEnd);
            _root.RegisterCallback<PointerCancelEvent>(OnDragCancel);
        }

        public event Action CloseRequested;

        /// <summary>Raised when a confirm dialog is needed (fuse / salvage); MainScreenController shows it via ShowDialog.</summary>
        public event Action<string, string, string, Action> DialogRequested;

        protected override void OnOpen()
        {
            _root.style.display = DisplayStyle.Flex;
            _detailUid = 0;
            _fusePicking = false;
            ResetSwapState();
            _fuseConfirm = null;
            _fuseResult = null;
            _inventorySignature = null;
            CancelDrag();
            RebuildAll();
        }

        protected override void OnClose()
        {
            _root.style.display = DisplayStyle.None;
            _detailUid = 0;
            _fusePicking = false;
            ResetSwapState();
            _fuseConfirm = null;
            _fuseResult = null;
            _detailSignature = null;
            CancelDrag();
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
            UpdateHint();

            // Scroll lock must be re-applied in the per-frame poll: the first RebuildAll may run before layout settles (viewport = 0).
            PanelListFitter.Update(_list);
        }

        // ---------------- Fixed area (equipped slots) ----------------

        void RebuildAll()
        {
            if (_list == null) return;

            _slotViews.Clear();

            RebuildFixedZone();
            RebuildBag();

            UIFonts.Apply(_list);
            PanelListFitter.Update(_list);

            // New cell instances start unstyled: drop the cache so highlight state is painted onto them.
            _highlightSignature = null;
            RefreshSlotHighlight();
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
            _fixedZone.Add(BuildPickupHint());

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

            // Click opens this slot's detail; long-press an occupied slot starts dragging it to another slot.
            // Every slot is a drop target while dragging, empty ones included.
            LongPressManipulator longPress = null;
            if (row != null)
            {
                var mark = new Label("阵");
                mark.AddToClassList("artifact-slot-mark");
                frame.Add(mark);

                longPress = new LongPressManipulator(() => BeginDragFromSlot(slot, longPress, box));
                box.AddManipulator(longPress);
            }

            box.AddManipulator(new Clickable(() =>
            {
                if (longPress != null && longPress.ConsumeClickSuppression()) return;
                OnSlotClicked(slot);
            }));
            _slotViews[slot] = box;

            return box;
        }

        /// <summary>Drag banner: dragged artifact / source slot, plus a cancel button.</summary>
        VisualElement BuildPickupHint()
        {
            var box = new VisualElement();
            box.AddToClassList("artifact-pickup-hint");

            var label = new Label();
            label.AddToClassList("artifact-pickup-hint-text");
            box.Add(label);

            var cancel = new Button { text = "取消" };
            cancel.AddToClassList("artifact-pickup-cancel");
            cancel.clicked += CancelDrag;
            box.Add(cancel);

            _pickupHint = box;
            _pickupHintLabel = label;
            UpdateHint();
            return box;
        }

        /// <summary>Refresh the banner from drag state; auto-exits when the dragged artifact disappears.</summary>
        void UpdateHint()
        {
            if (_pickupHint == null) return;

            if (!_dragging)
            {
                _pickupHint.style.display = DisplayStyle.None;
                return;
            }

            ArtifactInstanceSave dragged = _session.GetArtifactInstance(_dragArtifactUid);
            ArtifactRow row = ResolveRow(dragged);
            if (row == null)
            {
                CancelDrag();
                return;
            }

            _pickupHint.style.display = DisplayStyle.Flex;
            if (_pickupHintLabel != null)
                _pickupHintLabel.text = _dragFromSlot < 0
                    ? $"拖动【{row.name}】到上方阵位松手：上阵 / 替换，松手空白取消"
                    : $"拖动【阵位 {_dragFromSlot + 1} · {row.name}】到另一个阵位松手交换，松手空白取消";
        }

        // ---------------- Long-press drag ----------------

        /// <summary>Long-press an inventory artifact: drag it onto a slot to equip / replace.</summary>
        void BeginDragFromBag(ArtifactInstanceSave inst, ArtifactRow row, LongPressManipulator press, VisualElement source)
            => BeginDrag(inst, row, -1, press, source);

        /// <summary>Long-press an occupied slot: drag that slot's artifact onto another slot to swap.</summary>
        void BeginDragFromSlot(int slot, LongPressManipulator press, VisualElement source)
        {
            ArtifactInstanceSave inst = _session.GetEquippedArtifact(slot);
            ArtifactRow row = ResolveRow(inst);
            if (inst == null || row == null) return;
            BeginDrag(inst, row, slot, press, source);
        }

        void BeginDrag(ArtifactInstanceSave inst, ArtifactRow row, int fromSlot, LongPressManipulator press, VisualElement source)
        {
            CancelDrag();

            _dragging = true;
            _dragArtifactUid = inst.uid;
            _dragFromSlot = fromSlot;
            _dragPointerId = press != null ? press.LastPointerId : -1;
            _detailUid = 0;
            RemoveDetail();

            // Capture on the panel root: the inventory lives inside a ScrollView whose touch-drag would
            // otherwise steal the pointer and stop the ghost from following the finger.
            if (_dragPointerId >= 0) _root.CapturePointer(_dragPointerId);

            _dragGhost = new VisualElement { pickingMode = PickingMode.Ignore };
            _dragGhost.AddToClassList("drag-ghost");
            var icon = new VisualElement();
            icon.AddToClassList("artifact-icon");
            icon.AddToClassList("artifact-bag-icon");
            icon.AddToClassList("artifact-icon-" + row.id);
            _dragGhost.Add(icon);
            _root.Add(_dragGhost);

            _dragPosition = source != null ? (Vector3)source.worldBound.center : Vector3.zero;
            UpdateDragGhost();
            RefreshSlotHighlight();
            UpdateHint();
        }

        void OnDragMove(PointerMoveEvent evt)
        {
            if (!_dragging) return;
            _dragPosition = evt.position;
            UpdateDragGhost();
        }

        void OnDragEnd(PointerUpEvent evt)
        {
            if (!_dragging) return;
            EndDrag(evt.position);
        }

        void OnDragCancel(PointerCancelEvent evt)
        {
            // 拖拽只由 PointerUp 结束：取消事件不应中断正在进行的拖拽。
        }

        /// <summary>Drop at a panel position: hit a slot to equip / swap, otherwise cancel.</summary>
        void EndDrag(Vector2 position)
        {
            int targetSlot = HitSlot(position);
            long uid = _dragArtifactUid;
            int fromSlot = _dragFromSlot;
            CancelDrag();

            if (targetSlot < 0 || targetSlot == fromSlot) return;

            bool changed = fromSlot < 0
                ? _session.TryEquipArtifact(uid, targetSlot)
                : SwapArtifactSlots(fromSlot, targetSlot);

            if (changed) AfterChange();
        }

        /// <summary>Swap two equipped slots; an empty target receives the artifact. Nothing is destroyed.</summary>
        bool SwapArtifactSlots(int from, int to)
        {
            ArtifactInstanceSave a = _session.GetEquippedArtifact(from);
            ArtifactInstanceSave b = _session.GetEquippedArtifact(to);
            if (a == null) return false;
            if (b == null) return _session.TryEquipArtifact(a.uid, to);

            // Move a into `to` (b returns to the inventory), then put b into the freed `from`.
            return _session.TryEquipArtifact(a.uid, to) && _session.TryEquipArtifact(b.uid, from);
        }

        void CancelDrag()
        {
            if (!_dragging) return;

            _dragging = false;
            _dragArtifactUid = 0;
            _dragFromSlot = -1;

            if (_dragGhost != null)
            {
                _dragGhost.RemoveFromHierarchy();
                _dragGhost = null;
            }

            if (_dragPointerId >= 0)
            {
                if (_root.HasPointerCapture(_dragPointerId)) _root.ReleasePointer(_dragPointerId);
                _dragPointerId = -1;
            }

            RefreshSlotHighlight();
            UpdateHint();
        }

        void UpdateDragGhost()
        {
            if (_dragGhost == null) return;
            Vector2 local = (Vector2)_dragPosition - _root.worldBound.position;
            _dragGhost.style.left = local.x - 48f;
            _dragGhost.style.top = local.y - 48f;
        }

        int HitSlot(Vector2 position)
        {
            foreach (var pair in _slotViews)
            {
                if (pair.Value != null && pair.Value.worldBound.Contains(position)) return pair.Key;
            }
            return -1;
        }

        /// <summary>Highlight (cached by state; RebuildAll resets the cache): every slot is a drop target while dragging.</summary>
        void RefreshSlotHighlight()
        {
            string signature = _dragging ? "1" : "0";
            if (signature == _highlightSignature) return;
            _highlightSignature = signature;

            foreach (var pair in _slotViews)
            {
                if (pair.Value == null) continue;
                pair.Value.EnableInClassList("artifact-slot-picked", _dragging && pair.Key == _dragFromSlot);
                pair.Value.EnableInClassList("artifact-slot-target", _dragging);
            }
        }

        /// <summary>Slot click keeps its old meaning: open the detail of the equipped artifact.</summary>
        void OnSlotClicked(int slot)
        {
            ArtifactInstanceSave inst = _session.GetEquippedArtifact(slot);
            if (inst != null) OpenDetail(inst.uid);
        }

        /// <summary>Inventory click keeps its old meaning: open the detail.</summary>
        void OnBagCellClicked(long uid) => OpenDetail(uid);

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

            // 底部显示法宝名字：图标在上、名字在下；上阵 / 词条数角标绝对定位叠在图标两角
            var name = new Label(row.name);
            name.AddToClassList("artifact-bag-name");
            cell.Add(name);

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
            LongPressManipulator longPress = null;
            longPress = new LongPressManipulator(() => BeginDragFromBag(inst, row, longPress, cell));
            cell.AddManipulator(longPress);
            cell.clicked += () =>
            {
                if (longPress.ConsumeClickSuppression()) return;
                OnBagCellClicked(uid);
            };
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
            ResetSwapState();
            _fuseConfirm = null;
            _fuseResult = null;
            _detailSignature = null;
            RefreshDetail();
        }

        /// <summary>Clear the swap-pair selection (and leave swap mode).</summary>
        void ResetSwapState()
        {
            _swapPicking = false;
            _swapMaterialUid = 0;
            _swapSourceStatId = null;
            _swapTargetStatId = null;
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
            string signature =
                $"{_detailUid}|{equipSlot}|{affixCount}|{slots}|{inst.fuseLuck}|" +
                $"{(_fusePicking ? 1 : 0)}|{(_swapPicking ? 1 : 0)}|{_swapMaterialUid}|{_swapSourceStatId}|{_swapTargetStatId}|" +
                $"{(_fuseConfirm != null ? 1 : 0)}|{(_fuseResult != null ? 1 : 0)}";

            if (_detailOverlay != null && signature == _detailSignature) return;

            // RemoveDetail also clears the signature, so assign it afterwards: otherwise every frame rebuilds the
            // overlay and a press/release pair lands on two different button instances, so Clickable never fires.
            RemoveDetail();
            _detailSignature = signature;
            if (!IsVisible) return;

            if (_fuseResult != null)
            {
                _detailOverlay = BuildFuseResultOverlay(row, _fuseResult);
            }
            else if (_fuseConfirm != null)
            {
                _detailOverlay = BuildFuseConfirmOverlay(row, _fuseConfirm);
            }
            else if (_swapPicking)
            {
                ArtifactInstanceSave material = _swapMaterialUid != 0 ? _session.GetArtifactInstance(_swapMaterialUid) : null;
                ArtifactRow materialRow = ResolveRow(material);
                if (materialRow != null)
                {
                    _detailOverlay = BuildSwapPicker(inst, row, material, materialRow);
                }
                else
                {
                    ResetSwapState();
                }
            }

            if (_detailOverlay == null)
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
                $"{StatIds.DisplayName(row.mainStatId)} · {(equipSlot >= 0 ? "上阵第 " + (equipSlot + 1) + " 位" : "库中")} · 词条 {used}/{slots}" +
                (inst.fuseLuck > 0 ? $" · 幸运 +{inst.fuseLuck}%" : string.Empty));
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
                : "未上阵不生效 · 可作融合素材或分解。融合：素材词条逐条按概率附生；同属性只升不降；槽满可换属性；素材整件消耗。");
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
                    bool ok = _session.TryUnequipArtifact(equipSlot);
                    GameAudio.PlaySfx(ok ? SfxId.ArtifactEquip : SfxId.ActionFail);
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
                    bool ok = _session.TryEquipArtifact(inst.uid, empty);
                    GameAudio.PlaySfx(ok ? SfxId.ArtifactEquip : SfxId.ActionFail);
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
                    bool ok = _session.TryEquipArtifact(inst.uid, target);
                    GameAudio.PlaySfx(ok ? SfxId.ArtifactEquip : SfxId.ActionFail);
                    AfterChange();
                };
                actions.Add(replace);
            }
        }

        void BuildExtraActions(VisualElement actions, ArtifactInstanceSave inst, ArtifactRow row, int equipSlot, int used, int slots)
        {
            bool equipped = equipSlot >= 0;
            bool full = used >= slots;

            var fuse = new Button { text = full ? "融合 / 换属性" : "融合" };
            fuse.AddToClassList("skill-action-button");
            fuse.SetEnabled(HasFusableMaterial(inst));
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

        // ---------------- Fuse material picking ----------------

        VisualElement BuildFusePicker(ArtifactInstanceSave main, ArtifactRow mainRow)
        {
            int tier = Math.Clamp(mainRow.qualityTier, 1, 4);
            int slots = ArtifactAffixGenerator.SlotCount(tier);
            int used = main.affixes != null ? main.affixes.Count : 0;
            int free = slots - used;

            var overlay = new VisualElement { name = "artifact-detail" };
            overlay.AddToClassList("artifact-detail");

            string luckText = main.fuseLuck > 0 ? $" · 幸运 +{main.fuseLuck}%" : "";
            var head = new Label($"选择素材 · 主：{mainRow.name}（空槽 {free}{luckText}）");
            head.AddToClassList("artifact-detail-title");
            overlay.Add(head);

            var hint = new Label("素材词条逐条按概率附生；同属性只升不降；槽满可换属性；素材整件消耗，融合不消耗货币。上阵件不可作素材。");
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
                list.Add(BuildFuseRow(main, inst, row));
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

        VisualElement BuildFuseRow(ArtifactInstanceSave main, ArtifactInstanceSave material, ArtifactRow row)
        {
            ArtifactFusePlan plan = _session.PreviewFuseArtifact(main.uid, material.uid);
            bool canAct = plan.HasCandidate || plan.CanSwap;

            var button = new Button { name = "fuse-" + material.uid };
            button.AddToClassList("artifact-fuse-row");
            button.SetEnabled(canAct);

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
            textBox.Add(name);

            foreach (ArtifactFuseRoll roll in plan.rolls) textBox.Add(FuseRollLine(roll));
            foreach (ArtifactFuseRoll blocked in plan.blocked) textBox.Add(FuseBlockedLine(blocked));
            foreach (ArtifactFuseRoll swap in plan.swapSources) textBox.Add(FuseSwapOfferLine(swap));

            var summary = new Label(BuildPlanSummary(plan));
            summary.AddToClassList("artifact-fuse-sub");
            textBox.Add(summary);

            if (!canAct)
            {
                var blocked = new Label(BuildFuseBlockedReason(plan, material));
                blocked.AddToClassList("artifact-fuse-warn");
                textBox.Add(blocked);
            }

            button.Add(textBox);

            if (canAct)
            {
                button.clicked += () => OnFuseRowClicked(main, material, row, plan);
            }

            return button;
        }

        void OnFuseRowClicked(ArtifactInstanceSave main, ArtifactInstanceSave material, ArtifactRow materialRow, ArtifactFusePlan plan)
        {
            if (plan.CanSwap)
            {
                _swapPicking = true;
                _swapMaterialUid = material.uid;
                _swapSourceStatId = null;
                _swapTargetStatId = null;
                _detailSignature = null;
                RefreshDetail();
                return;
            }

            ConfirmFuse(main, material, materialRow, plan, null, null);
        }

        // ---------------- Swap picker (full main: choose source -> target) ----------------

        VisualElement BuildSwapPicker(ArtifactInstanceSave main, ArtifactRow mainRow,
            ArtifactInstanceSave material, ArtifactRow materialRow)
        {
            ArtifactFusePlan options = _session.PreviewFuseArtifact(main.uid, material.uid);
            bool pairSelected = !string.IsNullOrEmpty(_swapSourceStatId) && !string.IsNullOrEmpty(_swapTargetStatId);
            ArtifactFusePlan exec = pairSelected
                ? _session.PreviewFuseArtifact(main.uid, material.uid, _swapSourceStatId, _swapTargetStatId)
                : options;

            var overlay = new VisualElement { name = "artifact-detail" };
            overlay.AddToClassList("artifact-detail");

            string luckText = options.luckAtStart > 0 ? $" · 幸运 +{options.luckAtStart}%" : "";
            var head = new Label($"槽满换属性 · 主：{mainRow.name}（{QualityName(mainRow.qualityTier)}{luckText}）");
            head.AddToClassList("artifact-detail-title");
            overlay.Add(head);

            var hint = new Label("可选：用素材的一条词条替换主法宝的一条词条（允许降档）。上面的附生 / 升档判定仍会执行；不选则只执行附生。素材整件消耗。");
            hint.AddToClassList("artifact-detail-note");
            overlay.Add(hint);

            var scroll = new ScrollView();
            scroll.AddToClassList("artifact-fuse-list");
            VisualElement body = scroll.contentContainer;

            body.Add(SectionLabel($"素材：{materialRow.name}（{QualityName(materialRow.qualityTier)}）"));
            foreach (ArtifactFuseRoll roll in exec.rolls) body.Add(FuseRollLine(roll));
            foreach (ArtifactFuseRoll blocked in exec.blocked) body.Add(FuseBlockedLine(blocked));

            if (options.swapSources.Count > 0)
            {
                body.Add(SectionLabel("换属性来源（素材词条，点选 1 条）"));
                var sourceChips = new VisualElement();
                sourceChips.AddToClassList("artifact-swap-chips");
                foreach (ArtifactFuseRoll source in options.swapSources)
                {
                    var chip = new Button { text = $"{StatIds.DisplayName(source.statId)}·{TierName(source.tier)} {source.ratePercent}%" };
                    chip.AddToClassList("artifact-swap-chip");
                    if (source.statId == _swapSourceStatId) chip.AddToClassList("selected");
                    string statId = source.statId;
                    chip.clicked += () =>
                    {
                        _swapSourceStatId = _swapSourceStatId == statId ? null : statId;
                        _detailSignature = null;
                        RefreshDetail();
                    };
                    sourceChips.Add(chip);
                }
                body.Add(sourceChips);
            }

            if (options.swapTargets.Count > 0)
            {
                body.Add(SectionLabel("被替换的主法宝词条（点选 1 条）"));
                var targetChips = new VisualElement();
                targetChips.AddToClassList("artifact-swap-chips");
                foreach (ArtifactFuseRoll target in options.swapTargets)
                {
                    var chip = new Button { text = $"{StatIds.DisplayName(target.statId)}·{TierName(target.tier)}" };
                    chip.AddToClassList("artifact-swap-chip");
                    if (target.statId == _swapTargetStatId) chip.AddToClassList("selected");
                    string statId = target.statId;
                    chip.clicked += () =>
                    {
                        _swapTargetStatId = _swapTargetStatId == statId ? null : statId;
                        _detailSignature = null;
                        RefreshDetail();
                    };
                    targetChips.Add(chip);
                }
                body.Add(targetChips);
            }

            ArtifactFuseRoll chosenSource = exec.rolls.Find(r => r.kind == ArtifactFuseKind.Swap);
            ArtifactFuseRoll chosenTarget = chosenSource != null
                ? options.swapTargets.Find(t => t.targetIndex == chosenSource.targetIndex)
                : null;

            if (chosenSource != null && chosenTarget != null && chosenSource.tier < chosenTarget.tier)
            {
                var warn = new Label($"注意：会把「{StatIds.DisplayName(chosenTarget.statId)} {TierName(chosenTarget.tier)}」降为「{StatIds.DisplayName(chosenSource.statId)} {TierName(chosenSource.tier)}」。");
                warn.AddToClassList("artifact-fuse-warn");
                body.Add(warn);
            }

            if (options.gap > 0)
            {
                var warn = new Label($"越级：素材品级高 {options.gap} 级，附生率已降低。");
                warn.AddToClassList("artifact-fuse-warn");
                body.Add(warn);
            }

            overlay.Add(scroll);

            var actions = new VisualElement();
            actions.AddToClassList("artifact-detail-actions");

            if (pairSelected)
            {
                var clear = new Button { text = "清除选择" };
                clear.AddToClassList("skill-action-button");
                clear.clicked += () =>
                {
                    _swapSourceStatId = null;
                    _swapTargetStatId = null;
                    _detailSignature = null;
                    RefreshDetail();
                };
                actions.Add(clear);
            }

            var back = new Button { text = "返回选材" };
            back.AddToClassList("skill-action-button");
            back.clicked += () =>
            {
                _swapPicking = false;
                _swapMaterialUid = 0;
                _swapSourceStatId = null;
                _swapTargetStatId = null;
                _detailSignature = null;
                RefreshDetail();
            };
            actions.Add(back);

            var confirm = new Button { text = pairSelected ? "确认换属性" : "确认附生" };
            confirm.AddToClassList("skill-action-button");
            confirm.AddToClassList("primary");
            confirm.SetEnabled(exec.HasCandidate);
            confirm.clicked += () => ConfirmFuse(main, material, materialRow, exec, _swapSourceStatId, _swapTargetStatId);
            actions.Add(confirm);

            overlay.Add(actions);
            return overlay;
        }

        static Label SectionLabel(string text)
        {
            var label = new Label(text);
            label.AddToClassList("artifact-swap-title");
            return label;
        }

        // ---------------- Fusion lines / confirm / result ----------------

        Label FuseRollLine(ArtifactFuseRoll roll)
        {
            var line = new Label(FuseRollText(roll));
            line.AddToClassList("artifact-fuse-affix");
            line.AddToClassList("artifact-affix-" + Math.Clamp(roll.tier, 1, 3));
            return line;
        }

        string FuseRollText(ArtifactFuseRoll roll)
        {
            switch (roll.kind)
            {
                case ArtifactFuseKind.Upgrade:
                    return $"· {StatIds.DisplayName(roll.statId)} 升档为 {TierName(roll.tier)}  {roll.ratePercent}%";
                case ArtifactFuseKind.Swap:
                    return $"· 换属性：{StatIds.DisplayName(roll.statId)} {TierName(roll.tier)} 替换「{StatIds.DisplayName(roll.targetStatId)}」  {roll.ratePercent}%";
                default:
                    return $"· {StatIds.DisplayName(roll.statId)} {TierName(roll.tier)} 附生  {roll.ratePercent}%";
            }
        }

        Label FuseBlockedLine(ArtifactFuseRoll roll)
        {
            string reason = roll.kind == ArtifactFuseKind.BlockedSameStat ? "同属性档位不高于主法宝" : "槽位不足";
            var line = new Label($"· {StatIds.DisplayName(roll.statId)} {TierName(roll.tier)} → 不可附生（{reason}）");
            line.AddToClassList("artifact-fuse-affix");
            line.AddToClassList("artifact-fuse-blocked");
            return line;
        }

        Label FuseSwapOfferLine(ArtifactFuseRoll roll)
        {
            var line = new Label($"· {StatIds.DisplayName(roll.statId)} {TierName(roll.tier)} → 可换属性  {roll.ratePercent}%");
            line.AddToClassList("artifact-fuse-affix");
            line.AddToClassList("artifact-affix-" + Math.Clamp(roll.tier, 1, 3));
            return line;
        }

        string BuildPlanSummary(ArtifactFusePlan plan)
        {
            if (plan.rolls.Count == 0)
                return plan.CanSwap ? "槽满 · 可换属性（点选来源与目标）" : "无可附生词条";

            double none = 1.0;
            foreach (ArtifactFuseRoll roll in plan.rolls)
                none *= 1.0 - Math.Clamp(roll.ratePercent, 0, 100) / 100.0;

            int atLeastOne = (int)Math.Round((1.0 - none) * 100.0);
            return $"判定 {plan.rolls.Count} 条 · 至少成 1 条 {atLeastOne}%" + (plan.CanSwap ? " · 可换属性" : "");
        }

        string TierName(int tier)
        {
            AffixTierRow row = FindAffixTier(tier);
            if (row != null && !string.IsNullOrEmpty(row.name)) return row.name;
            switch (tier)
            {
                case 2: return "优秀";
                case 3: return "完美";
                default: return "普通";
            }
        }

        /// <summary>Open the in-panel confirm overlay (same artifact-detail shell as the info card).</summary>
        void ConfirmFuse(ArtifactInstanceSave main, ArtifactInstanceSave material, ArtifactRow materialRow,
            ArtifactFusePlan plan, string swapSource, string swapTarget)
        {
            _fuseConfirm = new FuseRequest
            {
                mainUid = main.uid,
                materialUid = material.uid,
                materialRow = materialRow,
                plan = plan,
                swapSource = swapSource,
                swapTarget = swapTarget
            };
            _detailSignature = null;
            RefreshDetail();
        }

        /// <summary>Execute the captured fuse request and show the result in-panel (never the global dialog).</summary>
        void DoFuse(FuseRequest request)
        {
            ArtifactFuseResult result = _session.FuseArtifact(
                request.mainUid, request.materialUid, request.swapSource, request.swapTarget);

            GameAudio.PlaySfx(result != null && result.successCount > 0 ? SfxId.FuseSuccess : SfxId.FuseFail);

            _fuseConfirm = null;
            _fusePicking = false;
            ResetSwapState();
            _fuseResult = result;

            // Affix / luck / inventory changes must rebuild the grid and the detail header before the result is drawn.
            AfterChange();
        }

        /// <summary>Confirm overlay: judgement preview + cancel / confirm, all inside the artifact drawer.</summary>
        VisualElement BuildFuseConfirmOverlay(ArtifactRow mainRow, FuseRequest request)
        {
            var overlay = new VisualElement { name = "artifact-detail" };
            overlay.AddToClassList("artifact-detail");

            var head = new Label($"确认融合 · 主：{mainRow.name}（{QualityName(mainRow.qualityTier)}）");
            head.AddToClassList("artifact-detail-title");
            overlay.Add(head);

            overlay.Add(BuildFuseJudgement(request.plan, request.materialRow));

            var actions = new VisualElement();
            actions.AddToClassList("artifact-detail-actions");

            var cancel = new Button { text = "返回选材" };
            cancel.AddToClassList("skill-action-button");
            cancel.clicked += () =>
            {
                _fuseConfirm = null;
                _detailSignature = null;
                RefreshDetail();
            };
            actions.Add(cancel);

            var confirm = new Button { text = "确认融合" };
            confirm.AddToClassList("skill-action-button");
            confirm.AddToClassList("primary");
            confirm.clicked += () => DoFuse(request);
            actions.Add(confirm);

            overlay.Add(actions);
            return overlay;
        }

        /// <summary>Result overlay: per-roll success / failure + luck change + return button.</summary>
        VisualElement BuildFuseResultOverlay(ArtifactRow mainRow, ArtifactFuseResult result)
        {
            var overlay = new VisualElement { name = "artifact-detail" };
            overlay.AddToClassList("artifact-detail");

            bool anySuccess = result.successCount > 0;
            var head = new Label(anySuccess ? "融合完成" : "融合结束");
            head.AddToClassList("artifact-detail-title");
            overlay.Add(head);

            var scroll = new ScrollView();
            scroll.AddToClassList("artifact-fuse-list");
            VisualElement body = scroll.contentContainer;

            body.Add(SectionLabel($"主法宝：{mainRow.name}（{QualityName(mainRow.qualityTier)}）"));

            if (result.plan != null && result.plan.rolls.Count > 0)
            {
                body.Add(SectionLabel("—— 本次判定 ——"));
                foreach (ArtifactFuseRoll roll in result.plan.rolls)
                    body.Add(BuildFuseResultLine(roll));
            }
            else
            {
                var failed = new Label(string.IsNullOrEmpty(result.reason)
                    ? "没有可附生的词条，素材未被消耗。"
                    : result.reason + "，素材未被消耗。");
                failed.AddToClassList("artifact-fuse-warn");
                body.Add(failed);
            }

            var luck = new Label(anySuccess
                ? $"幸运值清零（{result.luckAtStart}% → 0%）"
                : $"全部失败：幸运值 {result.luckAtStart}% → {result.luckAfter}%（下次附生率提升）");
            luck.AddToClassList("artifact-detail-note");
            body.Add(luck);

            if (result.ok)
            {
                var consumed = new Label("素材已被消耗。");
                consumed.AddToClassList("artifact-detail-note");
                body.Add(consumed);
            }

            overlay.Add(scroll);

            var actions = new VisualElement();
            actions.AddToClassList("artifact-detail-actions");
            var back = new Button { text = "返回详情" };
            back.AddToClassList("skill-action-button");
            back.clicked += () =>
            {
                _fuseResult = null;
                _detailSignature = null;
                RefreshDetail();
            };
            actions.Add(back);
            overlay.Add(actions);

            return overlay;
        }

        /// <summary>Shared judgement block for the confirm overlay (rolls / blocked / swap offers / summary / warnings).</summary>
        VisualElement BuildFuseJudgement(ArtifactFusePlan plan, ArtifactRow materialRow)
        {
            var scroll = new ScrollView();
            scroll.AddToClassList("artifact-fuse-list");
            VisualElement body = scroll.contentContainer;

            body.Add(SectionLabel($"素材：{materialRow.name}（{QualityName(materialRow.qualityTier)}）"));

            if (plan.gap > 0)
            {
                var gapWarn = new Label($"越级：素材品级高 {plan.gap} 级，附生率已降低。");
                gapWarn.AddToClassList("artifact-fuse-warn");
                body.Add(gapWarn);
            }

            foreach (ArtifactFuseRoll roll in plan.rolls) body.Add(FuseRollLine(roll));
            foreach (ArtifactFuseRoll blocked in plan.blocked) body.Add(FuseBlockedLine(blocked));
            foreach (ArtifactFuseRoll swap in plan.swapSources) body.Add(FuseSwapOfferLine(swap));

            ArtifactFuseRoll chosenSource = plan.rolls.Find(r => r.kind == ArtifactFuseKind.Swap);
            ArtifactFuseRoll chosenTarget = chosenSource != null && plan.swapTargets != null
                ? plan.swapTargets.Find(t => t.targetIndex == chosenSource.targetIndex)
                : null;
            if (chosenSource != null && chosenTarget != null && chosenSource.tier < chosenTarget.tier)
            {
                var downgradeWarn = new Label(
                    $"注意：会把「{StatIds.DisplayName(chosenTarget.statId)} {TierName(chosenTarget.tier)}」降为「{StatIds.DisplayName(chosenSource.statId)} {TierName(chosenSource.tier)}」。");
                downgradeWarn.AddToClassList("artifact-fuse-warn");
                body.Add(downgradeWarn);
            }

            var summary = new Label(BuildPlanSummary(plan));
            summary.AddToClassList("artifact-fuse-sub");
            body.Add(summary);

            return scroll;
        }

        /// <summary>One result row: green ✓ success / red × failure.</summary>
        Label BuildFuseResultLine(ArtifactFuseRoll roll)
        {
            string mark = roll.success ? "✓" : "×";
            string text;
            switch (roll.kind)
            {
                case ArtifactFuseKind.Upgrade:
                    text = $"{mark} {StatIds.DisplayName(roll.statId)} 升档为 {TierName(roll.tier)}" + (roll.success ? string.Empty : " 失败，原词条保留");
                    break;
                case ArtifactFuseKind.Swap:
                    text = $"{mark} 换属性：{StatIds.DisplayName(roll.statId)} {TierName(roll.tier)} 替换「{StatIds.DisplayName(roll.targetStatId)}」" + (roll.success ? string.Empty : " 失败，原词条保留");
                    break;
                default:
                    text = $"{mark} {StatIds.DisplayName(roll.statId)} {TierName(roll.tier)} 附生" + (roll.success ? string.Empty : " 失败");
                    break;
            }

            var line = new Label(text);
            line.AddToClassList("artifact-fuse-affix");
            line.AddToClassList(roll.success ? "artifact-fuse-success" : "artifact-fuse-fail");
            return line;
        }

        /// <summary>Explain why a material row is not actionable (kept visible instead of a silent disabled row).</summary>
        static string BuildFuseBlockedReason(ArtifactFusePlan plan, ArtifactInstanceSave material)
        {
            int affixCount = material.affixes != null ? material.affixes.Count : 0;
            if (affixCount == 0) return "素材没有词条，无法融合";

            if (plan.blocked.Count > 0)
            {
                bool allSameStat = true;
                foreach (ArtifactFuseRoll roll in plan.blocked)
                {
                    if (roll.kind != ArtifactFuseKind.BlockedSameStat)
                    {
                        allSameStat = false;
                        break;
                    }
                }

                if (allSameStat) return "素材词条与主法宝同属性且档位不高于，无法附生";
                return "主法宝没有空槽，也没有可替换的不同属性词条";
            }

            return "没有可附生的词条";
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
            bool ok = _session.TryDecomposeArtifact(uid);
            GameAudio.PlaySfx(ok ? SfxId.Sell : SfxId.ActionFail);
            if (!ok) return;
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

        static bool IsCritChanceStat(string statId)
            => statId == StatIds.CultivationCritChance || statId == StatIds.SpiritStoneCritChance;

        static bool IsCritMultiplierStat(string statId)
            => statId == StatIds.CultivationCritMultiplier || statId == StatIds.SpiritStoneCritMultiplier;

        static string MainStatText(ArtifactRow row)
            => StatIds.DisplayName(row.mainStatId);

        static string MainStatValueText(ArtifactRow row)
            => IsCritChanceStat(row.mainStatId)
                ? "+" + row.mainCritChance.ToString("0.#") + "%"
                : "+" + row.mainPercent.ToString("0.#") + "%";

        Label BuildAffixLine(string statId, int tier)
        {
            AffixTierRow tierRow = FindAffixTier(tier);
            string tierName = tierRow != null && !string.IsNullOrEmpty(tierRow.name) ? tierRow.name : "普通";
            string value = "?";
            if (tierRow != null)
            {
                value = IsCritMultiplierStat(statId)
                    ? "+" + tierRow.critChancePercent.ToString("0.##")
                    : IsCritChanceStat(statId)
                        ? "+" + tierRow.critChancePercent.ToString("0.#") + "%"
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

        /// <summary>Any material with a judgeable affix (new / upgrade) or an available swap pair.</summary>
        bool HasFusableMaterial(ArtifactInstanceSave main)
        {
            foreach (ArtifactInstanceSave inst in _session.GetArtifactInventory())
            {
                if (inst.uid == main.uid || _session.IsArtifactEquipped(inst.uid)) continue;
                ArtifactFusePlan plan = _session.PreviewFuseArtifact(main.uid, inst.uid);
                if (plan.HasCandidate || plan.CanSwap) return true;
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
