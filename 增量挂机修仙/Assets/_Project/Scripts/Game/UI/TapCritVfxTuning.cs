using UnityEngine;

namespace Game.UI
{
    /// <summary>
    /// 点击暴击特效参数档案（unity-tweak 第 1 层：唯一事实源）。
    /// 默认字段值 = 交付定档；档案缺失时运行时用 CreateInstance 的默认值兜底（常量回退）。
    /// 语义区只放用户能直接感知的结果量（半径/时长/粗细/数量/颜色/震动强度），
    /// 火花飞散倍率、缓动指数、同屏池上限等内参收在「专家接管」之后。
    /// </summary>
    [CreateAssetMenu(fileName = "TapCritVfxTuning", menuName = "Game/Tap Crit Vfx Tuning")]
    public class TapCritVfxTuning : ScriptableObject
    {
        // ==================== 语义区：普通点击（点击处小涟漪） ====================
        [Header("普通点击（点击位置的小涟漪，与暴击形成强弱对比）")]
        [Tooltip("普通点击特效总开关（关＝点击处不再出涟漪，暴击爆发不受影响）")]
        public bool tapEnabled = true;
        [Range(20f, 240f), Tooltip("涟漪扩散到的半径（设计像素）")]
        public float tapRadius = 78f;
        [Range(0.15f, 1.2f), Tooltip("涟漪从出现到消散的时长（秒）")]
        public float tapSeconds = 0.42f;
        [Range(1f, 12f), Tooltip("涟漪圆环粗细（像素）")]
        public float tapWidth = 2f;
        [Range(0f, 2f), Tooltip("涟漪亮度倍率（透明度峰值）")]
        public float tapBrightness = 0.85f;
        [Tooltip("涟漪颜色（默认淡金，克制不抢暴击的戏）")]
        public Color tapColor = new Color(1f, 0.93f, 0.74f, 1f);
        [Range(0, 12), Tooltip("点击处溅出的小光点数量（0＝只有圆环）")]
        public int tapSparkCount = 3;

        // ==================== 语义区：暴击爆发（人物中心） ====================
        [Header("暴击爆发（人物中心的金色冲击环 + 光晕 + 火花）")]
        [Tooltip("暴击特效总开关（关＝暴击只剩飘字与文字提示）")]
        public bool critEnabled = true;
        [Range(80f, 520f), Tooltip("冲击环扩散到的半径（设计像素）")]
        public float critRadius = 300f;
        [Range(0.2f, 1.5f), Tooltip("冲击环从出现到消散的时长（秒）")]
        public float critSeconds = 0.62f;
        [Range(2f, 30f), Tooltip("冲击环粗细（像素）：越粗越有份量")]
        public float critRingWidth = 9f;
        [Range(0f, 2f), Tooltip("冲击环与光晕的亮度倍率")]
        public float critBrightness = 1f;
        [Tooltip("暴击主色（默认金；修为暴击用它）")]
        public Color critColor = new Color(1f, 0.78f, 0.3f, 1f);
        [Range(0f, 2.5f), Tooltip("中心光晕大小 = 冲击半径 × 该倍率（0＝不要光晕）")]
        public float critGlowScale = 1.25f;
        [Range(0.1f, 1.2f), Tooltip("中心光晕持续时间（秒）：通常比冲击环短，闪一下就散")]
        public float critGlowSeconds = 0.45f;
        [Range(0, 40), Tooltip("向四周飞散的火花数量")]
        public int critSparkCount = 14;
        [Range(4f, 48f), Tooltip("单颗火花尺寸（像素）")]
        public float critSparkSize = 16f;
        [Range(0.15f, 1.2f), Tooltip("火花飞散时长（秒）")]
        public float critSparkSeconds = 0.55f;
        [Tooltip("灵石暴击色（默认蓝；与金环叠加即「双暴」）")]
        public Color stoneCritColor = new Color(0.52f, 0.78f, 1f, 1f);

        // ==================== 语义区：震屏 ====================
        [Header("震屏（仅暴击触发，普通点击不震）")]
        [Tooltip("震屏总开关")]
        public bool shakeEnabled = true;
        [Range(0f, 40f), Tooltip("震屏最大位移（像素）：0＝不晃")]
        public float shakeStrength = 14f;
        [Range(0.05f, 0.6f), Tooltip("震屏持续时长（秒）")]
        public float shakeSeconds = 0.24f;
        [Range(5f, 60f), Tooltip("震屏频率（次/秒）：越高越抖、越低越晃")]
        public float shakeFrequency = 26f;

        // ==================== 语义区：飘字（点击收益的大数字） ====================
        [Header("飘字（点击屏幕的 +修为 / +灵石 大数字）")]
        [Tooltip("飘字动效总开关（关＝文字照常显示，但不弹、不浮、不淡出）")]
        public bool labelEnabled = true;
        [Range(32f, 84f), Tooltip("数值字号（设计像素，1080 宽参考基准）：越大越醒目")]
        public float labelFontSize = 56f;
        [Range(0.3f, 0.7f), Tooltip("单位字号 = 数值字号 × 该倍率（数值大、单位小，拉开主次）")]
        public float labelUnitScale = 0.43f;
        [Range(0f, 40f), Tooltip("上浮距离（像素）：每次点击从下方顶入，再缓缓升到目标高度")]
        public float labelRisePx = 18f;
        [Range(0.05f, 0.4f), Tooltip("入场回弹时长（秒）：由小放大到峰值再收回 1.0")]
        public float labelEnterSeconds = 0.14f;
        [Range(1f, 2.5f), Tooltip("普通点击的入场放大峰值（每次点击都有回弹，不再只有暴击才有）")]
        public float labelEnterScale = 1.08f;
        [Range(0.3f, 2f), Tooltip("驻留时长（秒）：到点开始淡出并隐藏")]
        public float labelHoldSeconds = 0.9f;
        [Range(0.05f, 0.6f), Tooltip("淡出时长（秒）：驻留末尾渐隐，避免硬切消失")]
        public float labelFadeSeconds = 0.22f;

        // ==================== 语义区：飘字暴击弹出 ====================
        [Header("飘字放大弹出（仅暴击，强化暴击与非暴击的区别）")]
        [Tooltip("飘字弹出开关")]
        public bool labelPopEnabled = true;
        [Range(1f, 2.5f), Tooltip("暴击时飘字瞬间放大到的倍率")]
        public float labelPopScale = 1.5f;
        [Range(0.05f, 0.5f), Tooltip("放大的回弹时长（秒）")]
        public float labelPopSeconds = 0.16f;

        // ==================== 语义区：高频连点保护 ====================
        [Header("高频连点保护")]
        [Range(0.02f, 0.4f), Tooltip("两次普通涟漪的最小间隔（秒）：连点过快时只保留部分涟漪，避免元素堆叠")]
        public float minInterval = 0.05f;

        // ==================== 内参区（默认不生效，仅超专业档接管） ====================
        [Header("专家 · 手动接管（勾选后这组才生效，语义推导失效）")]
        [Tooltip("勾选后由下方原始内参决定火花飞散距离/缓动/池上限")]
        public bool expertOverride = false;
        [Tooltip("火花飞散距离 = 冲击半径 × 该倍率")]
        public float rawSparkReach = 0.85f;
        [Tooltip("圆环扩散缓动指数：越大越「先快后慢」")]
        public float rawRingEase = 2.2f;
        [Tooltip("火花飞散缓动指数")]
        public float rawSparkEase = 1.6f;
        [Tooltip("同屏圆环上限（普通涟漪与暴击环共池）")]
        public int rawPoolRings = 10;
        [Tooltip("同屏光晕上限")]
        public int rawPoolGlows = 8;
        [Tooltip("同屏火花上限")]
        public int rawPoolSparks = 48;

        /// <summary>Resolve 产物：生命周期边界求值一次，之后每帧只读这份快照。</summary>
        public class Resolved
        {
            public bool tapEnabled, critEnabled, shakeEnabled, labelPopEnabled;
            public float tapRadius, tapSeconds, tapWidth, tapBrightness;
            public Color tapColor;
            public int tapSparkCount;

            public float critRadius, critSeconds, critRingWidth, critBrightness;
            public Color critColor, stoneCritColor;
            public float critGlowRadius, critGlowSeconds;
            public int critSparkCount;
            public float critSparkSize, critSparkSeconds, critSparkDistance;

            public float shakeStrength, shakeSeconds, shakeFrequency;
            public bool labelEnabled;
            public float labelFontSize, labelUnitFontSize, labelRisePx;
            public float labelEnterSeconds, labelEnterScale;
            public float labelHoldSeconds, labelFadeSeconds, labelAnchorOffset;
            public float labelPopScale, labelPopSeconds, minInterval;
            public float ringEase, sparkEase;
            public int poolRings, poolGlows, poolSparks;
        }

        // ---- 唯一推导入口：语义量 → 驱动量（运行时 / 面板展示 / 自检都调这里）----
        /// <summary>基准（交付定档）：普通涟漪 78px/0.42s/2px；暴击 300px/0.62s/9px/14 火花；震屏 14px/0.24s/26Hz。</summary>
        public void Resolve(Resolved r)
        {
            r.tapEnabled = tapEnabled;
            r.tapRadius = Mathf.Clamp(tapRadius, 20f, 240f);
            r.tapSeconds = Mathf.Clamp(tapSeconds, 0.15f, 1.2f);
            r.tapWidth = Mathf.Clamp(tapWidth, 1f, 12f);
            r.tapBrightness = Mathf.Clamp(tapBrightness, 0f, 2f);
            r.tapColor = tapColor;
            r.tapSparkCount = Mathf.Clamp(tapSparkCount, 0, 12);

            r.critEnabled = critEnabled;
            r.critRadius = Mathf.Clamp(critRadius, 80f, 520f);
            r.critSeconds = Mathf.Clamp(critSeconds, 0.2f, 1.5f);
            r.critRingWidth = Mathf.Clamp(critRingWidth, 2f, 30f);
            r.critBrightness = Mathf.Clamp(critBrightness, 0f, 2f);
            r.critColor = critColor;
            r.stoneCritColor = stoneCritColor;
            r.critGlowRadius = r.critRadius * Mathf.Clamp(critGlowScale, 0f, 2.5f);
            r.critGlowSeconds = Mathf.Clamp(critGlowSeconds, 0.1f, 1.2f);
            r.critSparkCount = Mathf.Clamp(critSparkCount, 0, 40);
            r.critSparkSize = Mathf.Clamp(critSparkSize, 4f, 48f);
            r.critSparkSeconds = Mathf.Clamp(critSparkSeconds, 0.15f, 1.2f);

            r.shakeEnabled = shakeEnabled && shakeStrength > 0f;
            r.shakeStrength = Mathf.Clamp(shakeStrength, 0f, 40f);
            r.shakeSeconds = Mathf.Clamp(shakeSeconds, 0.05f, 0.6f);
            r.shakeFrequency = Mathf.Clamp(shakeFrequency, 5f, 60f);

            r.labelEnabled = labelEnabled;
            r.labelFontSize = Mathf.Clamp(labelFontSize, 32f, 84f);
            r.labelUnitFontSize = r.labelFontSize * Mathf.Clamp(labelUnitScale, 0.3f, 0.7f);
            r.labelRisePx = Mathf.Clamp(labelRisePx, 0f, 40f);
            r.labelEnterSeconds = Mathf.Clamp(labelEnterSeconds, 0.05f, 0.4f);
            r.labelEnterScale = Mathf.Clamp(labelEnterScale, 1f, 2.5f);
            r.labelHoldSeconds = Mathf.Clamp(labelHoldSeconds, 0.3f, 2f);
            r.labelFadeSeconds = Mathf.Min(Mathf.Clamp(labelFadeSeconds, 0.05f, 0.6f), r.labelHoldSeconds * 0.8f);
            // 汇聚点要落在「连击提示」与飘字之间的空隙：抬半个字高即可，抬太多会穿过上方那行文字
            r.labelAnchorOffset = r.labelRisePx + r.labelFontSize * 0.45f;
            r.labelPopEnabled = labelPopEnabled;
            r.labelPopScale = Mathf.Clamp(labelPopScale, 1f, 2.5f);
            r.labelPopSeconds = Mathf.Clamp(labelPopSeconds, 0.05f, 0.5f);
            r.minInterval = Mathf.Clamp(minInterval, 0.02f, 0.4f);

            if (expertOverride)
            {
                r.sparkEase = Mathf.Clamp(rawSparkEase, 0.6f, 4f);
                r.critSparkDistance = r.critRadius * Mathf.Clamp(rawSparkReach, 0.2f, 1.6f);
                r.ringEase = Mathf.Clamp(rawRingEase, 0.8f, 5f);
                r.poolRings = Mathf.Clamp(rawPoolRings, 2, 32);
                r.poolGlows = Mathf.Clamp(rawPoolGlows, 2, 24);
                r.poolSparks = Mathf.Clamp(rawPoolSparks, 0, 128);
            }
            else
            {
                // 交付定档推导：火花最远飞到冲击半径的 0.85 倍，圆环先快后慢，池量按「一轮暴击 + 数次连点」留余量
                r.sparkEase = 1.6f;
                r.critSparkDistance = r.critRadius * 0.85f;
                r.ringEase = 2.2f;
                r.poolRings = 10;
                r.poolGlows = 8;
                r.poolSparks = 48;
            }
        }

        /// <summary>风格预设：从交付定档出发覆盖差异项；预设显式打开各开关（预设不承载关闭语义）。</summary>
        public static void ApplyPreset(TapCritVfxTuning t, string preset)
        {
            var def = CreateInstance<TapCritVfxTuning>();
            CopyStatics(def, t);
            DestroyImmediate(def);

            t.tapEnabled = true;
            t.critEnabled = true;
            t.shakeEnabled = true;
            t.labelPopEnabled = true;
            switch (preset)
            {
                case "金光澎湃":
                    t.tapRadius = 118f; t.tapWidth = 4f; t.tapBrightness = 1f; t.tapSparkCount = 6;
                    t.critRadius = 420f; t.critSeconds = 0.85f; t.critRingWidth = 16f;
                    t.critGlowScale = 1.5f; t.critSparkCount = 26; t.critSparkSize = 20f;
                    t.shakeStrength = 22f; t.shakeSeconds = 0.3f; t.labelPopScale = 1.75f;
                    t.labelFontSize = 62f; t.labelEnterScale = 1.12f; t.labelRisePx = 22f;
                    break;
                case "极简涟漪":
                    t.tapRadius = 56f; t.tapWidth = 2f; t.tapBrightness = 0.7f; t.tapSparkCount = 0;
                    t.critRadius = 200f; t.critSeconds = 0.45f; t.critRingWidth = 6f;
                    t.critGlowScale = 0.7f; t.critSparkCount = 6; t.critSparkSize = 12f;
                    t.shakeStrength = 0f; t.labelPopScale = 1.25f;
                    t.labelFontSize = 48f; t.labelEnterScale = 1.04f; t.labelRisePx = 12f;
                    break;
                // "默认·克制" = 交付定档本身
            }
        }

        /// <summary>把 src 的当前值拷到 dst（恢复出厂/预设基底用）。</summary>
        public static void CopyStatics(TapCritVfxTuning src, TapCritVfxTuning dst)
        {
            dst.tapEnabled = src.tapEnabled;
            dst.tapRadius = src.tapRadius; dst.tapSeconds = src.tapSeconds;
            dst.tapWidth = src.tapWidth; dst.tapBrightness = src.tapBrightness;
            dst.tapColor = src.tapColor; dst.tapSparkCount = src.tapSparkCount;

            dst.critEnabled = src.critEnabled;
            dst.critRadius = src.critRadius; dst.critSeconds = src.critSeconds;
            dst.critRingWidth = src.critRingWidth; dst.critBrightness = src.critBrightness;
            dst.critColor = src.critColor; dst.stoneCritColor = src.stoneCritColor;
            dst.critGlowScale = src.critGlowScale; dst.critGlowSeconds = src.critGlowSeconds;
            dst.critSparkCount = src.critSparkCount; dst.critSparkSize = src.critSparkSize;
            dst.critSparkSeconds = src.critSparkSeconds;

            dst.shakeEnabled = src.shakeEnabled;
            dst.shakeStrength = src.shakeStrength; dst.shakeSeconds = src.shakeSeconds;
            dst.shakeFrequency = src.shakeFrequency;

            dst.labelEnabled = src.labelEnabled;
            dst.labelFontSize = src.labelFontSize; dst.labelUnitScale = src.labelUnitScale;
            dst.labelRisePx = src.labelRisePx;
            dst.labelEnterSeconds = src.labelEnterSeconds; dst.labelEnterScale = src.labelEnterScale;
            dst.labelHoldSeconds = src.labelHoldSeconds; dst.labelFadeSeconds = src.labelFadeSeconds;

            dst.labelPopEnabled = src.labelPopEnabled;
            dst.labelPopScale = src.labelPopScale; dst.labelPopSeconds = src.labelPopSeconds;

            dst.minInterval = src.minInterval;

            dst.expertOverride = src.expertOverride;
            dst.rawSparkReach = src.rawSparkReach; dst.rawRingEase = src.rawRingEase;
            dst.rawSparkEase = src.rawSparkEase;
            dst.rawPoolRings = src.rawPoolRings; dst.rawPoolGlows = src.rawPoolGlows;
            dst.rawPoolSparks = src.rawPoolSparks;
        }
    }
}
