using System;

namespace Game.Data
{
    /// <summary>
    /// 丹药配置行。表源：ConfigSource/Export/Pill.csv
    /// 炼制消耗灵石，使用后挂一个限时属性加成。
    /// </summary>
    [Serializable]
    public class PillRow
    {
        public string id;
        public string name;
        public string desc;

        /// <summary>炼制一次的灵石花费。</summary>
        public double cost;

        /// <summary>作用属性 ID。</summary>
        public string effectStatId;

        /// <summary>加成值。</summary>
        public double effectValue;

        /// <summary>1=加值 2=百分比 3=乘法 4=最终乘法。</summary>
        public int effectKind;

        /// <summary>持续时间（秒）。</summary>
        public double durationSeconds;

        /// <summary>背包上限。</summary>
        public int maxCarry;

        /// <summary>
        /// 使用方式：1=挂限时属性加成（默认） 2=小境界突破成功率加成（筑基丹）。
        /// useKind=2 的丹药不产生 buff，而是给一次性的突破加成，突破时消耗掉。
        /// </summary>
        public int useKind;

        /// <summary>炼制所需草药 ID（Herb.csv），空表示纯灵石炼制。</summary>
        public string herbId;

        /// <summary>炼制一次消耗的草药数量。</summary>
        public int herbCount;

        /// <summary>
        /// 动态定价时间当量（秒）：&gt;0 时灵石价 = 当前灵石秒产 × 该值，随进度保值；
        /// 0 表示按 cost 固定价（P0-1：聚气丹 = 2 分钟灵石产出）。
        /// </summary>
        public double costTimeSeconds;

        /// <summary>两次服用之间的冷却（秒），0 表示无冷却（P0-1：聚气丹 90s，防 100% 覆盖率）。</summary>
        public double cooldownSeconds;
    }

    /// <summary>丹药使用方式。与 Pill.csv 的 useKind 列一一对应。</summary>
    public static class PillUseKinds
    {
        /// <summary>挂限时属性加成（默认）。</summary>
        public const int TimedBuff = 1;

        /// <summary>加小境界突破成功率（一次性，突破时消耗）。</summary>
        public const int BreakthroughChance = 2;
    }

    /// <summary>商店商品行。表源：ConfigSource/Export/ShopItem.csv</summary>
    [Serializable]
    public class ShopItemRow
    {
        public string id;
        public string name;

        /// <summary>购买后得到的物品 ID（丹药 ID）。</summary>
        public string itemId;

        /// <summary>固定单价（灵石），priceRatio=0 时使用。</summary>
        public double cost;

        /// <summary>一次购买数量。</summary>
        public int amount;

        /// <summary>
        /// 动态溢价倍率（批次④-N5）：&gt;0 时售价 = 当前炼制价 × 该值（坊市应急通道严格 4 倍炼制价）；
        /// 0 表示按 cost 固定价。
        /// </summary>
        public double priceRatio;
    }

    /// <summary>
    /// 镇妖塔配置（整张表一行）。表源：ConfigSource/Export/Tower.csv
    /// 层数血量按 baseHp × hpGrowth^(层数-1) 增长。
    /// </summary>
    [Serializable]
    public class TowerRow
    {
        public string id;
        public string name;

        public double baseHp;
        public double hpGrowth;
        public int timeLimitSeconds;

        /// <summary>每层奖励灵石 = rewardBase × rewardGrowth^(层数-1)。</summary>
        public double rewardBase;
        public double rewardGrowth;

        /// <summary>每多少层给一次永久加成。</summary>
        public int milestoneStep;

        /// <summary>每次里程碑的永久战力加成（百分比，0.02 = +2%）。</summary>
        public double milestoneBonusPercent;
    }
}
