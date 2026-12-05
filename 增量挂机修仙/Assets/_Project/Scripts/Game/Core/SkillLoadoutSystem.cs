using System;
using System.Collections.Generic;
using Game.Data;
using Game.Framework.Core;
using Game.Framework.Numbers;
using Game.Framework.Systems;

namespace Game.Core
{
    /// <summary>
    /// 功法槽位系统（功法 v2.1，2026-12-05 改版）：
    /// - 三槽通用、不绑定属性：任意功法可放入任意槽位，可自由组合（skillType 只做效果分类与展示）；
    /// - 获得：花 baseCost 拥有（0 级），升级另计；本体永久拥有（图鉴式），套装进度不回退；
    /// - 覆盖：不再限制品级，任意功法可互相替换；被换下者等级清零，返还其累计升级消耗的 80%
    ///   （等比求和，不含购买价——购买价是沉没成本，防止买进卖出循环套利）；
    /// - 套装：三槽佩戴同一 setId 的功法时，套内效果按品级百分比放大（凡 10% / 上 20% / 珍 30% / 仙 50%）。
    /// 状态全部落在 RunData（飞升清零），属性重算由 GameSession 订阅 Changed 后调 RebuildStats。
    /// </summary>
    public sealed class SkillLoadoutSystem
    {
        /// <summary>功法槽数量；三槽通用，不区分属性。</summary>
        public const int SlotCount = 3;

        /// <summary>覆盖换装时，被换下功法返还的累计升级消耗比例。</summary>
        public const double RefundRatio = 0.8;

        /// <summary>暴击概率读取封顶（GameStats 同步 clamp，防配置叠加超 100%）。</summary>
        public const double MaxCritChance = 0.75;

        /// <summary>套装效果按品级档位：索引 = quality（1 凡品 ~ 4 仙品），未佩戴成套时为 0。</summary>
        static readonly double[] SetBonusByQuality = { 0, 0.10, 0.20, 0.30, 0.50 };

        /// <summary>品级中文名，面板与描述共用。</summary>
        public static readonly string[] QualityNames = { string.Empty, "凡品", "上品", "珍品", "仙品" };

        /// <summary>槽位展示名（三槽通用，不再带属性名）。</summary>
        public static string SlotName(int slot) => $"功法槽 {slot}";

        readonly GameConfigs _configs;
        readonly UpgradeSystem _upgrades;
        readonly CurrencySystem _currencies;
        readonly RealmSystem _realms;
        readonly RunData _run;

        public SkillLoadoutSystem(GameConfigs configs, UpgradeSystem upgrades, CurrencySystem currencies, RealmSystem realms, RunData run)
        {
            _configs = configs ?? throw new ArgumentNullException(nameof(configs));
            _upgrades = upgrades ?? throw new ArgumentNullException(nameof(upgrades));
            _currencies = currencies ?? throw new ArgumentNullException(nameof(currencies));
            _realms = realms ?? throw new ArgumentNullException(nameof(realms));
            _run = run ?? throw new ArgumentNullException(nameof(run));
        }

        /// <summary>拥有/装备/覆盖后触发，GameSession 订阅它做 RebuildStats。</summary>
        public event Action Changed;

        // ---------------- 查询 ----------------

        public bool IsOwned(string skillId) => !string.IsNullOrEmpty(skillId) && _run.skillOwned.Contains(skillId);

        public bool IsEquipped(string skillId) => GetEquippedSlot(skillId) != 0;

        public static bool IsValidSlot(int slot) => slot >= 1 && slot <= SlotCount;

        /// <summary>指定槽位当前装备的功法 ID；空串表示空槽。</summary>
        public string GetEquipped(int slot)
        {
            switch (slot)
            {
                case 1: return _run.skillSlotAuto;
                case 2: return _run.skillSlotTap;
                case 3: return _run.skillSlotCrit;
                default: return string.Empty;
            }
        }

        void SetEquipped(int slot, string skillId)
        {
            switch (slot)
            {
                case 1: _run.skillSlotAuto = skillId; break;
                case 2: _run.skillSlotTap = skillId; break;
                case 3: _run.skillSlotCrit = skillId; break;
            }
        }

        /// <summary>该功法占用的槽位序号（1~3）；未装备返回 0。</summary>
        public int GetEquippedSlot(string skillId)
        {
            if (string.IsNullOrEmpty(skillId)) return 0;
            for (int slot = 1; slot <= SlotCount; slot++)
            {
                if (GetEquipped(slot) == skillId) return slot;
            }
            return 0;
        }

        /// <summary>首个空槽序号；三槽已满返回 0。</summary>
        public int GetFirstEmptySlot()
        {
            for (int slot = 1; slot <= SlotCount; slot++)
            {
                if (string.IsNullOrEmpty(GetEquipped(slot))) return slot;
            }
            return 0;
        }

        public bool HasEmptySlot() => GetFirstEmptySlot() != 0;

        /// <summary>当前装备中的功法 ID（非空槽），GameStats.Rebuild 只给这些功法注册效果。</summary>
        public List<string> GetEquippedIds()
        {
            var ids = new List<string>(SlotCount);
            for (int slot = 1; slot <= SlotCount; slot++)
            {
                string id = GetEquipped(slot);
                if (!string.IsNullOrEmpty(id)) ids.Add(id);
            }
            return ids;
        }

        public bool TryGetRow(string skillId, out SkillRow row) => _configs.Skills.TryGet(skillId, out row);

        /// <summary>境界是否解锁该功法（空 unlockRealm = 开局可用）。</summary>
        public bool IsRealmUnlocked(SkillRow row)
        {
            if (string.IsNullOrEmpty(row.unlockRealm)) return true;
            return _configs.Realms.TryGet(row.unlockRealm, out var realm) && _realms.Order >= realm.order;
        }

        // ---------------- 获得 / 装备 / 覆盖 ----------------

        public bool CanAcquire(SkillRow row)
        {
            if (row == null || IsOwned(row.id) || !IsRealmUnlocked(row)) return false;
            return _currencies.CanAfford(CurrencyIds.SpiritStone, new BigNumber(row.baseCost));
        }

        /// <summary>购买功法：花 baseCost 获得 0 级本体；有空槽时自动装备到首个空槽（槽位通用）。</summary>
        public bool TryAcquire(SkillRow row)
        {
            if (row == null || IsOwned(row.id) || !IsRealmUnlocked(row)) return false;
            if (!_currencies.TrySpend(CurrencyIds.SpiritStone, new BigNumber(row.baseCost))) return false;

            _run.skillOwned.Add(row.id);
            _upgrades.SetLevel(row.id, 0);

            int slot = GetFirstEmptySlot();
            if (slot != 0) SetEquipped(slot, row.id);

            Changed?.Invoke();
            return true;
        }

        /// <summary>
        /// 直接授予功法本体（奇遇 / 任务奖励用，不消耗灵石）：
        /// 加入已拥有、等级 0；有空槽时自动装备到首个空槽。已拥有或 ID 非法返回 false。
        /// </summary>
        public bool GrantOwned(string skillId)
        {
            if (string.IsNullOrEmpty(skillId) || IsOwned(skillId)) return false;
            if (!_configs.Skills.TryGet(skillId, out SkillRow row)) return false;

            _run.skillOwned.Add(skillId);
            _upgrades.SetLevel(skillId, 0);

            int slot = GetFirstEmptySlot();
            if (slot != 0) SetEquipped(slot, row.id);

            Changed?.Invoke();
            return true;
        }

        /// <summary>功法可否直接装备：已拥有，且当前未装备（槽位通用，不限制品级/类型）。</summary>
        public bool CanEquip(SkillRow row) => row != null && IsOwned(row.id) && !IsEquipped(row.id);

        /// <summary>功法能否放进指定槽位：任意品级可替换，仅排除未拥有、非法槽位与同一槽同一功法。</summary>
        public bool CanEquipInto(SkillRow row, int slot)
            => row != null && IsOwned(row.id) && IsValidSlot(slot) && GetEquipped(slot) != row.id;

        /// <summary>装备到首个空槽；三槽已满返回 false（替换走 TryEquip(row, slot)）。</summary>
        public bool TryEquip(SkillRow row)
        {
            if (!CanEquip(row)) return false;
            int slot = GetFirstEmptySlot();
            return slot != 0 && TryEquip(row, slot);
        }

        /// <summary>
        /// 装备到指定槽位：任意品级可互相替换（2026-12-05 放开品级限制）。
        /// 目标槽已有其他功法时，换下者等级清零并返还 80% 累计升级消耗；
        /// 若该功法已在别的槽位，先从原槽移出（移动不折现、不清零）。
        /// </summary>
        public bool TryEquip(SkillRow row, int slot)
        {
            if (!CanEquipInto(row, slot)) return false;

            int existingSlot = GetEquippedSlot(row.id);
            if (existingSlot != 0) SetEquipped(existingSlot, string.Empty);

            RefundAndResetOccupant(slot, row.id);
            SetEquipped(slot, row.id);
            Changed?.Invoke();
            return true;
        }

        /// <summary>覆盖时把槽中原功法换下：等级清零并返还 80% 累计升级消耗（本体保留）。</summary>
        void RefundAndResetOccupant(int slot, string incomingId)
        {
            string replacedId = GetEquipped(slot);
            if (string.IsNullOrEmpty(replacedId) || replacedId == incomingId) return;
            if (!_configs.Skills.TryGet(replacedId, out var replaced)) return;
            if (_upgrades.GetLevel(replacedId) <= 0) return;

            _currencies.Add(CurrencyIds.SpiritStone, GetRefundAmount(replaced));
            _upgrades.SetLevel(replacedId, 0);
        }

        /// <summary>功法累计升级消耗（等比求和 Σ baseCost×growth^k，k=0..lv-1；与 UpgradeSystem.GetCost 口径一致）。</summary>
        public BigNumber GetCumulativeUpgradeCost(SkillRow row)
        {
            if (row == null) return BigNumber.Zero;
            int level = _upgrades.GetLevel(row.id);
            if (level <= 0) return BigNumber.Zero;

            double sum = 0;
            for (int k = 0; k < level; k++) sum += row.baseCost * Math.Pow(row.costGrowth, k);
            return new BigNumber(sum);
        }

        /// <summary>覆盖换下该功法可返还的灵石（累计升级消耗 × 80%）。</summary>
        public BigNumber GetRefundAmount(SkillRow row) => GetCumulativeUpgradeCost(row) * RefundRatio;

        /// <summary>
        /// 卖出功法（坊市背包，2026-12-04）：自动下槽（槽位清空）、移除拥有、等级清零；
        /// 返还 = 累计升级消耗 × 80%（与覆盖换装同口径）。购买价是沉没成本不返还，
        /// 沿用功法 v2 防套利硬规则（买进卖出必亏 baseCost）。
        /// </summary>
        public bool TrySell(string skillId)
        {
            if (string.IsNullOrEmpty(skillId) || !IsOwned(skillId)) return false;
            if (!_configs.Skills.TryGet(skillId, out SkillRow row)) return false;

            // 装备中先下槽：所在槽位清空（卖掉后该槽空着，玩家再去功法阁装备）
            for (int slot = 1; slot <= SlotCount; slot++)
            {
                if (GetEquipped(slot) == skillId) SetEquipped(slot, string.Empty);
            }

            BigNumber refund = GetRefundAmount(row);
            if (!refund.IsZero) _currencies.Add(CurrencyIds.SpiritStone, refund);

            _run.skillOwned.Remove(skillId);
            _upgrades.SetLevel(skillId, 0);
            Changed?.Invoke();
            return true;
        }

        // ---------------- 套装 ----------------

        /// <summary>三槽佩戴同一 setId 时返回该 setId，否则 null。</summary>
        public string GetActiveSetId()
        {
            if (string.IsNullOrEmpty(_run.skillSlotAuto) || string.IsNullOrEmpty(_run.skillSlotTap) || string.IsNullOrEmpty(_run.skillSlotCrit))
                return null;

            bool same =
                _configs.Skills.TryGet(_run.skillSlotAuto, out var a) &&
                _configs.Skills.TryGet(_run.skillSlotTap, out var b) &&
                _configs.Skills.TryGet(_run.skillSlotCrit, out var c) &&
                a.setId == b.setId && b.setId == c.setId;
            return same ? a.setId : null;
        }

        /// <summary>当前生效的套装效果系数（0 = 未成套）。</summary>
        public double GetActiveSetBonus()
        {
            string setId = GetActiveSetId();
            if (setId == null) return 0;
            return _configs.Skills.TryGet(_run.skillSlotAuto, out var row) && row.quality >= 1 && row.quality < SetBonusByQuality.Length
                ? SetBonusByQuality[row.quality]
                : 0;
        }

        /// <summary>指定品级套装的成套加成系数（面板展示套装关联用，0 表示无效品级）。</summary>
        public static double GetSetBonusForQuality(int quality)
            => quality >= 1 && quality < SetBonusByQuality.Length ? SetBonusByQuality[quality] : 0;

        // ---------------- 存档迁移 / 飞升 ----------------

        /// <summary>旧档迁移：把 v1 三功法（无限升级 50 级）映射到 v2 对应功法（等级 clamp 到新上限）并自动装备。</summary>
        public void MigrateLegacySave()
        {
            string[] legacyIds = { "skill_dayan", "skill_tuna", "skill_leiting" };
            string[] mappedIds = { "skill_tuna_auto", "skill_tuna_tap", "skill_tuna_crit" };

            for (int i = 0; i < legacyIds.Length; i++)
            {
                if (IsOwned(mappedIds[i])) continue;

                // 旧功法 id 已不在新表，ApplySave 的未知 id 过滤会先丢掉它们的等级，
                // 所以这里必须从存档原始条目读等级（_upgrades 里查不到 legacy id）。
                int legacyLevel = 0;
                if (_run.upgrades != null)
                {
                    foreach (var entry in _run.upgrades)
                    {
                        if (entry != null && entry.id == legacyIds[i])
                        {
                            legacyLevel = entry.level;
                            break;
                        }
                    }
                }
                if (legacyLevel <= 0) continue;

                if (!_configs.Skills.TryGet(mappedIds[i], out var row)) continue;

                _run.skillOwned.Add(row.id);
                _upgrades.SetLevel(row.id, Math.Min(legacyLevel, row.maxLevel));
                SetEquipped(i + 1, row.id); // v1 三功法按自动/点击/暴击顺序固定进 1~3 槽
                Changed?.Invoke();
            }
        }

        /// <summary>飞升重置：功法本体、等级（由 Ascend 统一清零）、槽位全部清空。</summary>
        public void ResetForAscension()
        {
            _run.skillOwned.Clear();
            for (int slot = 1; slot <= SlotCount; slot++) SetEquipped(slot, string.Empty);
        }
    }
}
