using System;

namespace Game.Data
{
    /// <summary>奇遇效果类型。对应 Encounter.csv 的 kind 列。</summary>
    public static class EncounterKinds
    {
        /// <summary>限时属性加成（灵气潮汐 / 战意沸腾）。</summary>
        public const int Buff = 1;

        /// <summary>立即给资源（灵石雨 / 顿悟）。</summary>
        public const int InstantResource = 2;

        /// <summary>给秘境次数（秘境裂隙）。</summary>
        public const int SecretAttempt = 3;

        /// <summary>给物品（草药 / 丹药等，进背包）。</summary>
        public const int Item = 4;

        /// <summary>5 已废弃（原法宝碎片奖励），保留空洞避免历史配置错位。</summary>
        /// <summary>给功法（直接获得本体，自动装备空槽）。</summary>
        public const int Skill = 6;

        /// <summary>战斗奇遇：按当前战力生成强敌并结算胜负（仅选项使用）。</summary>
        public const int Combat = 7;
    }

    /// <summary>
    /// 奇遇稀有度：凡 / 上 / 珍 / 仙。
    /// 只影响展示与保底，不参与权重计算（权重仍由 weight 列决定）。
    /// </summary>
    public static class EncounterRarity
    {
        public const int Common = 1;
        public const int Uncommon = 2;
        public const int Rare = 3;
        public const int Legendary = 4;

        /// <summary>0/非法值按凡品处理；超过 4 封顶为仙品。</summary>
        public static int Normalize(int rarity)
            => rarity <= 0 ? Common : (rarity > Legendary ? Legendary : rarity);

        /// <summary>珍品及以上才显示星级（凡/上不显示，避免列表噪音）。</summary>
        public static string Stars(int rarity)
        {
            int value = Normalize(rarity);
            return value >= Rare ? new string('★', value) + " " : string.Empty;
        }

        public static string DisplayName(int rarity)
        {
            switch (Normalize(rarity))
            {
                case Uncommon: return "上品";
                case Rare: return "珍品";
                case Legendary: return "仙品";
                default: return "凡品";
            }
        }
    }

    /// <summary>
    /// 奇遇配置行。表源：ConfigSource/Export/Encounter.csv
    ///
    /// 奇遇 = 「随机出现 + 玩家二选一」的短期事件：
    /// 由 EncounterSystem 按间隔随机抽一条（也可在奇遇面板手动感应），弹窗问玩家要不要，
    /// 接受就立刻结算效果，拒绝就进冷却。
    /// </summary>
    [Serializable]
    public class EncounterRow
    {
        public string id;
        public string name;
        public string desc;

        /// <summary>效果类型，见 EncounterKinds。</summary>
        public int kind;

        /// <summary>限时加成作用的属性 ID（kind=1 用）。</summary>
        public string statId;

        /// <summary>加成方式：1加值 2百分比 3乘法 4最终乘法（kind=1 用）。</summary>
        public int effectKind;

        /// <summary>加成数值（kind=1 用）。</summary>
        public double effectValue;

        /// <summary>持续时间秒（kind=1 用）。</summary>
        public double durationSeconds;

        /// <summary>立即资源的货币 ID（kind=2 用）。</summary>
        public string rewardId;

        /// <summary>资源数量 / 秘境次数（kind=2、3 用）。rewardTimeSeconds &gt; 0 且 kind=2 时该值被忽略。</summary>
        public double rewardCount;

        /// <summary>动态定价的时间当量（秒）。kind=2 且 &gt;0 时资源 = 接受时刻该货币每秒产出 × 秒数；0 = 固定数量。</summary>
        public double rewardTimeSeconds;

        /// <summary>随机权重，&lt;=0 视为 1。</summary>
        public int weight;

        /// <summary>该奇遇触发后的冷却秒数（接受或拒绝都算）。</summary>
        public double cooldownSeconds;

        /// <summary>解锁所需境界序号（1 起）。0 表示开局就有。</summary>
        public int minRealmOrder;

        /// <summary>退出随机池的境界序号：当前境界超过后不再抽取/感应/显示。0 = 永不过期。</summary>
        public int maxRealmOrder;

        /// <summary>稀有度（1 凡 / 2 上 / 3 珍 / 4 仙；0 视为凡品）。只影响展示与保底。</summary>
        public int rarity;

        /// <summary>事件链 ID（空 = 独立奇遇）。同链按 chainStep 依次解锁。</summary>
        public string chainId;

        /// <summary>事件链显示名（如「古洞遗府」）。空 = 无链。</summary>
        public string chainName;

        /// <summary>链内第几步（1 起；0 = 不在链内）。只有「上一步已完成」的这一环会进池/显示。</summary>
        public int chainStep;

        /// <summary>链总步数（展示「1/3」用；0 = 不在链内）。</summary>
        public int chainTotal;
    }
}
