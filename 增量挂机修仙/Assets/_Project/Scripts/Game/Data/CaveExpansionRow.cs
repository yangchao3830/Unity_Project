using System;

namespace Game.Data
{
    /// <summary>
    /// 洞府扩建配置行。表源：ConfigSource/Export/CaveExpansion.csv
    /// 洞府是跨飞升的 meta 成长区（D2 灵石大额消耗池）：按顺序购买，每档建成后三选一
    /// （秒产 +25% / 战力 +25% / 秘境次数 +1），效果跨飞升保留。
    /// </summary>
    [Serializable]
    public class CaveExpansionRow
    {
        public string id;
        public string name;

        /// <summary>本档扩建的灵石花费。</summary>
        public double cost;
    }

    /// <summary>洞府扩建三选一的选项编号。与 Save.meta.caveExpansionChoices 里的记录一一对应。</summary>
    public static class CaveExpansionOptions
    {
        /// <summary>灵脉扩容：秒产 +25%。</summary>
        public const int Cultivation = 1;

        /// <summary>战意凝阵：战力 +25%。</summary>
        public const int CombatPower = 2;

        /// <summary>秘境密道：秘境次数上限 +1。</summary>
        public const int SecretAttempts = 3;
    }
}
