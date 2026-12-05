using System;

namespace Game.Data
{
    /// <summary>
    /// 法宝分解经济行。表源：ConfigSource/Export/ArtifactDecomposeRule.csv（4 行，按品级）。
    /// 占位数值（2026-12-05 去除法宝碎片后改为灵石收益）：凡100/上800/珍5000/仙24000（待调）。
    /// </summary>
    [Serializable]
    public class DecomposeRuleRow
    {
        public string id;

        /// <summary>品级：1凡/2上/3珍/4仙。</summary>
        public int tier;

        /// <summary>分解一件该品级法宝获得的灵石数。</summary>
        public int decomposeStone;
    }
}
