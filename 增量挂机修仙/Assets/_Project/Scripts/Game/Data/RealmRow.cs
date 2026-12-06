using System;

namespace Game.Data
{
    /// <summary>
    /// 境界配置行。表源：ConfigSource/Export/Realm.csv
    /// 必填：id / name / order
    /// </summary>
    [Serializable]
    public class RealmRow
    {
        /// <summary>唯一 ID，如 realm_01。</summary>
        public string id;

        /// <summary>显示名，如「炼气」。</summary>
        public string name;

        /// <summary>境界序号，从 1 开始，必须递增。</summary>
        public int order;

        /// <summary>该境界的基础修为产出（每秒），功法/法宝的加成在此基础上叠加。</summary>
        public double baseCultivationPerSec;

        /// <summary>突破到下一境界所需修为 = base × growth^(境界序号)，0 表示无突破需求（当前最高境界）。</summary>
        public double breakthroughCostBase;

        /// <summary>突破需求的成长系数（建议 2~3）。</summary>
        public double breakthroughCostGrowth;

        /// <summary>突破 Boss ID，对应 Boss.csv。空表示无需 Boss。</summary>
        public string bossId;

        /// <summary>进入该境界解锁的系统，分号分隔，如「dongfu;gongfa」。</summary>
        public string unlockFeatures;

        /// <summary>
        /// 本大境界细分的段数：
        /// 13 = 炼气十三层；4 = 初/中/后期/大圆满；-1 = 不细分（如大乘境）；0 = 用 GameConfig 的全局默认值。
        /// </summary>
        public int subLevelCount;

        /// <summary>
        /// 各段名称，分号分隔，如「初期;中期;后期;大圆满」。
        /// 留空则用中文层数（一层、二层…十三层）；段数与名称数量不一致时按层数显示。
        /// </summary>
        public string subLevelNames;

        /// <summary>
        /// 各层升段消耗直配表，分号分隔，如「100;200;400」。
        /// 第 i 项 = 第 i 层 → 第 i+1 层的修为消耗，项数应为 subLevelCount-1（不足时以最后一项兜底）。
        /// 留空时按 GameConfig 的 subCostGrowth/subCostTotalRatio 公式推导。
        /// </summary>
        public string subCosts;
    }
}
