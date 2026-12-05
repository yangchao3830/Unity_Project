using System;

namespace Game.Data
{
    /// <summary>
    /// 洞府扩建配置行。表源：ConfigSource/Export/CaveExpansion.csv
    /// 洞府是跨飞升的 meta 成长区（D2 灵石大额消耗池）：按顺序购买，
    /// 每建成一档固定获得「灵脉扩容 +20% 修为秒产」，效果跨飞升保留。
    /// </summary>
    [Serializable]
    public class CaveExpansionRow
    {
        public string id;
        public string name;

        /// <summary>本档扩建的灵石花费。</summary>
        public double cost;
    }
}
