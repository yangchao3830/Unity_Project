using System;

namespace Game.Data
{
    /// <summary>
    /// 法宝词条档位行。表源：ConfigSource/Export/ArtifactAffixTier.csv（3 行：普通/优秀/完美）。
    /// 数值口径（设计 §3 占位，待调）：percentBonus 为产出/战力类词条的百分点加成，
    /// critChancePercent 为点击暴击概率类词条的百分点加成，T4 属性注入时按 statId 语义取用。
    /// </summary>
    [Serializable]
    public class AffixTierRow
    {
        public string id;

        /// <summary>档位号，与 ArtifactAffixSave.tier 一致：1 普通 / 2 优秀 / 3 完美。</summary>
        public int tier;

        public string name;

        /// <summary>掉落加权随机的档位权重（占位 70/25/5）。</summary>
        public int weight;

        /// <summary>产出/战力词条加成，百分点（占位 3/8/15）。</summary>
        public double percentBonus;

        /// <summary>点击暴击概率词条加成，百分点（占位 3/8/10）。</summary>
        public double critChancePercent;
    }
}
