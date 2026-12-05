using Game.Framework.Numbers;

namespace Game.Core
{
    /// <summary>飞升结算结果。UI 弹窗直接读。</summary>
    public readonly struct AscensionResult
    {
        public readonly BigNumber TalentPointsGained;
        public readonly int AscensionCount;
        public readonly BigNumber KeptSpiritStone;

        public AscensionResult(BigNumber talentPointsGained, int ascensionCount, BigNumber keptSpiritStone)
        {
            TalentPointsGained = talentPointsGained;
            AscensionCount = ascensionCount;
            KeptSpiritStone = keptSpiritStone;
        }
    }

    /// <summary>飞升完成事件（做转场动画、埋点、成就用）。</summary>
    public readonly struct AscensionCompleted
    {
        public readonly AscensionResult Result;

        public AscensionCompleted(AscensionResult result)
        {
            Result = result;
        }
    }
}
