using System;

namespace Game.Data
{
    /// <summary>
    /// 任务配置行。表源：ConfigSource/Export/Quest.csv
    ///
    /// 任务不写"前置任务链"，只用「指标 + 目标值」描述，进度由 QuestSystem 从存档计数里算出来。
    /// 这样加一条任务只要改表，不用动代码；改目标值也不会破坏已有存档。
    /// </summary>
    [Serializable]
    public class QuestRow
    {
        public string id;
        public string name;
        public string desc;

        /// <summary>分类。当前只有 2=成就（永久，飞升不清空）；日常/周常已下线。</summary>
        public int category;

        /// <summary>统计指标 ID，见 QuestMetrics。填了表里没有的指标时进度恒为 0。</summary>
        public string metric;

        /// <summary>达成目标值。</summary>
        public int target;

        /// <summary>奖励货币 ID（spirit_stone / talent_points / cultivation）。</summary>
        public string rewardId;

        /// <summary>奖励数量。rewardTimeSeconds &gt; 0 时该值被忽略（动态定价生效）。</summary>
        public double rewardCount;

        /// <summary>动态定价的时间当量（秒）。&gt;0 时奖励 = 领取时刻该货币每秒产出 × 秒数，随进度保值；0 = 固定数量。</summary>
        public double rewardTimeSeconds;

        /// <summary>解锁所需境界 ID，空表示默认可见。</summary>
        public string unlockRealm;
    }

    /// <summary>任务分类常量。与 Quest.csv 的 category 列一一对应。</summary>
    public static class QuestCategories
    {
        /// <summary>成就：累计统计，飞升不清空。当前任务表只使用该分类。</summary>
        public const int Achievement = 2;
    }

    /// <summary>
    /// 任务统计指标。字符串是存档里的键，改名等于清空玩家进度，新增只能追加。
    /// </summary>
    public static class QuestMetrics
    {
        /// <summary>打坐点击次数。</summary>
        public const string Tap = "tap";

        /// <summary>渡劫（突破 Boss）胜利次数。</summary>
        public const string Breakthrough = "breakthrough";

        /// <summary>秘境通关次数。</summary>
        public const string Secret = "secret";

        /// <summary>镇妖塔已通关最高层数（取峰值，不是累加）。</summary>
        public const string Tower = "tower";

        /// <summary>炼制丹药次数。</summary>
        public const string Pill = "pill";

        /// <summary>坊市购买次数。</summary>
        public const string Shop = "shop";

        /// <summary>累计飞升次数（取峰值）。</summary>
        public const string Ascend = "ascend";

        /// <summary>历史最高境界序号（取峰值）。</summary>
        public const string Realm = "realm";

        /// <summary>完成的奇遇次数（接受并结算，成败都算；主动放弃不计）。</summary>
        public const string Encounter = "encounter";

        /// <summary>服用丹药次数。</summary>
        public const string PillUse = "pill_use";

        /// <summary>打坐/挖矿暴击次数。</summary>
        public const string Crit = "crit";

        /// <summary>法宝融合完成次数。</summary>
        public const string Fuse = "fuse";

        /// <summary>法宝分解次数。</summary>
        public const string Decompose = "decompose";

        /// <summary>同时拥有的法宝件数（取峰值）。</summary>
        public const string ArtifactOwn = "artifact_own";

        /// <summary>功法与洞府建筑升级次数（不含天赋）。</summary>
        public const string Upgrade = "upgrade";

        /// <summary>天赋加点次数。</summary>
        public const string Talent = "talent";

        /// <summary>洞府扩建档位（取峰值）。</summary>
        public const string Cave = "cave";

        /// <summary>
        /// 该指标是否"取峰值"。
        /// 层数 / 境界 / 飞升次数这类是状态而不是行为次数，累加会算错（重复进出同一层不该叠加）。
        /// </summary>
        public static bool IsPeak(string metric)
            => metric == Tower || metric == Realm || metric == Ascend
               || metric == ArtifactOwn || metric == Cave;

        /// <summary>
        /// 指标在界面上的分组名（任务面板按类型聚合时用作组标题）。
        /// 未知指标返回指标本身：表里新增指标时只是标题不好看，不会让整组任务从界面消失。
        /// </summary>
        public static string DisplayName(string metric)
        {
            switch (metric)
            {
                case Tap: return "打坐";
                case Breakthrough: return "渡劫";
                case Secret: return "秘境";
                case Tower: return "镇妖塔";
                case Pill: return "炼丹";
                case Shop: return "坊市";
                case Ascend: return "飞升";
                case Realm: return "境界";
                case Encounter: return "奇遇";
                case PillUse: return "服丹";
                case Crit: return "暴击";
                case Fuse: return "法宝融合";
                case Decompose: return "法宝分解";
                case ArtifactOwn: return "法宝收藏";
                case Upgrade: return "功法洞府";
                case Talent: return "天赋";
                case Cave: return "洞府扩建";
                default: return string.IsNullOrEmpty(metric) ? "未分类" : metric;
            }
        }
    }
}
