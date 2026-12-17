using System;
using Game.Framework.Numbers;

namespace Game.Core
{
    /// <summary>
    /// 修炼图鉴集齐（10/10）的「通关」庆祝弹窗判定。
    ///
    /// 只负责三件事：判断是否集齐、判断是否该弹、汇总弹窗要展示的成长数据。
    /// 展示口径全部复用现有统计：
    /// 1. 修为 = GameSession.TotalCultivationEarned（开局至今累计获得，跨飞升不清零）；
    /// 2. 灵石 = GameSession.TotalSpiritStoneEarned（开局至今累计赚取，跨飞升不清零）；
    /// 3. 飞升 = meta.ascensionCount（累计次数，永久区，飞升不清空）。
    /// 两个累计字段与「本轮累计 / 余额」共用同一条 CurrencyChanged 累计链路，不另开统计系统。
    /// </summary>
    public sealed class CodexMilestoneSystem
    {
        /// <summary>集齐判定阈值。AscensionCodex.csv 当前正好 10 条，收满即达成；表扩充时这里要同步。</summary>
        public const int TargetCount = 10;

        readonly GameSession _session;

        public CodexMilestoneSystem(GameSession session)
            => _session = session ?? throw new ArgumentNullException(nameof(session));

        public bool IsReached => _session.AscensionCodex.OwnedCount >= TargetCount;

        /// <summary>已集齐且本存档还没弹过 → 该弹通关庆祝。</summary>
        public bool ShouldShow => IsReached && !_session.Save.meta.codexMilestoneShown;

        /// <summary>弹窗真正展示时写标记（永久区），保证整档只弹一次。</summary>
        public void MarkShown() => _session.Save.meta.codexMilestoneShown = true;

        /// <summary>弹窗数据快照：只装箱展示值，数值格式化与排版交给 UI 层。</summary>
        public CodexMilestoneReport BuildReport() => new CodexMilestoneReport(
            _session.TotalCultivationEarned,
            _session.TotalSpiritStoneEarned,
            _session.Save.meta.ascensionCount);
    }

    /// <summary>通关弹窗展示的数据快照。</summary>
    public readonly struct CodexMilestoneReport
    {
        public readonly BigNumber TotalCultivation;
        public readonly BigNumber SpiritStone;
        public readonly int AscensionCount;

        public CodexMilestoneReport(BigNumber totalCultivation, BigNumber spiritStone, int ascensionCount)
        {
            TotalCultivation = totalCultivation;
            SpiritStone = spiritStone;
            AscensionCount = ascensionCount;
        }
    }
}
