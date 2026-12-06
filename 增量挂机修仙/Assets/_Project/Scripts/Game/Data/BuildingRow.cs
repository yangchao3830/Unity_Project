using System;

namespace Game.Data
{
    /// <summary>
    /// 洞府建筑配置行（聚灵阵、灵石矿脉等）。表源：ConfigSource/Export/Building.csv
    /// 每个建筑每级向指定属性注册修饰器，来源 ID 约定为 "建筑:{id}"。
    /// </summary>
    [Serializable]
    public class BuildingRow
    {
        public string id;
        public string name;

        /// <summary>成长线：1=自动产出 / 2=点击产出 / 3=暴击概率（面板按它分三组）。</summary>
        public int buildingType;

        /// <summary>作用属性 ID，如 SpiritStonePerSec / SpiritStonePerTap。</summary>
        public string statId;

        /// <summary>每级加成值。</summary>
        public double valuePerLevel;

        /// <summary>加成类型：1=加值 2=百分比 3=乘法 4=最终乘法。</summary>
        public int effectKind;

        /// <summary>升级花费 = baseCost × costGrowth^(当前等级-1)。</summary>
        public double baseCost;

        public double costGrowth;

        public int maxLevel;

        /// <summary>解锁所需境界 ID。</summary>
        public string unlockRealm;
    }
}
