using System;

namespace Game.Data
{
    /// <summary>
    /// 天赋配置行。表源：ConfigSource/Export/Talent.csv
    /// 天赋是飞升后的永久加成，用天赋点购买，飞升不清空。
    /// </summary>
    [Serializable]
    public class TalentRow
    {
        public string id;
        public string name;

        public int maxLevel;

        /// <summary>升级花费 = baseCost × costGrowth^(当前等级-1)，货币为天赋点。</summary>
        public double baseCost;

        public double costGrowth;

        /// <summary>作用属性 ID。</summary>
        public string effectStatId;

        /// <summary>每级加成值。</summary>
        public double effectValuePerLevel;

        /// <summary>加成类型：1=加值 2=百分比 3=乘法 4=最终乘法。</summary>
        public int effectKind;

        /// <summary>
        /// 同一条加成镜像到的点击容器属性（如 CultivationPerTap / SpiritStonePerTap）。
        /// 点击结算只读点击容器（修为＝PerTap，灵石＝PerSec＋PerTap），产出类天赋不镜像的话点击收益吃不到加成。
        /// 留空＝只作用 effectStatId。
        /// </summary>
        public string tapEffectStatId;

        /// <summary>需要累计飞升多少次才解锁。</summary>
        public int unlockAscension;
    }
}
