using System;
using System.Collections.Generic;
using Game.Data;
using Game.Framework.Config;

namespace Game.Core
{
    /// <summary>
    /// 法宝词条生成器（T3）。掉落/获取法宝实例时按品级随机生成词条（设计 §2.1/§3）：
    /// 词条数在 [保底下限, 槽位数] 内随机；同一件法宝内 statId 不重复（融合「同词条不叠加」的前提）；
    /// 档位按 ArtifactAffixTier.csv 的 weight 加权随机（数值进表，不硬编码）。
    /// </summary>
    public static class ArtifactAffixGenerator
    {
        /// <summary>词条属性池：法宝可用的 7 种主属性（设计 §2.2，GameIds.StatIds 全齐）。</summary>
        public static readonly string[] AffixStatIds =
        {
            StatIds.CultivationPerSec,
            StatIds.CultivationPerTap,
            StatIds.CultivationCritMultiplier,
            StatIds.SpiritStonePerSec,
            StatIds.SpiritStonePerTap,
            StatIds.SpiritStoneCritMultiplier,
            StatIds.CombatPower
        };

        /// <summary>品级 → 词条槽位数（设计 §2.1：凡 1 / 上 1 / 珍 2 / 仙 3；结构规则，非调参数值）。</summary>
        public static int SlotCount(int qualityTier)
        {
            switch (qualityTier)
            {
                case 3: return 2;
                case 4: return 3;
                default: return 1;
            }
        }

        /// <summary>品级 → 词条保底下限（设计 §2.1：凡 0~1 / 上 1 / 珍 1~2 / 仙 2~3）。</summary>
        public static int GuaranteeMin(int qualityTier)
        {
            switch (qualityTier)
            {
                case 2:
                case 3: return 1;
                case 4: return 2;
                default: return 0;
            }
        }

        /// <summary>为一件 qualityTier 品级的法宝生成随机词条（只生成词条；主属性是模板身份，不在这里随机）。</summary>
        public static List<ArtifactAffixSave> Generate(int qualityTier, ConfigTable<AffixTierRow> tiers, Random rng)
        {
            if (tiers == null) throw new ArgumentNullException(nameof(tiers));
            if (rng == null) throw new ArgumentNullException(nameof(rng));

            int slots = SlotCount(qualityTier);
            int min = Math.Min(GuaranteeMin(qualityTier), slots);
            int count = min + rng.Next(slots - min + 1);

            // 属性池抽样不放回，保证同一件法宝内 statId 不重复
            var pool = new List<string>(AffixStatIds);
            var affixes = new List<ArtifactAffixSave>(count);
            for (int i = 0; i < count; i++)
            {
                int pick = rng.Next(pool.Count);
                affixes.Add(new ArtifactAffixSave { statId = pool[pick], tier = RollTier(tiers, rng) });
                pool.RemoveAt(pick);
            }

            return affixes;
        }

        /// <summary>Func&lt;double&gt; 版 Generate（[0,1) 随机源）：供持有自定义随机源的系统（坊市/秘境）复用同一加权逻辑。</summary>
        public static List<ArtifactAffixSave> Generate(int qualityTier, ConfigTable<AffixTierRow> tiers, Func<double> nextDouble)
        {
            if (tiers == null) throw new ArgumentNullException(nameof(tiers));
            if (nextDouble == null) throw new ArgumentNullException(nameof(nextDouble));

            int slots = SlotCount(qualityTier);
            int min = Math.Min(GuaranteeMin(qualityTier), slots);
            int count = min + RollInt(nextDouble, slots - min + 1);

            var pool = new List<string>(AffixStatIds);
            var affixes = new List<ArtifactAffixSave>(count);
            for (int i = 0; i < count; i++)
            {
                int pick = RollInt(nextDouble, pool.Count);
                affixes.Add(new ArtifactAffixSave { statId = pool[pick], tier = RollTier(tiers, nextDouble) });
                pool.RemoveAt(pick);
            }

            return affixes;
        }

        /// <summary>Func&lt;double&gt; 版 RollTier。</summary>
        public static int RollTier(ConfigTable<AffixTierRow> tiers, Func<double> nextDouble)
        {
            if (tiers == null) throw new ArgumentNullException(nameof(tiers));
            int total = TotalWeight(tiers);
            if (total <= 0) return LowestTier(tiers);
            return ResolveTierByRoll(RollInt(nextDouble, total), tiers);
        }

        /// <summary>[0,1) 随机源 → [0, span) 整数（封顶防御浮点误差）。</summary>
        static int RollInt(Func<double> nextDouble, int span)
        {
            int roll = (int)(nextDouble() * span);
            return roll >= span ? span - 1 : roll;
        }

        /// <summary>按档位表 weight 加权随机一个档位（1 普通 / 2 优秀 / 3 完美）。</summary>
        public static int RollTier(ConfigTable<AffixTierRow> tiers, Random rng)
        {
            if (tiers == null) throw new ArgumentNullException(nameof(tiers));
            if (rng == null) throw new ArgumentNullException(nameof(rng));

            int total = TotalWeight(tiers);
            if (total <= 0) return LowestTier(tiers);
            return ResolveTierByRoll(rng.Next(total), tiers);
        }

        /// <summary>
        /// 整数加权映射：roll ∈ [0, 总权重)，按档位升序累计权重划界。
        /// 用整数而非 NextDouble 乘总权重，档位边界判定零浮点误差（70/25/5 → 界在 70/95）。
        /// </summary>
        public static int ResolveTierByRoll(int roll, ConfigTable<AffixTierRow> tiers)
        {
            if (tiers == null) throw new ArgumentNullException(nameof(tiers));

            var rows = SortedByTier(tiers);
            int acc = 0;
            for (int i = 0; i < rows.Count; i++)
            {
                acc += rows[i].weight;
                if (roll < acc) return rows[i].tier;
            }

            return rows[rows.Count - 1].tier;
        }

        static List<AffixTierRow> SortedByTier(ConfigTable<AffixTierRow> tiers)
        {
            var rows = new List<AffixTierRow>(tiers.Rows);
            rows.Sort((a, b) => a.tier.CompareTo(b.tier));
            return rows;
        }

        static int TotalWeight(ConfigTable<AffixTierRow> tiers)
        {
            int total = 0;
            foreach (var row in tiers.Rows) total += row.weight;
            return total;
        }

        static int LowestTier(ConfigTable<AffixTierRow> tiers)
        {
            var rows = SortedByTier(tiers);
            return rows.Count > 0 ? rows[0].tier : 1;
        }
    }
}
