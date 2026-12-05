using System;

namespace Game.Data
{
    /// <summary>功法分类。</summary>
    public enum SkillCategory
    {
        Attack = 1,
        Defense = 2,
        Support = 3
    }

    /// <summary>
    /// 功法配置行。表源：ConfigSource/Export/Skill.csv
    /// 每级向指定属性注册一个修饰器，来源 ID 约定为 "功法:{id}"。
    /// </summary>
    [Serializable]
    public class SkillRow
    {
        public string id;
        public string name;

        /// <summary>分类，填数字或英文名（Attack / Defense / Support）。</summary>
        public SkillCategory category;

        /// <summary>成长线：1=自动产出 / 2=点击产出 / 3=暴击概率（仅用于效果分类与展示，不绑定槽位）。</summary>
        public int skillType;

        /// <summary>品级：1=凡品 2=上品 3=珍品 4=仙品（决定等级上限与套装档位）。</summary>
        public int quality;

        /// <summary>所属套装 ID（同 setId 的功法任取三件佩戴即成套，槽位不限）。</summary>
        public string setId;

        public int maxLevel;

        /// <summary>升级花费 = baseCost × costGrowth^(当前等级-1)，货币为灵石。</summary>
        public double baseCost;

        /// <summary>费用成长系数（建议 1.5~1.8）。</summary>
        public double costGrowth;

        /// <summary>加成作用到哪个属性，如 CultivationPerSec / CombatPower。</summary>
        public string effectStatId;

        /// <summary>每级加成值，配合 StatModifierKind 使用。</summary>
        public double effectValuePerLevel;

        /// <summary>加成类型：1=加值 2=百分比 3=乘法 4=最终乘法。</summary>
        public int effectKind;

        /// <summary>解锁所需境界 ID，空表示开局可用。</summary>
        public string unlockRealm;
    }
}
