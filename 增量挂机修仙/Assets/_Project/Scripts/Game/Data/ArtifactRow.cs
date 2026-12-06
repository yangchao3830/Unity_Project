using System;

namespace Game.Data
{
    /// <summary>
    /// 法宝配置行。表源：ConfigSource/Export/Artifact.csv
    /// 法宝实例化后是「按 mainStatId 注入」的来源，来源 ID 约定为 "artifact:{id}"。
    /// 升星路径已废弃：28 件法宝全部为掉落/获取收集型（acquireType=2）。
    /// </summary>
    [Serializable]
    public class ArtifactRow
    {
        public string id;
        public string name;

        /// <summary>稀有度 1~4，用于图鉴星级显示（与 qualityTier 同值）。</summary>
        public int rarity;

        /// <summary>品级：1凡品(白)/2上品(蓝)/3珍品(紫)/4仙品(金)，决定词条槽位数。</summary>
        public int qualityTier;

        /// <summary>主属性（该件法宝的身份），取 GameIds.StatIds 七种之一。</summary>
        public string mainStatId;

        /// <summary>主属性产出/战力类加成（百分点，按品级填：凡 5 / 上 12 / 珍 25 / 仙 45，设计 §3 占位）。
        /// 产出/点击类走加成区 +p%；战力类走乘法区 ×(1+p%)。T4 属性注入。</summary>
        public double mainPercent;

        /// <summary>主属性点击暴击概率（百分点，按品级填：凡 5 / 上 10 / 珍 15 / 仙 20）。
        /// 仅 mainStatId 为 CultivationCritChance / SpiritStoneCritChance 时取用。T4 属性注入。</summary>
        public double mainCritChance;

        /// <summary>获取方式：2=秘境掉落收集（当前 28 件全部为此）。</summary>
        public int acquireType;

        /// <summary>掉落来源 Boss ID（acquireType=2 时有效）。</summary>
        public string dropBossId;

        /// <summary>首次击杀的掉落概率（0.1 = 10%）。</summary>
        public double dropBaseChance;

        /// <summary>每击杀一次概率增加量（0.1 = +10%）。</summary>
        public double dropChanceStep;

        /// <summary>解锁所需境界 ID（收集型法宝留空 = 不限）。</summary>
        public string unlockRealm;
    }
}
