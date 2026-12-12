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
    /// Skill panel v2.4 (user rework 2026-12-05).
    /// Three slots stay fixed inside the drawer; the skill inventory grid scrolls in its own ScrollView.
    /// Slots are universal and not element-bound: any skill fits any slot and they combine freely; slots no longer show a type name.
    /// Inventory shows acquired skills only (granted elsewhere: encounter / secret realm / quest / market; no spirit-stone purchase here);
    /// unacquired skills take no cell; cells use a solid background with a tier-colored border.
    /// Click a cell to open details: bonuses (per level / full set), set linkage (set name / three pieces / equip progress),
    /// equip notes and action buttons (equip / replace / slots full).
    /// Upgrades happen only through the external button below each slot; the in-slot overlay button is "Replace",
    /// which enters replace mode so a skill can be picked from the inventory.
    /// Refresh is polled every frame by UpdateStats: unchanged state code = light update; equip / overwrite = full rebuild.
    /// </summary>
    public sealed class SkillPanel : UIPanel
    {
        /// <summary>Chinese set name (setId to display name) used by the detail overlay; also reused by MarketPanel's inventory overlay.</summary>
        public static readonly Dictionary<string, string> SetDisplayNames = new Dictionary<string, string>
        {
            { "tuna", "吐纳套" }, { "ningqi", "凝气套" }, { "changchun", "长春套" }, { "zhuangong", "站桩套" },
            { "wuxing", "五行套" }, { "xuanyang", "玄阳套" }, { "qingxin", "清心套" }, { "zifu", "紫府套" },
            { "zhoutian", "周天套" }, { "taishang", "太上套" },
        };

        // Cell state codes for acquired skills.
        const int StateCanEquip = 2;
        const int StateEquipped = 4;

        readonly GameSession _session;
        readonly VisualElement _root;
        readonly ScrollView _list;
        readonly Label _stoneValue;
        readonly Dictionary<string, int> _cellStates = new Dictionary<string, int>();
        readonly Dictionary<int, Button> _slotButtons = new Dictionary<int, Button>();
        readonly Dictionary<int, Label> _slotLevelLabels = new Dictionary<int, Label>();
        // 功法按「本」展示：同一功法可能有多本，每本一个格子，所以按 id 存一组标签 / 按钮。
        readonly Dictionary<string, List<Label>> _cellLevelLabels = new Dictionary<string, List<Label>>();
        readonly Dictionary<string, List<Button>> _bagCells = new Dictionary<string, List<Button>>();

        /// <summary>Fixed three-slot area (does not scroll with the inventory); rebuilt by RebuildAll.</summary>
        VisualElement _fixedZone;

        /// <summary>Pickup banner below the slots (inventory pickup or replace mode); rebuilt by RebuildAll.</summary>
        VisualElement _pickupHint;
        Label _pickupHintLabel;

        /// <summary>Replace mode: the slot awaiting a skill picked from the inventory (0 = not in replace mode).</summary>
        int _replaceSlot;

        /// <summary>Slot roots by index, kept for drag hit-testing and highlights without rebuilding.</summary>
        readonly Dictionary<int, VisualElement> _slotViews = new Dictionary<int, VisualElement>();

        /// <summary>Drag state: the skill being dragged and the slot it came from (0 = inventory).</summary>
        bool _dragging;
        string _dragSkillId;
        int _dragFromSlot;
        int _dragPointerId = -1;
        VisualElement _dragGhost;
        Vector3 _dragPosition;

        /// <summary>Highlight cache: rebuilds of cell instances clear it so the new elements get restyled.</summary>
        string _highlightSignature;

        /// <summary>Skill ID whose detail overlay is open; null = closed.</summary>
        string _detailRowId;

        VisualElement _detailOverlay;

        public SkillPanel(string id, string title, GameSession session, VisualElement root)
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

        protected override void OnOpen()
        {
            _root.style.display = DisplayStyle.Flex;
            _detailRowId = null;
            _replaceSlot = 0;
            CancelDrag();
            RebuildAll();
        }

        protected override void OnClose()
        {
            _root.style.display = DisplayStyle.None;
            _detailRowId = null;
            _replaceSlot = 0;
            CancelDrag();
        }

        public void Refresh()
        {
            if (!IsVisible) return;

            if (_stoneValue != null)
            {
                BigNumber stone = _session.Currencies.Get(CurrencyIds.SpiritStone);
                _stoneValue.text = NumberFormatter.Format(stone, 0);
            }

            // Equip / overwrite changes cell semantics (equipped <-> equippable), so rebuild only then; level changes use the light refresh.
            bool structureChanged = false;
            foreach (var row in _session.Configs.Skills.Rows)
            {
                if (!_session.SkillLoadout.IsOwned(row.id)) continue;

                int state = ComputeCellState(row);
                _cellStates.TryGetValue(row.id, out int old);
                if (old != state) structureChanged = true;
                _cellStates[row.id] = state;
            }

            if (structureChanged || _cellLevelLabels.Count == 0)
            {
                RebuildAll();
                return;
            }

            RefreshLevels();
            RefreshDetail();
            UpdateHint();

            // Scroll lock must be re-applied in the per-frame poll: the first RebuildAll may run before layout settles (viewport = 0);
            // when content is shorter than one screen this locks the scrollable range and prevents free dragging.
            PanelListFitter.Update(_list);
        }

        /// <summary>Slots are universal: only equipped vs available matters; tier no longer affects equipping.</summary>
        int ComputeCellState(SkillRow row)
            => _session.SkillLoadout.IsEquipped(row.id) ? StateEquipped : StateCanEquip;

        void RebuildAll()
        {
            if (_list == null) return;

            _cellStates.Clear();
            _cellLevelLabels.Clear();
            _slotButtons.Clear();
            _slotLevelLabels.Clear();
            _bagCells.Clear();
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

        /// <summary>
        /// Fixed area (set status + three slots): inserted before the ScrollView as a sibling of the list,
        /// so the slots stay put while the inventory scrolls.
        /// </summary>
        void RebuildFixedZone()
        {
            _fixedZone?.RemoveFromHierarchy();

            _fixedZone = new VisualElement();
            _fixedZone.AddToClassList("skill-fixed-zone");
            _fixedZone.Add(BuildSetStatusLine());
            _fixedZone.Add(BuildSlotsRow());
            _fixedZone.Add(BuildPickupHint());

            var parent = _list.parent;
            if (parent != null) parent.Insert(parent.IndexOf(_list), _fixedZone);
            UIFonts.Apply(_fixedZone);
        }

        VisualElement BuildSetStatusLine()
        {
            SkillSetRow set = _session.SkillLoadout.GetActiveSet();
            var line = new Label(set != null
                ? $"套装生效：{SkillLoadoutSystem.DescribeSetBonus(set)}"
                : "三槽佩戴同套功法可激活套装加成");
            line.AddToClassList(set != null ? "skill-set-active" : "skill-set-hint");
            return line;
        }

        VisualElement BuildSlotsRow()
        {
            var slotsRow = new VisualElement();
            slotsRow.AddToClassList("skill-slots-row");

            for (int type = 1; type <= 3; type++)
            {
                slotsRow.Add(BuildSlot(type));
            }

            return slotsRow;
        }

        /// <summary>Pickup / drag banner: target slot, refund on replace, plus a cancel button.</summary>
        VisualElement BuildPickupHint()
        {
            var box = new VisualElement();
            box.AddToClassList("skill-replace-hint");

            var label = new Label();
            label.AddToClassList("skill-replace-hint-text");
            box.Add(label);

            var cancel = new Button { text = "取消" };
            cancel.AddToClassList("skill-replace-cancel");
            cancel.clicked += CancelHintMode;
            box.Add(cancel);

            _pickupHint = box;
            _pickupHintLabel = label;
            UpdateHint();
            return box;
        }

        /// <summary>
        /// Refresh the banner: an active drag takes priority, then the detail overlay's replace mode.
        /// Auto-exits when the held skill or the replace-mode slot disappears.
        /// </summary>
        void UpdateHint()
        {
            if (_pickupHint == null) return;

            var loadout = _session.SkillLoadout;

            if (_dragging)
            {
                if (!loadout.IsOwned(_dragSkillId))
                {
                    CancelDrag();
                }
                else
                {
                    string dragName = loadout.TryGetRow(_dragSkillId, out var dragged) ? dragged.name : _dragSkillId;
                    _pickupHint.style.display = DisplayStyle.Flex;
                    if (_pickupHintLabel != null)
                        _pickupHintLabel.text = _dragFromSlot == 0
                            ? $"拖动【{dragName}】到上方功法槽松手：穿戴 / 替换，松手空白取消"
                            : $"拖动【{SkillLoadoutSystem.SlotName(_dragFromSlot)} · {dragName}】到另一个功法槽松手交换，松手空白取消";
                    return;
                }
            }

            string occupantId = _replaceSlot != 0 ? loadout.GetEquipped(_replaceSlot) : string.Empty;
            bool active = !string.IsNullOrEmpty(occupantId);
            if (!active && _replaceSlot != 0)
            {
                _replaceSlot = 0;
                RefreshSlotHighlight();
            }

            _pickupHint.style.display = active ? DisplayStyle.Flex : DisplayStyle.None;
            if (!active || _pickupHintLabel == null) return;

            string occupantName = loadout.TryGetRow(occupantId, out var occupant) ? occupant.name : occupantId;
            string refund = string.Empty;
            if (occupant != null && _session.Upgrades.GetLevel(occupantId) > 0)
                refund = $"，换下返还 ◇{NumberFormatter.Format(loadout.GetRefundAmount(occupant), 0)}";
            _pickupHintLabel.text = $"已拾取【{SkillLoadoutSystem.SlotName(_replaceSlot)} · {occupantName}】{refund} · 点击下方功法替换，点空白取消";
        }

        /// <summary>The detail overlay's Replace button: close the overlay, enter replace mode, highlight inventory cells.</summary>
        void EnterReplaceMode(int slot)
        {
            if (string.IsNullOrEmpty(_session.SkillLoadout.GetEquipped(slot))) return;

            CancelDrag();
            _replaceSlot = slot;
            _detailRowId = null;
            RefreshDetail();
            UpdateHint();
            RefreshSlotHighlight();
        }

        /// <summary>Banner cancel: leave replace mode and drop any active drag.</summary>
        void CancelHintMode()
        {
            CancelDrag();
            _replaceSlot = 0;
            UpdateHint();
            RefreshSlotHighlight();
        }

        // ---------------- Long-press drag ----------------

        /// <summary>Long-press an inventory skill: drag it onto a slot to equip / replace.</summary>
        void BeginDragFromBag(SkillRow row, LongPressManipulator press, VisualElement source)
            => BeginDrag(row, 0, press, source);

        /// <summary>Long-press an occupied slot: drag that slot's skill onto another slot to swap.</summary>
        void BeginDragFromSlot(int slot, LongPressManipulator press, VisualElement source)
        {
            var loadout = _session.SkillLoadout;
            string id = loadout.GetEquipped(slot);
            if (string.IsNullOrEmpty(id) || !loadout.TryGetRow(id, out var row)) return;
            BeginDrag(row, slot, press, source);
        }

        void BeginDrag(SkillRow row, int fromSlot, LongPressManipulator press, VisualElement source)
        {
            CancelDrag();

            _dragging = true;
            _dragSkillId = row.id;
            _dragFromSlot = fromSlot;
            _dragPointerId = press != null ? press.LastPointerId : -1;
            _replaceSlot = 0;
            _detailRowId = null;
            RefreshDetail();

            // Capture on the panel root: the inventory lives inside a ScrollView whose touch-drag would
            // otherwise steal the pointer and stop the ghost from following the finger.
            if (_dragPointerId >= 0) _root.CapturePointer(_dragPointerId);

            _dragGhost = new VisualElement { pickingMode = PickingMode.Ignore };
            _dragGhost.AddToClassList("drag-ghost");
            var icon = new VisualElement();
            icon.AddToClassList("skill-icon");
            icon.AddToClassList("skill-icon-" + row.id);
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
            // 拖拽只由 PointerUp 结束：指针移出面板/触摸被系统接管时，取消事件不应中断正在进行的拖拽。
        }

        /// <summary>Drop at a panel position: hit a slot to equip / swap, otherwise cancel.</summary>
        void EndDrag(Vector2 position)
        {
            int targetSlot = HitSlot(position);
            string skillId = _dragSkillId;
            int fromSlot = _dragFromSlot;
            CancelDrag();

            if (targetSlot == 0 || targetSlot == fromSlot) return;

            var loadout = _session.SkillLoadout;
            bool changed = fromSlot == 0
                ? loadout.TryGetRow(skillId, out var row) && loadout.TryEquip(row, targetSlot)
                : loadout.TrySwapSlots(fromSlot, targetSlot);

            if (!changed) return;
            _detailRowId = null;
            Refresh();
        }

        void CancelDrag()
        {
            if (!_dragging) return;

            _dragging = false;
            _dragSkillId = null;
            _dragFromSlot = 0;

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
            return 0;
        }

        /// <summary>
        /// Highlight (cached by state; RebuildAll resets the cache): while dragging every slot is a drop target;
        /// in replace mode the target slot is picked and inventory cells become replace targets.
        /// </summary>
        void RefreshSlotHighlight()
        {
            string signature = $"{_dragging}|{_replaceSlot}";
            if (signature == _highlightSignature) return;
            _highlightSignature = signature;

            foreach (var pair in _slotViews)
            {
                if (pair.Value == null) continue;
                pair.Value.EnableInClassList("skill-slot-picked",
                    (_dragging && _dragFromSlot == pair.Key) || _replaceSlot == pair.Key);
                pair.Value.EnableInClassList("skill-slot-target", _dragging);
            }

            string occupantId = _replaceSlot != 0 ? _session.SkillLoadout.GetEquipped(_replaceSlot) : string.Empty;
            foreach (var pair in _bagCells)
            {
                bool replaceTarget = _replaceSlot != 0 && pair.Key != occupantId;
                foreach (Button cell in pair.Value)
                {
                    if (cell != null) cell.EnableInClassList("skill-bag-cell-replace", replaceTarget);
                }
            }
        }

        /// <summary>Slot click keeps its old meaning: open the detail of the equipped skill.</summary>
        void OnSlotClicked(int slot)
        {
            string equippedId = _session.SkillLoadout.GetEquipped(slot);
            if (string.IsNullOrEmpty(equippedId)) return;
            _detailRowId = equippedId;
            RefreshDetail();
        }

        /// <summary>Inventory click: finish replace mode when active, otherwise open the detail as before.</summary>
        void OnBagCellClicked(SkillRow row)
        {
            if (_replaceSlot != 0)
            {
                if (_session.SkillLoadout.TryEquip(row, _replaceSlot))
                {
                    CancelHintMode();
                    _detailRowId = null;
                    Refresh();
                }
                else
                {
                    CancelHintMode();
                }
                return;
            }

            _detailRowId = row.id;
            RefreshDetail();
        }

        VisualElement BuildSlot(int slotIndex)
        {
            var loadout = _session.SkillLoadout;
            string equippedId = loadout.GetEquipped(slotIndex);
            SkillRow row = null;
            bool hasSkill = !string.IsNullOrEmpty(equippedId) && loadout.TryGetRow(equippedId, out row);

            var slot = new VisualElement();
            slot.AddToClassList("skill-slot");

            var frame = new VisualElement();
            if (hasSkill)
            {
                frame.AddToClassList("skill-slot-frame");
                frame.AddToClassList("skill-quality-" + row.quality);
                var icon = new VisualElement();
                icon.AddToClassList("skill-icon");
                icon.AddToClassList("skill-icon-" + row.id);
                frame.Add(icon);
            }
            else
            {
                frame.AddToClassList("skill-slot-empty");
                var hint = new Label("空");
                hint.AddToClassList("skill-slot-empty-hint");
                frame.Add(hint);
            }

            // Click opens this slot's detail; long-press an occupied slot starts dragging it to another slot.
            // Clickable (not ClickEvent) keeps the existing :active press feedback.
            LongPressManipulator longPress = null;
            if (hasSkill)
            {
                longPress = new LongPressManipulator(() => BeginDragFromSlot(slotIndex, longPress, frame));
                frame.AddManipulator(longPress);
            }

            frame.AddManipulator(new Clickable(() =>
            {
                if (longPress != null && longPress.ConsumeClickSuppression()) return;
                OnSlotClicked(slotIndex);
            }));

            slot.Add(frame);
            _slotViews[slotIndex] = slot;

            var name = new Label(hasSkill ? row.name : SkillLoadoutSystem.SlotName(slotIndex));
            name.AddToClassList(hasSkill ? "skill-slot-name" : "skill-slot-name-empty");
            slot.Add(name);

            var level = new Label(hasSkill ? $"Lv.{_session.Upgrades.GetLevel(row.id)}/{row.maxLevel}" : "放入功法");
            level.AddToClassList("skill-slot-level");
            slot.Add(level);

            if (hasSkill)
            {
                var button = new Button();
                button.AddToClassList("skill-slot-upgrade");
                button.clicked += () =>
                {
                    bool ok = _session.Upgrades.TryUpgrade(row.id);
                    GameAudio.PlaySfx(ok ? SfxId.Upgrade : SfxId.ActionFail);
                    Refresh();
                };
                ApplyUpgradeButtonState(button, row.id);
                slot.Add(button);
                _slotButtons[slotIndex] = button;
                _slotLevelLabels[slotIndex] = level;
            }

            return slot;
        }

        // ---------------- Inventory grid (acquired skills only) ----------------

        void RebuildBag()
        {
            _list.Clear();

            var grid = new VisualElement();
            grid.AddToClassList("skill-bag-grid");

            foreach (var row in _session.Configs.Skills.Rows)
            {
                int copies = _session.SkillLoadout.GetCopies(row.id);
                if (copies <= 0) continue; // 未获得功法不占格（获取走其他模块）

                // 每本一个格子（正常叠加图片），不在单个格子里累计 ×N
                for (int i = 0; i < copies; i++) grid.Add(BuildBagCell(row, i == 0));
            }

            _list.Add(grid);
            UIFonts.Apply(grid);
        }

        VisualElement BuildBagCell(SkillRow row, bool firstCopy)
        {
            int state = _cellStates.TryGetValue(row.id, out int s) ? s : ComputeCellState(row);
            _cellStates[row.id] = state;

            var cell = new Button { name = "bag-" + row.id };
            cell.AddToClassList("skill-bag-cell");
            cell.AddToClassList("skill-quality-border-" + row.quality);

            var icon = new VisualElement();
            icon.AddToClassList("skill-icon");
            icon.AddToClassList("skill-icon-" + row.id);
            cell.Add(icon);

            // 底部显示功法名字：图标在上、名字在下；等级 / 佩戴角标作为绝对定位叠在图标两角，不占名字位置
            var name = new Label(row.name);
            name.AddToClassList("skill-bag-name");
            cell.Add(name);

            // 副本逐本展示，只在本功法第一本上标「装」，避免每个副本都挂角标
            if (state == StateEquipped && firstCopy)
            {
                var mark = new Label("装");
                mark.AddToClassList("skill-bag-equipped-mark");
                cell.Add(mark);
            }

            var level = new Label($"Lv.{_session.Upgrades.GetLevel(row.id)}");
            level.AddToClassList("skill-bag-level");
            cell.Add(level);
            if (!_cellLevelLabels.TryGetValue(row.id, out List<Label> levelLabels))
            {
                levelLabels = new List<Label>();
                _cellLevelLabels[row.id] = levelLabels;
            }
            levelLabels.Add(level);

            LongPressManipulator longPress = null;
            longPress = new LongPressManipulator(() => BeginDragFromBag(row, longPress, cell));
            cell.AddManipulator(longPress);
            cell.clicked += () =>
            {
                if (longPress.ConsumeClickSuppression()) return;
                OnBagCellClicked(row);
            };

            if (!_bagCells.TryGetValue(row.id, out List<Button> cells))
            {
                cells = new List<Button>();
                _bagCells[row.id] = cells;
            }
            cells.Add(cell);
            if (_replaceSlot != 0) RefreshSlotHighlight();
            return cell;
        }

        /// <summary>Light refresh of the level badge (no rebuild).</summary>
        void RefreshLevels()
        {
            foreach (var pair in _cellLevelLabels)
            {
                if (!_session.Configs.Skills.TryGet(pair.Key, out var row) || pair.Value == null) continue;
                string text = $"Lv.{_session.Upgrades.GetLevel(row.id)}";
                foreach (Label label in pair.Value)
                {
                    if (label != null) label.text = text;
                }
            }

            for (int slot = 1; slot <= SkillLoadoutSystem.SlotCount; slot++)
            {
                string equippedId = _session.SkillLoadout.GetEquipped(slot);
                if (string.IsNullOrEmpty(equippedId) || !_session.SkillLoadout.TryGetRow(equippedId, out var row)) continue;

                if (_slotLevelLabels.TryGetValue(slot, out var levelLabel) && levelLabel != null)
                    levelLabel.text = $"Lv.{_session.Upgrades.GetLevel(row.id)}/{row.maxLevel}";

                // 满级也必须在轻量刷新里同步：升满的那一刻只走 RefreshLevels，不重建按钮，
                // 若沿用旧的 !IsMaxLevel 条件跳过，按钮会停留在「升级 ◇X」且可点，直到重开面板才变「已满级」。
                if (_slotButtons.TryGetValue(slot, out var slotButton) && slotButton != null)
                    ApplyUpgradeButtonState(slotButton, row.id);
            }
        }

        /// <summary>升级按钮文案与可用态的统一入口，BuildSlot 与每帧轻量刷新共用，避免两处逻辑漂移。</summary>
        void ApplyUpgradeButtonState(Button button, string skillId)
        {
            if (_session.Upgrades.IsMaxLevel(skillId))
            {
                button.text = "已满级";
                button.SetEnabled(false);
            }
            else
            {
                button.text = $"升级 ◇{NumberFormatter.Format(_session.Upgrades.GetNextCost(skillId), 0)}";
                button.SetEnabled(_session.Upgrades.CanUpgrade(skillId));
            }
        }

        // ---------------- Detail overlay ----------------

        /// <summary>Overlay signature: rebuild only when level / equipped / equippable changes; per-frame rebuild would split press and release across instances.</summary>
        string _detailSignature;

        void RefreshDetail()
        {
            if (_detailRowId == null)
            {
                _detailOverlay?.RemoveFromHierarchy();
                _detailOverlay = null;
                _detailSignature = null;
                return;
            }

            if (!_session.Configs.Skills.TryGet(_detailRowId, out var row) || !_session.SkillLoadout.IsOwned(_detailRowId))
            {
                _detailRowId = null;
                _detailOverlay?.RemoveFromHierarchy();
                _detailOverlay = null;
                _detailSignature = null;
                return;
            }

            // Polled every frame: keep the existing overlay instance while the signature is unchanged;
            // removing and rebuilding each frame makes mouse down/up land on different instances, so Clickable never fires.
            string signature = $"{row.id}|{_session.Upgrades.GetLevel(row.id)}|{_session.SkillLoadout.GetCopies(row.id)}|{ComputeCellState(row)}|{_replaceSlot}";
            if (_detailOverlay != null && signature == _detailSignature) return;
            _detailSignature = signature;

            _detailOverlay?.RemoveFromHierarchy();
            _detailOverlay = null;

            if (!IsVisible) return;

            _detailOverlay = BuildDetailOverlay();
            // Mount inside the drawer overlay-panel: the wrapper is full-screen and would cover the top bar, pushing buttons behind the nav bar.
            var parent = _root.Q(className: "overlay-panel") ?? _root;
            parent.Add(_detailOverlay);
            UIFonts.Apply(_detailOverlay);
        }

        VisualElement BuildDetailOverlay()
        {
            var loadout = _session.SkillLoadout;
            var row = _session.Configs.Skills.Get(_detailRowId);
            int state = _cellStates.TryGetValue(row.id, out int s) ? s : ComputeCellState(row);
            int level = _session.Upgrades.GetLevel(row.id);

            var overlay = new VisualElement { name = "skill-detail" };
            overlay.AddToClassList("skill-detail");

            var head = new VisualElement();
            head.AddToClassList("skill-detail-head");
            var frame = new VisualElement();
            frame.AddToClassList("skill-slot-frame");
            frame.AddToClassList("skill-quality-" + row.quality);
            var icon = new VisualElement();
            icon.AddToClassList("skill-icon");
            icon.AddToClassList("skill-icon-" + row.id);
            frame.Add(icon);
            head.Add(frame);

            var titleBox = new VisualElement();
            titleBox.AddToClassList("skill-detail-titlebox");
            var title = new Label($"{row.name} · {SkillLoadoutSystem.QualityNames[row.quality]}");
            title.AddToClassList("skill-name");
            title.AddToClassList("skill-name-q" + row.quality);
            title.AddToClassList("skill-detail-title");
            int equippedSlot = loadout.GetEquippedSlot(row.id);
            int copies = loadout.GetCopies(row.id);
            string slotText = equippedSlot != 0 ? $" · {SkillLoadoutSystem.SlotName(equippedSlot)}" : " · 库中";
            string copiesText = copies > 1 ? $" · ×{copies} 本" : string.Empty;
            var subtitle = new Label($"Lv.{level}/{row.maxLevel}{copiesText}{slotText}"
                + (state == StateEquipped ? " · 装备中" : string.Empty));
            subtitle.AddToClassList("skill-detail-subtitle");
            titleBox.Add(title);
            titleBox.Add(subtitle);
            head.Add(titleBox);
            overlay.Add(head);

            // 正文改为滚动区：字号放大后套装说明易超出一屏，交给滚动而不是压住按钮行
            var bodyScroll = new ScrollView { mode = ScrollViewMode.Vertical };
            bodyScroll.horizontalScrollerVisibility = ScrollerVisibility.Hidden;
            bodyScroll.verticalScrollerVisibility = ScrollerVisibility.Auto;
            bodyScroll.AddToClassList("skill-detail-body");
            bodyScroll.AddToClassList("gold-scroll");
            VisualElement body = bodyScroll.contentContainer;

            string per = row.effectStatId == StatIds.CultivationCritChance
                ? $"+{row.effectValuePerLevel * 100:0.#}%"
                : $"+{row.effectValuePerLevel:0.##}";
            double perWithSet = row.effectValuePerLevel * (1.0 + loadout.GetActiveBonus(row.effectStatId));
            string perNow = row.effectStatId == StatIds.CultivationCritChance
                ? $"+{perWithSet * 100:0.#}%"
                : $"+{perWithSet:0.##}";
            var effectLine = new Label(
                $"加成：{StatIds.DisplayName(row.effectStatId)} 每级 {per}（成套时 {perNow}）\n" +
                $"当前 Lv.{level}：{StatIds.DisplayName(row.effectStatId)} {DescribeTotal(row, level)}");
            effectLine.AddToClassList("skill-detail-line");
            body.Add(effectLine);

            string setName = SetDisplayNames.TryGetValue(row.setId, out var sn) ? sn : row.setId;
            var setMates = new List<string>();
            int wornCount = 0;
            foreach (var mate in _session.Configs.Skills.Rows)
            {
                if (mate.setId != row.setId) continue;
                setMates.Add(mate.name);
                if (loadout.IsEquipped(mate.id)) wornCount++;
            }
            SkillSetRow setRow = loadout.GetSet(row.setId);
            var setLine = new Label(
                $"套装：{setName}（{string.Join("/", setMates)}）\n" +
                $"三件佩戴成套：{SkillLoadoutSystem.DescribeSetBonus(setRow)}（当前佩戴 {wornCount}/3，{(wornCount >= 3 ? "已激活" : "未激活")}）");
            setLine.AddToClassList("skill-detail-line");
            body.Add(setLine);

            var note = new Label(
                $"说明：三个功法槽不绑属性，任意功法可放任意槽位；替换时换下者等级清零，" +
                $"返还累计升级消耗的 {SkillLoadoutSystem.RefundRatio * 100:0}%（购买价不退）。" +
                "功法升级请使用槽位下方的升级按钮。");
            note.AddToClassList("skill-detail-note");
            body.Add(note);

            overlay.Add(bodyScroll);

            var actions = new VisualElement();
            actions.AddToClassList("skill-detail-actions");
            var actionButton = new Button();
            actionButton.AddToClassList("skill-action-button");
            BuildActionButton(actionButton, row, state);
            actions.Add(actionButton);

            var closeButton = new Button { text = "关闭" };
            closeButton.AddToClassList("skill-action-button");
            closeButton.clicked += () => { _detailRowId = null; RefreshDetail(); };
            actions.Add(closeButton);
            overlay.Add(actions);

            return overlay;
        }

        /// <summary>Total effect text at the current level (crit chance shown as a percentage, other stats as raw values).</summary>
        string DescribeTotal(SkillRow row, int level)
        {
            double value = row.effectValuePerLevel * level * (1.0 + _session.SkillLoadout.GetActiveBonus(row.effectStatId));
            return row.effectStatId == StatIds.CultivationCritChance
                ? $"+{value * 100:0.#}%"
                : $"+{value:0.##}";
        }

        /// <summary>
        /// Detail action buttons:
        /// - skill in a slot -> Replace enters replace mode (upgrades only via the external button below the slot);
        /// - in replace mode with a new skill selected -> Replace into slot X, showing the refund;
        /// - unequipped skill -> Equip when a slot is free, otherwise disabled with a hint.
        /// </summary>
        void BuildActionButton(Button button, SkillRow row, int state)
        {
            var loadout = _session.SkillLoadout;
            int equippedSlot = loadout.GetEquippedSlot(row.id);

            if (equippedSlot != 0)
            {
                button.text = $"替换（{SkillLoadoutSystem.SlotName(equippedSlot)}）";
                button.clicked += () => EnterReplaceMode(equippedSlot);
                return;
            }

            if (_replaceSlot != 0)
            {
                int targetSlot = _replaceSlot;
                string occupiedId = loadout.GetEquipped(targetSlot);
                string refundHint = string.Empty;
                if (loadout.TryGetRow(occupiedId, out var occupied) && _session.Upgrades.GetLevel(occupiedId) > 0)
                    refundHint = $"（返还 ◇{NumberFormatter.Format(loadout.GetRefundAmount(occupied), 0)}）";

                button.text = $"替换到{SkillLoadoutSystem.SlotName(targetSlot)}{refundHint}";
                button.clicked += () =>
                {
                    bool ok = loadout.TryEquip(row, targetSlot);
                    GameAudio.PlaySfx(ok ? SfxId.ArtifactEquip : SfxId.ActionFail);
                    if (!ok) return;
                    _replaceSlot = 0;
                    _detailRowId = null;
                    Refresh();
                };
                return;
            }

            if (loadout.HasEmptySlot())
            {
                button.text = "装备";
                button.clicked += () =>
                {
                    bool ok = loadout.TryEquip(row);
                    GameAudio.PlaySfx(ok ? SfxId.ArtifactEquip : SfxId.ActionFail);
                    if (!ok) return;
                    _detailRowId = null;
                    Refresh();
                };
                return;
            }

            button.text = "槽位已满";
            button.SetEnabled(false);
        }
    }
}
