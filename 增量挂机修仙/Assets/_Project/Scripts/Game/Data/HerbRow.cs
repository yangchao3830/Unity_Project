using System;

namespace Game.Data
{
    /// <summary>
    /// 草药配置行。表源：ConfigSource/Export/Herb.csv
    /// 草药是炼丹材料：秘境 Boss 必掉（Boss.herbDropId/herbDropCount），
    /// 炼丹按 Pill.herbId/herbCount 消耗；物品 ID 即草药 ID，与丹药共用同一个背包。
    /// </summary>
    [Serializable]
    public class HerbRow
    {
        public string id;
        public string name;
        public string desc;
    }

    /// <summary>一次秘境胜利的草药掉落（UI 结算弹窗用）。没掉时 Herb 为 null。</summary>
    public readonly struct HerbDrop
    {
        public HerbDrop(HerbRow herb, int count)
        {
            Herb = herb;
            Count = count;
        }

        public HerbRow Herb { get; }
        public int Count { get; }

        public bool HasDrop => Herb != null && Count > 0;
    }
}
