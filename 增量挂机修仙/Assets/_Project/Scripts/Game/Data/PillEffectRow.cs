using System;

namespace Game.Data
{
    /// <summary>
    /// 丹药效果行（Pill 的 1:N 子表）。表源：ConfigSource/Export/PillEffect.csv
    ///
    /// 一味丹药可以挂多条效果，服用时每条效果各占一个「pill:&lt;statId&gt;」槽位：
    /// 同属性后吃覆盖先吃，不同属性并存（混沌丹就是四槽同时生效）。
    /// </summary>
    [Serializable]
    public class PillEffectRow
    {
        public string id;
        public string pillId;
        public string statId;
        public double effectValue;

        /// <summary>1=加值 2=百分比 3=乘法 4=最终乘法。</summary>
        public int effectKind;
    }

    /// <summary>
    /// 丹药材料行（Pill 的 1:N 子表）。表源：ConfigSource/Export/PillIngredient.csv
    ///
    /// 炼制一次需要表内每条材料各消耗 count 个；同一种草药出现多行时按总和校验与扣除。
    /// </summary>
    [Serializable]
    public class PillIngredientRow
    {
        public string id;
        public string pillId;
        public string herbId;
        public int count;
    }
}
