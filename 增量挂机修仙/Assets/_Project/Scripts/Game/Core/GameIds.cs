namespace Game.Core
{
    /// <summary>属性 ID 常量。字符串常量集中在这里，避免各处手写拼错。</summary>
    public static class StatIds
    {
        public const string CultivationPerSec = "CultivationPerSec";
        public const string SpiritStonePerSec = "SpiritStonePerSec";
        public const string CombatPower = "CombatPower";

        /// <summary>单次打坐的修为百分比加成（功法·点击产出）。</summary>
        public const string CultivationPerTap = "CultivationPerTap";

        /// <summary>打坐暴击的额外倍率（功法·暴击产出，最终倍率 = 2 + 该值）。</summary>
        public const string CultivationCritMultiplier = "CultivationCritMultiplier";

        /// <summary>打坐暴击触发概率（功法·暴击产出，加值容器：读数 - 1.0 = 净概率，读取侧封顶 75%）。</summary>
        public const string CultivationCritChance = "CultivationCritChance";

        /// <summary>单次挖矿的灵石加值（洞府·点击产出）。</summary>
        public const string SpiritStonePerTap = "SpiritStonePerTap";

        /// <summary>挖矿暴击的额外倍率（洞府·暴击产出，最终倍率 = 2 + 该值）。</summary>
        public const string SpiritStoneCritMultiplier = "SpiritStoneCritMultiplier";

        /// <summary>挖矿暴击触发概率（法宝·灵石暴击，加值容器：读数 - 1.0 = 净概率，读取侧封顶 75%）。</summary>
        public const string SpiritStoneCritChance = "SpiritStoneCritChance";

        /// <summary>属性 ID → 中文名。界面上一律走这里，不直接暴露英文常量。</summary>
        public static string DisplayName(string statId)
        {
            switch (statId)
            {
                case CultivationPerSec: return "修为产出";
                case SpiritStonePerSec: return "灵石产出";
                case CombatPower: return "战力";
                case CultivationPerTap: return "点击修为";
                case CultivationCritMultiplier: return "打坐暴击倍率";
                case CultivationCritChance: return "打坐暴击概率";
                case SpiritStonePerTap: return "点击灵石";
                case SpiritStoneCritMultiplier: return "挖矿暴击倍率";
                case SpiritStoneCritChance: return "挖矿暴击概率";
                default: return statId;
            }
        }
    }

    /// <summary>货币 ID 常量。</summary>
    public static class CurrencyIds
    {
        public const string Cultivation = "cultivation";
        public const string SpiritStone = "spirit_stone";

        /// <summary>飞升天赋点。跨轮保留，用于购买天赋。</summary>
        public const string TalentPoints = "talent_points";
    }

    /// <summary>常用物品 ID（与 Pill.csv 一致）。</summary>
    public static class PillIds
    {
        public const string JuQi = "pill_juqi";

        /// <summary>聚灵丹（原气血丹/筑基丹）：灵石产出限时加成。</summary>
        public const string ZhuJi = "pill_jizhu";

        /// <summary>赤焰丹（原护劫丹）：战力限时加成。</summary>
        public const string HuJie = "pill_hujie";
    }
}
