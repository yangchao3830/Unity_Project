using System;

namespace Game.Data
{
    /// <summary>
    /// Boss 配置行。表源：ConfigSource/Export/Boss.csv
    /// 战斗结算是纯计算：t = hp / 玩家DPS；t ≤ timeLimit 则胜。表现层另做。
    /// </summary>
    [Serializable]
    public class BossRow
    {
        public string id;
        public string name;

        /// <summary>Boss 类型：1=突破 2=秘境 3=镇妖塔。</summary>
        public BossKind kind;

        /// <summary>基础血量（拿 BigNumber 会更好，但配置表里用 double，超出范围时按指数处理）。</summary>
        public double hpBase;

        /// <summary>血量成长系数：第 n 个同类 Boss 血量 = hpBase × hpGrowth^n。</summary>
        public double hpGrowth;

        /// <summary>限时（秒），超时视为失败。</summary>
        public int timeLimitSeconds;

        /// <summary>
        /// 设计期望击杀秒数（数值标尺）：hpBase 按「解锁时参考战力 × expectSeconds」反推。
        /// 当前不参与战斗结算，作为调参对照与导表校验依据。
        /// </summary>
        public double expectSeconds;

        /// <summary>击败奖励的货币/资源 ID。</summary>
        public string rewardId;

        /// <summary>奖励数量。</summary>
        public double rewardCount;

        /// <summary>解锁所需境界 ID，空表示默认可用。</summary>
        public string unlockRealm;

        /// <summary>胜利必掉的草药 ID（秘境 Boss 用），空表示不掉草药。</summary>
        public string herbDropId;

        /// <summary>胜利必掉的草药数量。</summary>
        public int herbDropCount;

        /// <summary>
        /// 动态奖励时间当量（秒）：&gt;0 时胜利奖励 = 当前 rewardId 秒产 × 该值，随进度保值（批次③-2）；
        /// 0 表示按 rewardCount 固定发放（渡劫/塔 Boss）。
        /// </summary>
        public double rewardTimeSeconds;
    }
}
