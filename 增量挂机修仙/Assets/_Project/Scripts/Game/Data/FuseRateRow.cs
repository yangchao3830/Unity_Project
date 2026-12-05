using System;

namespace Game.Data
{
    /// <summary>
    /// 法宝融合附生率行。表源：ConfigSource/Export/ArtifactFuseRate.csv（gap −3~+3 共 7 行）。
    /// 设计 §4.3：单条附生率 = min(ratePercent + 主法宝幸运值, 100)，gap = 素材品级 − 主法宝品级。
    /// 越级软限制靠这张表实现：+1/+2/+3 行填 0 即等于禁止越级融合。
    /// </summary>
    [Serializable]
    public class FuseRateRow
    {
        public string id;

        /// <summary>品级差：素材品级 − 主法宝品级（−3~+3）。</summary>
        public int gap;

        /// <summary>该品级差的基础附生率（百分点，占位 30 / 15 / 8 / 4，待调）。</summary>
        public int ratePercent;
    }
}
