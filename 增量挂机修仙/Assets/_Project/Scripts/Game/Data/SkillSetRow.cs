using System;

namespace Game.Data
{
    /// <summary>
    /// 功法套装配置行。表源：ConfigSource/Export/SkillSet.csv
    ///
    /// 三槽佩戴同一 setId 的功法时成套，按本行配置的百分比放大「对应成长线」的效果：
    /// 只放大 autoBonus/tapBonus/critBonus 中非 0 的那几条线，其余线保持原值。
    /// 这样不同套装可以做出「只强自动 / 只强点击 / 只强暴击 / 全面」的差异化定位。
    /// </summary>
    [Serializable]
    public class SkillSetRow
    {
        public string id;

        /// <summary>套装展示名（如「吐纳套」）。</summary>
        public string name;

        /// <summary>品级：1=凡品 2=上品 3=珍品 4=仙品（与功法行一致，仅作展示/校验）。</summary>
        public int quality;

        /// <summary>自动产出线（CultivationPerSec）加成，0.10 = +10%。</summary>
        public double autoBonus;

        /// <summary>点击产出线（CultivationPerTap）加成。</summary>
        public double tapBonus;

        /// <summary>暴击概率线（CultivationCritChance）加成。</summary>
        public double critBonus;
    }
}
