using System;

namespace Game.Data
{
    /// <summary>
    /// 修炼图鉴配置行。表源：ConfigSource/Export/AscensionCodex.csv
    /// 飞升台里用天赋点一次性买断的永久加成，已购记录跨飞升保留。
    /// </summary>
    [Serializable]
    public class CodexRow
    {
        public string id;
        public string name;

        /// <summary>兑换花费，货币为天赋点（一次性买断，不存在升级）。</summary>
        public double cost;

        /// <summary>作用属性 ID。</summary>
        public string effectStatId;

        /// <summary>加成类型：1=加值 2=百分比 3=乘法 4=最终乘法。</summary>
        public int effectKind;

        /// <summary>加成值。</summary>
        public double effectValue;

        /// <summary>随机兑换抽取权重（0 = 不参与）；命中概率 = 本行权重 / 全部权重。</summary>
        public int drawWeight;
    }
}
