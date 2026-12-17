using System;
using System.Collections.Generic;
using Game.Data;
using Game.Framework.Config;
using Game.Framework.Numbers;
using Game.Framework.Stats;
using Game.Framework.Systems;

namespace Game.Core
{
    /// <summary>
    /// 玩家属性集合的装配器：把「境界基础值 + 各系统等级」翻译成 Stat 修饰器。
    ///
    /// 这里是整个数值体系的唯一入口：
    /// 新增系统（法宝、天赋、丹药）只需要在 Rebuild 里多加一段注册，UI 和结算不用改。
    /// </summary>
    public sealed class GameStats
    {
        readonly StatCollection _stats = new StatCollection();

        public StatCollection All => _stats;

        public BigNumber CultivationPerSec => _stats[StatIds.CultivationPerSec].Value;

        public BigNumber SpiritStonePerSec => _stats[StatIds.SpiritStonePerSec].Value;

        public BigNumber CombatPower => _stats[StatIds.CombatPower].Value;

        /// <summary>单次打坐的修为加值（净加成，0.3 = 每次 +0.3 修为；点击功法每级加成）。</summary>
        public double CultivationPerTap => _stats[StatIds.CultivationPerTap].Value.ToDouble() - 1.0;

        /// <summary>单次打坐的修为加值（含基础 1 点；无功法时点击 = 1 修为/次）。</summary>
        public BigNumber CultivationPerTapTotal => _stats[StatIds.CultivationPerTap].Value;

        /// <summary>打坐暴击的额外倍率（最终倍率 = 2 + 该值）。</summary>
        public double CultivationCritMultiplier => _stats[StatIds.CultivationCritMultiplier].Value.ToDouble() - 1.0;

        /// <summary>打坐暴击触发概率（功法·暴击产出，封顶 75%；每次点击独立判定，无 10 次保底）。</summary>
        public double CultivationCritChance => Math.Min(
            SkillLoadoutSystem.MaxCritChance,
            _stats[StatIds.CultivationCritChance].Value.ToDouble() - 1.0);

        /// <summary>单次挖矿的灵石加值。</summary>
        public double SpiritStonePerTap => _stats[StatIds.SpiritStonePerTap].Value.ToDouble() - 1.0;

        /// <summary>挖矿暴击的额外倍率（最终倍率 = 2 + 该值）。</summary>
        public double SpiritStoneCritMultiplier => _stats[StatIds.SpiritStoneCritMultiplier].Value.ToDouble() - 1.0;

        /// <summary>挖矿暴击触发概率（法宝·灵石暴击，封顶 75%；每次点击独立判定）。</summary>
        public double SpiritStoneCritChance => Math.Min(
            SkillLoadoutSystem.MaxCritChance,
            _stats[StatIds.SpiritStoneCritChance].Value.ToDouble() - 1.0);

        /// <summary>
        /// 全量重算：清空所有修饰器，按当前境界、所有升级等级、以及天赋等级重新注册。
        /// 升级/飞升后直接调它（几十个修饰器，重算开销远小于维护增量更新的复杂度）。
        /// </summary>
        /// <summary>战力换算系数兜底值：配置表未填 combatPowerPerCultivation（老 JSON 反序列化为 0）时用它。</summary>
        const double CombatPowerPerCultivationFallback = 100.0;

        public void Rebuild(
            GameConfigs configs,
            string realmId,
            UpgradeSystem upgrades,
            UpgradeSystem talents = null,
            ICollection<string> collectedArtifacts = null,
            double caveSpiritStonePercent = 0,
            IReadOnlyList<CodexRow> ascensionCodex = null,
            ICollection<string> equippedSkills = null,
            SkillSetRow activeSet = null,
            IReadOnlyList<ArtifactInstanceSave> equippedArtifacts = null)
        {
            if (configs == null) throw new ArgumentNullException(nameof(configs));

            _stats.ClearAllModifiers();

            RealmRow realm = configs.Realms.Get(realmId);

            // 境界表决定成长曲线，startCultivationPerSec 只做整体缩放（曾因从未被读取而成为死配置）。
            // GetOrCreate 只在首次创建时用传入的基础值，境界变化重算时必须显式改 BaseValue，
            // 否则突破后产出一辈子停在开局境界（曾导致模拟器在高境界卡死）。
            double rateMultiplier = configs.Settings.startCultivationPerSec > 0
                ? configs.Settings.startCultivationPerSec
                : 1.0;
            _stats.GetOrCreate(StatIds.CultivationPerSec).BaseValue =
                new BigNumber(realm.baseCultivationPerSec * rateMultiplier);
            _stats.GetOrCreate(StatIds.SpiritStonePerSec).BaseValue = new BigNumber(configs.Settings.startSpiritStonePerSec);
            // 战力基值不在开头设置：它取决于「实际修为秒产」，必须在所有秒产修饰器注册完后统一赋值
            // （见 SetCombatPowerFromCultivation——战力接经济线是 M1 数值止血的核心改动）

            // 点击/暴击属性是"加成值"容器：基础值设 1，读取时减 1 得到净加成。
            // 这样配置表里仍可统一用 effectKind=2（百分比）或 1（加值），不会被 0 基础值乘没。
            _stats.GetOrCreate(StatIds.CultivationPerTap).BaseValue = BigNumber.One;
            _stats.GetOrCreate(StatIds.CultivationCritMultiplier).BaseValue = BigNumber.One;
            _stats.GetOrCreate(StatIds.CultivationCritChance).BaseValue = BigNumber.One;
            _stats.GetOrCreate(StatIds.SpiritStonePerTap).BaseValue = BigNumber.One;
            _stats.GetOrCreate(StatIds.SpiritStoneCritMultiplier).BaseValue = BigNumber.One;
            _stats.GetOrCreate(StatIds.SpiritStoneCritChance).BaseValue = BigNumber.One;

            if (upgrades == null)
            {
                SetCombatPowerFromCultivation(configs);
                return;
            }

            // 功法 v2：只有装备在槽上的功法生效；三槽成套时按套装行配置的百分比放大对应成长线。
            // equippedSkills == null 视为全生效（旧口径，供模拟器等未接槽位的调用方）。
            foreach (var row in configs.Skills.Rows)
            {
                if (equippedSkills != null && !equippedSkills.Contains(row.id)) continue;

                int level = upgrades.GetLevel(row.id);
                if (level <= 0) continue;

                double value = row.effectValuePerLevel * level;
                double setBonus = GetSetBonus(activeSet, row.effectStatId);
                if (setBonus > 0) value *= 1.0 + setBonus;

                var stat = _stats.GetOrCreate(row.effectStatId);
                stat.AddModifier(MakeModifier(row.effectKind, value, "skill:" + row.id));
            }

            foreach (var row in configs.Buildings.Rows)
            {
                int level = upgrades.GetLevel(row.id);
                if (level <= 0) continue;

                var stat = _stats.GetOrCreate(row.statId);
                stat.AddModifier(MakeModifier(row.effectKind, row.valuePerLevel * level, "building:" + row.id));
            }

            // 法宝注入（T4）：仅上阵 3 位（uid → 实例，meta 层）。主属性按品级查表数值，词条按档位表数值。
            // 语义（设计 §3）：产出/点击类=加成区百分比；暴击倍率类=净加成（Add）；
            // 战力主属性=乘法区（Multiply ×(1+p%)）；战力词条=战力加成区（AddPercent）。
            if (equippedArtifacts != null && equippedArtifacts.Count > 0)
            {
                foreach (ArtifactInstanceSave inst in equippedArtifacts)
                {
                    if (inst == null || string.IsNullOrEmpty(inst.id)) continue;
                    if (!configs.Artifacts.TryGet(inst.id, out ArtifactRow row)) continue;

                    string src = "artifact:" + inst.uid;
                    InjectArtifactStat(row.mainStatId, row.mainPercent, row.mainCritChance, src + ":main", true);

                    if (inst.affixes == null) continue;
                    foreach (ArtifactAffixSave affix in inst.affixes)
                    {
                        if (affix == null || string.IsNullOrEmpty(affix.statId)) continue;
                        AffixTierRow tierRow = FindAffixTier(configs.ArtifactAffixTiers, affix.tier);
                        if (tierRow == null) continue;
                        InjectArtifactStat(affix.statId, tierRow.percentBonus, tierRow.critChancePercent,
                            src + ":affix:" + affix.statId, false);
                    }
                }
            }

            // 天赋是飞升后的永久加成，来源 ID 前缀单独标记，方便调试时区分本轮/永久
            if (talents != null)
            {
                foreach (var row in configs.Talents.Rows)
                {
                    int level = talents.GetLevel(row.id);
                    if (level <= 0) continue;

                    double value = row.effectValuePerLevel * level;
                    var stat = _stats.GetOrCreate(row.effectStatId);
                    stat.AddModifier(MakeModifier(row.effectKind, value, "talent:" + row.id));

                    // 产出类天赋（修为/灵石产出）同时作用于点击容器：
                    // 点击结算只读 PerTap（修为）与 PerSec + PerTap（灵石），只加成 PerSec 时点击吃不到。
                    if (!string.IsNullOrEmpty(row.tapEffectStatId) && row.tapEffectStatId != row.effectStatId)
                    {
                        _stats.GetOrCreate(row.tapEffectStatId)
                            .AddModifier(MakeModifier(row.effectKind, value, "talent:" + row.id + ":tap"));
                    }
                }
            }

            // 修炼图鉴：飞升台用天赋点买断的永久加成（每件一条，无等级概念）
            if (ascensionCodex != null)
            {
                foreach (var row in ascensionCodex)
                {
                    if (row == null) continue;

                    var stat = _stats.GetOrCreate(row.effectStatId);
                    stat.AddModifier(MakeModifier(row.effectKind, row.effectValue, "ascension_codex:" + row.id));
                }
            }

            // 收集%战力注入已废弃（T1）：combatPowerPercent 列删除，收集加成统一由 T4 按 mainStatId 实现。
            // collectedArtifacts 参数保留（T4 上阵/收集语义复用）。
            // 洞府扩建是灵石产出侧投资（2026-12-05 修正：此前误挂在修为秒产上）：
            // 只提升挂机/挖矿的灵石产出，不进战力基值（战力只由修为秒产推导）。
            if (caveSpiritStonePercent > 0)
                _stats.GetOrCreate(StatIds.SpiritStonePerSec)
                    .AddModifier(StatModifier.AddPercent(caveSpiritStonePercent, "cave:spirit_stone"));

            SetCombatPowerFromCultivation(configs);
        }

        /// <summary>套装只放大对应成长线：自动/点击/暴击各取套装行的独立百分比。</summary>
        static double GetSetBonus(SkillSetRow set, string statId)
        {
            if (set == null) return 0;
            switch (statId)
            {
                case StatIds.CultivationPerSec: return set.autoBonus;
                case StatIds.CultivationPerTap: return set.tapBonus;
                case StatIds.CultivationCritChance: return set.critBonus;
                default: return 0;
            }
        }

        /// <summary>
        /// 战力基值 = 实际修为秒产 × combatPowerPerCultivation。
        ///
        /// 战力接在经济线上（M1 数值止血）：功法/天赋/丹药对秒产的投资会直接转化为战力，
        /// 战斗不再是「境界到了就必胜」；塔里程碑、掉落法宝、战意天赋等战斗系修饰器继续在基值之上叠加。
        /// 必须在全部秒产修饰器注册完成后、从每个 Rebuild 出口调用，否则会拿到旧值。
        /// </summary>
        void SetCombatPowerFromCultivation(GameConfigs configs)
        {
            double ratio = configs.Settings.combatPowerPerCultivation;
            if (ratio <= 0) ratio = CombatPowerPerCultivationFallback;

            BigNumber cps = _stats.GetOrCreate(StatIds.CultivationPerSec).Value;
            _stats.GetOrCreate(StatIds.CombatPower).BaseValue = cps * new BigNumber(ratio);
        }

        /// <summary>法宝单条属性注入：按 statId 语义选修饰器区（设计 §3）。
        /// 产出/点击类容器（base 1）走加成区百分比；点击暴击概率类容器走净加成（百分点 / 100）；
        /// 战力主属性走乘法区（不被百分比区稀释），战力词条走战力加成区。</summary>
        void InjectArtifactStat(string statId, double percentPoints, double critChancePoints, string source, bool isMain)
        {
            var stat = _stats.GetOrCreate(statId);
            switch (statId)
            {
                case StatIds.CultivationCritChance:
                case StatIds.SpiritStoneCritChance:
                    stat.AddModifier(StatModifier.Add(critChancePoints / 100.0, source));
                    break;
                // 旧档词条兜底：加载时已把倍率词条迁移成概率词条，这里只防未迁移路径
                case StatIds.CultivationCritMultiplier:
                case StatIds.SpiritStoneCritMultiplier:
                    stat.AddModifier(StatModifier.Add(critChancePoints, source));
                    break;
                case StatIds.CombatPower:
                    if (isMain) stat.AddModifier(StatModifier.Multiply(1.0 + percentPoints / 100.0, source));
                    else stat.AddModifier(StatModifier.AddPercent(percentPoints / 100.0, source));
                    break;
                default:
                    stat.AddModifier(StatModifier.AddPercent(percentPoints / 100.0, source));
                    break;
            }
        }

        static AffixTierRow FindAffixTier(ConfigTable<AffixTierRow> tiers, int tier)
        {
            if (tiers == null) return null;
            foreach (AffixTierRow row in tiers.Rows)
            {
                if (row != null && row.tier == tier) return row;
            }
            return null;
        }

        /// <summary>配置表里的 effectKind 数字 → 修饰器类型。1加值 2百分比 3乘法 4最终乘法。</summary>
        static StatModifier MakeModifier(int effectKind, double value, string source)
        {
            switch (effectKind)
            {
                case 1: return StatModifier.Add(value, source);
                case 2: return StatModifier.AddPercent(value, source);
                case 3: return StatModifier.Multiply(value, source);
                case 4: return StatModifier.FinalMultiply(value, source);
                default:
                    throw new InvalidOperationException($"未知的加成类型 {effectKind}（来源 {source}）");
            }
        }
    }
}
