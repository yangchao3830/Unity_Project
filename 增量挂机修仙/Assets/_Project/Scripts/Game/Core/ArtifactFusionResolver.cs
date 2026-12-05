using System;
using System.Collections.Generic;
using Game.Data;
using Game.Framework.Config;

namespace Game.Core
{
    /// <summary>一次融合中单条词条的处置方式（设计 §4.2）。</summary>
    public enum ArtifactFuseKind
    {
        /// <summary>进空槽。</summary>
        New = 0,
        /// <summary>同属性档位更高，覆盖升档（只升不降）。</summary>
        Upgrade = 1,
        /// <summary>槽满时替换玩家指定的主法宝词条（允许降档）。</summary>
        Swap = 2,
        /// <summary>不可附生：同属性且档位不高于主法宝。</summary>
        BlockedSameStat = 3,
        /// <summary>不可附生：没有空槽 / 槽位不足 / 未选中换属性。</summary>
        BlockedNoSlot = 4
    }

    /// <summary>一条待判定的附生 / 一条被拦截的词条（预览与执行共用）。</summary>
    public sealed class ArtifactFuseRoll
    {
        public string statId;
        public int tier;
        public ArtifactFuseKind kind;

        /// <summary>附生率（百分点，已叠加幸运值并封顶 100）；被拦截时为 0。</summary>
        public int ratePercent;

        /// <summary>Upgrade/Swap 的目标词条在 main.affixes 中的下标；其余为 -1。</summary>
        public int targetIndex = -1;

        /// <summary>Upgrade/Swap 目标词条当前的属性（用于结果文案）。</summary>
        public string targetStatId;

        /// <summary>执行后回填：本次判定是否成功。</summary>
        public bool success;
    }

    /// <summary>一次融合的完整判定计划（设计 §4.7：预览与执行共用同一份判定，避免数值漂移）。</summary>
    public sealed class ArtifactFusePlan
    {
        /// <summary>本次要判定的词条（New / Upgrade / 已配对的 Swap）。</summary>
        public readonly List<ArtifactFuseRoll> rolls = new List<ArtifactFuseRoll>();

        /// <summary>本次不可附生的词条（同属性档位不高于主法宝 / 有空槽但槽位不足）。</summary>
        public readonly List<ArtifactFuseRoll> blocked = new List<ArtifactFuseRoll>();

        /// <summary>槽满时可作为换属性来源的素材词条（未配对时用于 UI 选择）。</summary>
        public readonly List<ArtifactFuseRoll> swapSources = new List<ArtifactFuseRoll>();

        /// <summary>槽满时可被替换的主法宝词条（未配对时用于 UI 选择）。</summary>
        public readonly List<ArtifactFuseRoll> swapTargets = new List<ArtifactFuseRoll>();

        public int luckAtStart;
        public int gap;

        public bool HasCandidate => rolls.Count > 0;
        public bool CanSwap => swapSources.Count > 0 && swapTargets.Count > 0;
    }

    /// <summary>融合执行结果：逐条判定回填在 plan.rolls 的 success 上。</summary>
    public sealed class ArtifactFuseResult
    {
        public bool ok;
        public string reason;
        public ArtifactFusePlan plan;
        public int luckAtStart;
        public int luckAfter;
        public int successCount;
        public int failCount;
    }

    /// <summary>
    /// 法宝词条附生判定（设计 §4，纯函数、无副作用）：把「主法宝现状 + 素材词条」翻译成
    /// 每条词条的处置（进空槽 / 升档 / 换属性 / 不可附生）与附生率，供预览与执行共用。
    /// </summary>
    public static class ArtifactFusionResolver
    {
        /// <summary>按品级差查基础附生率；gap 钳到表内范围，缺表返回 0。</summary>
        public static int RateForGap(ConfigTable<FuseRateRow> rates, int gap)
        {
            if (rates == null || rates.Rows == null || rates.Rows.Count == 0) return 0;

            int min = int.MaxValue;
            int max = int.MinValue;
            foreach (FuseRateRow row in rates.Rows)
            {
                if (row == null) continue;
                if (row.gap < min) min = row.gap;
                if (row.gap > max) max = row.gap;
            }
            if (min > max) return 0;

            int clamped = Math.Max(min, Math.Min(max, gap));
            foreach (FuseRateRow row in rates.Rows)
            {
                if (row != null && row.gap == clamped) return Math.Max(0, row.ratePercent);
            }
            return 0;
        }

        /// <summary>单条附生率 = min(基础率 + 幸运值, 100)，幸运值下限 0。</summary>
        public static int EffectiveRate(int baseRate, int luck)
            => Math.Min(100, Math.Max(0, baseRate) + Math.Max(0, luck));

        /// <summary>
        /// 生成一次融合的判定计划。swapSourceStatId / swapTargetStatId 是玩家在槽满时选定的
        /// 「素材词条 → 主法宝词条」配对；不传则只给 UI 返回可选列表（rolls 不含 Swap）。
        /// </summary>
        public static ArtifactFusePlan Resolve(
            ArtifactInstanceSave main, ArtifactRow mainRow,
            ArtifactInstanceSave material, ArtifactRow materialRow,
            ConfigTable<FuseRateRow> rates,
            string swapSourceStatId = null,
            string swapTargetStatId = null)
        {
            var plan = new ArtifactFusePlan();
            if (main == null || material == null || mainRow == null || materialRow == null) return plan;
            if (main.affixes == null) main.affixes = new List<ArtifactAffixSave>();

            int slots = ArtifactAffixGenerator.SlotCount(mainRow.qualityTier);
            int free = Math.Max(0, slots - main.affixes.Count);
            plan.gap = materialRow.qualityTier - mainRow.qualityTier;
            plan.luckAtStart = Math.Max(0, main.fuseLuck);
            int rate = EffectiveRate(RateForGap(rates, plan.gap), plan.luckAtStart);

            var mainByStat = new Dictionary<string, int>(StringComparer.Ordinal);
            for (int i = 0; i < main.affixes.Count; i++)
            {
                ArtifactAffixSave affix = main.affixes[i];
                if (affix != null && !string.IsNullOrEmpty(affix.statId)) mainByStat[affix.statId] = i;
            }

            var newCandidates = new List<ArtifactFuseRoll>();
            var differentStat = new List<ArtifactFuseRoll>();

            if (material.affixes != null)
            {
                foreach (ArtifactAffixSave affix in material.affixes)
                {
                    if (affix == null || string.IsNullOrEmpty(affix.statId)) continue;
                    var roll = new ArtifactFuseRoll { statId = affix.statId, tier = affix.tier, ratePercent = rate };

                    if (mainByStat.TryGetValue(affix.statId, out int index))
                    {
                        ArtifactAffixSave existing = main.affixes[index];
                        int existingTier = existing != null ? existing.tier : 0;
                        if (affix.tier > existingTier)
                        {
                            roll.kind = ArtifactFuseKind.Upgrade;
                            roll.targetIndex = index;
                            roll.targetStatId = existing != null ? existing.statId : affix.statId;
                            plan.rolls.Add(roll);
                        }
                        else
                        {
                            roll.kind = ArtifactFuseKind.BlockedSameStat;
                            roll.ratePercent = 0;
                            plan.blocked.Add(roll);
                        }
                    }
                    else
                    {
                        newCandidates.Add(roll);
                    }
                }
            }

            // 空槽：档位高的先占（同档保持素材顺序），多余的不判定。
            newCandidates.Sort((a, b) => b.tier.CompareTo(a.tier));
            for (int i = 0; i < newCandidates.Count; i++)
            {
                ArtifactFuseRoll roll = newCandidates[i];
                if (i < free)
                {
                    roll.kind = ArtifactFuseKind.New;
                    plan.rolls.Add(roll);
                }
                else
                {
                    differentStat.Add(roll);
                }
            }

            if (free == 0)
            {
                // 槽满：不同属性词条可作为换属性来源；目标排除本次升档命中的词条。
                foreach (ArtifactFuseRoll roll in differentStat)
                {
                    roll.kind = ArtifactFuseKind.BlockedNoSlot;
                    plan.swapSources.Add(roll);
                }

                var upgraded = new HashSet<int>();
                foreach (ArtifactFuseRoll roll in plan.rolls)
                {
                    if (roll.kind == ArtifactFuseKind.Upgrade) upgraded.Add(roll.targetIndex);
                }

                for (int i = 0; i < main.affixes.Count; i++)
                {
                    ArtifactAffixSave affix = main.affixes[i];
                    if (affix == null || string.IsNullOrEmpty(affix.statId) || upgraded.Contains(i)) continue;

                    plan.swapTargets.Add(new ArtifactFuseRoll
                    {
                        statId = affix.statId,
                        tier = affix.tier,
                        kind = ArtifactFuseKind.Swap,
                        targetIndex = i,
                        targetStatId = affix.statId,
                        ratePercent = rate
                    });
                }

                // 没有可替换目标时，换属性来源只能算不可附生。
                if (plan.swapTargets.Count == 0)
                {
                    foreach (ArtifactFuseRoll roll in plan.swapSources)
                    {
                        roll.kind = ArtifactFuseKind.BlockedNoSlot;
                        roll.ratePercent = 0;
                        plan.blocked.Add(roll);
                    }
                    plan.swapSources.Clear();
                }
                else if (!string.IsNullOrEmpty(swapSourceStatId) && !string.IsNullOrEmpty(swapTargetStatId))
                {
                    ArtifactFuseRoll source = plan.swapSources.Find(s => s.statId == swapSourceStatId);
                    ArtifactFuseRoll target = plan.swapTargets.Find(t => t.statId == swapTargetStatId);
                    if (source != null && target != null)
                    {
                        source.kind = ArtifactFuseKind.Swap;
                        source.targetIndex = target.targetIndex;
                        source.targetStatId = target.statId;
                        plan.rolls.Add(source);
                        plan.swapSources.Remove(source);
                    }
                }
            }
            else
            {
                // 有空槽时不开放换属性：多出的不同属性词条直接不可附生。
                foreach (ArtifactFuseRoll roll in differentStat)
                {
                    roll.kind = ArtifactFuseKind.BlockedNoSlot;
                    roll.ratePercent = 0;
                    plan.blocked.Add(roll);
                }
            }

            return plan;
        }
    }
}
