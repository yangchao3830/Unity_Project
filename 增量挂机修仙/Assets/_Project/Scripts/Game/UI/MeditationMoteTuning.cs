using UnityEngine;

namespace Game.UI
{
    /// <summary>
    /// 打坐金尘粒子参数档案（unity-tweak 第 1 层：唯一事实源）。
    /// 默认字段值 = 交付定档；档案缺失时运行时用 CreateInstance 的默认值兜底（常量回退）。
    /// 尺寸/数量/寿命均为倍率，基准值在 MeditationMoteTuning.Resolve 里注释标明。
    /// </summary>
    [CreateAssetMenu(fileName = "MeditationMoteTuning", menuName = "Game/Meditation Mote Tuning")]
    public class MeditationMoteTuning : ScriptableObject
    {
        // ==================== 语义区：金尘主体层（用户直接感知的结果量） ====================
        [Header("金尘主体（周身升起飘向头顶的光尘）")]
        [Tooltip("金尘总开关")] public bool enabled = true;
        [Range(0f, 3f), Tooltip("密度倍率：0 不生成，1 交付定档，3 很密")] public float density = 1f;
        [Range(0.3f, 3f), Tooltip("尺寸倍率")] public float size = 1f;
        [Range(0.2f, 2f), Tooltip("亮度倍率（透明度峰值）")] public float brightness = 1f;
        [Range(0.4f, 2.5f), Tooltip("飞行时长倍率：越大飘得越慢")] public float lifetime = 1f;
        [Tooltip("金尘颜色（乘在白色光点贴图上）")] public Color color = new Color(1f, 0.78f, 0.35f, 1f);

        // ==================== 语义区：星尘细节层 ====================
        [Header("星尘细节（更小更快的微光，让金尘不死板）")]
        [Tooltip("星尘总开关")] public bool sparklesEnabled = true;
        [Range(0f, 3f), Tooltip("星尘密度倍率")] public float sparklesDensity = 0.7f;
        [Range(0.3f, 3f), Tooltip("星尘尺寸倍率")] public float sparklesSize = 0.55f;
        [Range(0.2f, 2f), Tooltip("星尘亮度倍率")] public float sparklesBrightness = 1.1f;
        [Range(0.4f, 2.5f), Tooltip("星尘飞行时长倍率")] public float sparklesLifetime = 0.7f;
        [Tooltip("星尘颜色")] public Color sparklesColor = new Color(1f, 0.92f, 0.62f, 1f);

        // ==================== 语义区：灵石尘层（蓝色，代表灵石增长） ====================
        [Header("灵石蓝尘（蓝色灵气，代表灵石增长）")]
        [Tooltip("灵石尘总开关")] public bool stoneEnabled = true;
        [Range(0f, 3f), Tooltip("灵石尘密度倍率")] public float stoneDensity = 0.5f;
        [Range(0.3f, 3f), Tooltip("灵石尘尺寸倍率")] public float stoneSize = 1.25f;
        [Range(0.2f, 2f), Tooltip("灵石尘亮度倍率")] public float stoneBrightness = 1f;
        [Range(0.4f, 2.5f), Tooltip("灵石尘飞行时长倍率")] public float stoneLifetime = 1f;
        [Tooltip("灵石尘颜色（与顶栏灵石数值的蓝色呼应）")] public Color stoneColor = new Color(0.52f, 0.78f, 1f, 1f);

        // ==================== 语义区：轨迹形状 ====================
        [Header("轨迹（生成在周身、消失在头顶上方）")]
        [Range(0f, 300f), Tooltip("消失点在头顶上方的偏移（设计像素）：0 头顶即散，300 飞得更高才散")]
        public float vanishAboveHead = 80f;
        [Range(0f, 1f), Tooltip("飘向头顶的汇聚程度：0 原地直上，1 全部聚到头顶正上方")]
        public float converge = 0.25f;
        [Range(0f, 1f), Tooltip("左右摆动幅度：0 直线上升，1 摆动最明显")]
        public float sway = 0.5f;

        // ==================== 语义区：点击汇聚与飞入 ====================
        [Header("点击汇聚与飞入（点击时爆发汇聚到飘字，直接飞入顶部徽章累计）")]
        [Range(1f, 6f), Tooltip("点击期密度倍率：点击停止前金/蓝粒子生成速度倍增")]
        public float tapBurstDensity = 3f;
        [Range(2f, 15f), Tooltip("停止点击后维持爆发汇聚的时长（秒）；期间在飞粒子直接飞入徽章，之后恢复常态飘散")]
        public float settleDelay = 5f;

        // ==================== 内参区（默认不生效，仅超专业档接管） ====================
        [Header("专家 · 手动接管（勾选后下面这组才生效，语义轨迹字段失效）")]
        [Tooltip("勾选后由下方原始内参决定生成区/淡入淡出/摆动/上限")]
        public bool expertOverride = false;
        [Tooltip("左侧生成带 x 最小值（设计像素）")] public float rawSpawnLeftMin = 100f;
        [Tooltip("左侧生成带 x 最大值")] public float rawSpawnLeftMax = 330f;
        [Tooltip("右侧生成带 x 最小值")] public float rawSpawnRightMin = 750f;
        [Tooltip("右侧生成带 x 最大值")] public float rawSpawnRightMax = 980f;
        [Tooltip("生成高度下缘 y（设计像素，越大越靠下）")] public float rawSpawnYMin = 960f;
        [Tooltip("生成高度上缘 y")] public float rawSpawnYMax = 1160f;
        [Tooltip("头顶 y（设计像素）")] public float rawHeadTopY = 640f;
        [Tooltip("淡入占比（相对全程）")] public float rawFadeIn = 0.12f;
        [Tooltip("淡出占比（相对全程）")] public float rawFadeOut = 0.3f;
        [Tooltip("全程摆动周数")] public float rawWobbleCycles = 1.6f;
        [Tooltip("同屏粒子上限（金尘+星尘）")] public int rawMaxAlive = 24;

        /// <summary>Resolve 产物：生命周期边界求值一次，之后每帧只读这份快照。</summary>
        public class Resolved
        {
            public bool enabled;
            public bool sparklesEnabled;
            public bool stoneEnabled;
            public float headTopY, vanishAboveHead, converge, sway;
            public float spawnLMin, spawnLMax, spawnRMin, spawnRMax, spawnYMin, spawnYMax;
            public float fadeIn, fadeOut, wobbleCycles;
            public int maxAlive;
            public float tapBurstDensity;
            public float settleDelay;
            // 层参数（0=金尘 1=星尘 2=灵石尘）：间隔(秒)/基准尺寸px/基准时长s/峰值亮度系数/颜色
            public readonly float[] interval = new float[3];
            public readonly float[] baseSize = new float[3];
            public readonly float[] baseDuration = new float[3];
            public readonly float[] peakAlpha = new float[3];
            public readonly Color[] color = new Color[3];
        }

        // ---- 唯一推导入口：语义量 → 驱动量（运行时 / 面板展示 / 自检都调这里）----
        /// <summary>基准值（交付定档，代码内联）：金尘 16px / 5.5s / 每 0.34s 一粒；星尘 9px / 3.6s / 每 0.52s 一粒；灵石尘 13px / 4.8s / 每 0.62s 一粒。</summary>
        public void Resolve(Resolved r)
        {
            r.enabled = enabled;
            r.sparklesEnabled = sparklesEnabled;
            r.stoneEnabled = stoneEnabled;
            r.vanishAboveHead = Mathf.Clamp(vanishAboveHead, 0f, 300f);
            r.converge = Mathf.Clamp01(converge);
            r.sway = Mathf.Clamp01(sway);
            r.tapBurstDensity = Mathf.Clamp(tapBurstDensity, 1f, 6f);
            r.settleDelay = Mathf.Clamp(settleDelay, 2f, 15f);

            if (expertOverride)
            {
                r.spawnLMin = rawSpawnLeftMin; r.spawnLMax = Mathf.Max(rawSpawnLeftMin, rawSpawnLeftMax);
                r.spawnRMin = rawSpawnRightMin; r.spawnRMax = Mathf.Max(rawSpawnRightMin, rawSpawnRightMax);
                r.spawnYMin = Mathf.Min(rawSpawnYMin, rawSpawnYMax); r.spawnYMax = Mathf.Max(rawSpawnYMin, rawSpawnYMax);
                r.headTopY = rawHeadTopY;
                r.fadeIn = Mathf.Clamp01(rawFadeIn);
                r.fadeOut = Mathf.Clamp01(rawFadeOut);
                r.wobbleCycles = Mathf.Max(0.2f, rawWobbleCycles);
                r.maxAlive = Mathf.Clamp(rawMaxAlive, 1, 64);
            }
            else
            {
                // 交付定档生成区：人物 bbox x∈[116,965] y∈[634,1353]（USS 实测），
                // 手部高度约 y≈1150，头顶发髻约 y≈640 → 周身两侧、手以上生成，头顶上方消失。
                r.spawnLMin = 100f; r.spawnLMax = 330f;
                r.spawnRMin = 750f; r.spawnRMax = 980f;
                r.spawnYMin = 960f; r.spawnYMax = 1160f;
                r.headTopY = 640f;
                r.fadeIn = 0.12f;
                r.fadeOut = 0.3f;
                r.wobbleCycles = 1.6f;
                r.maxAlive = 24;
            }

            // 金尘（层 0）基准：16px / 5.5s / 0.34s 间隔 / 峰值透明度 0.55~0.9
            r.interval[0] = 0.34f / Mathf.Max(0.001f, density);
            r.baseSize[0] = 16f * Mathf.Clamp(size, 0.3f, 3f);
            r.baseDuration[0] = 5.5f * Mathf.Clamp(lifetime, 0.4f, 2.5f);
            r.peakAlpha[0] = 0.72f * Mathf.Clamp(brightness, 0.2f, 2f);
            r.color[0] = color;
            // 星尘（层 1）基准：9px / 3.6s / 0.52s 间隔 / 峰值 0.79
            r.interval[1] = 0.52f / Mathf.Max(0.001f, sparklesDensity);
            r.baseSize[1] = 9f * Mathf.Clamp(sparklesSize, 0.3f, 3f);
            r.baseDuration[1] = 3.6f * Mathf.Clamp(sparklesLifetime, 0.4f, 2.5f);
            r.peakAlpha[1] = 0.72f * Mathf.Clamp(sparklesBrightness, 0.2f, 2f);
            r.color[1] = sparklesColor;
            // 灵石尘（层 2）基准：13px / 4.8s / 0.62s 间隔 / 峰值 0.72——比金尘略小略稀，冷暖双色错落
            r.interval[2] = 0.62f / Mathf.Max(0.001f, stoneDensity);
            r.baseSize[2] = 13f * Mathf.Clamp(stoneSize, 0.3f, 3f);
            r.baseDuration[2] = 4.8f * Mathf.Clamp(stoneLifetime, 0.4f, 2.5f);
            r.peakAlpha[2] = 0.72f * Mathf.Clamp(stoneBrightness, 0.2f, 2f);
            r.color[2] = stoneColor;
        }

        /// <summary>
        /// 在 Resolve 基础上按大境界档位覆盖三层生成速率与寿命。
        /// 速率直接换算成间隔（1/速率），不再经过 density 倍率；
        /// 寿命直接按基准 × 档位倍率求值，不受风格预设的 lifetime 倍率干扰。
        /// 尺寸/亮度/颜色/轨迹仍沿用 Resolve 的档案值。
        /// </summary>
        public void ResolveForRealm(Resolved r, float goldPerSecond, float stonePerSecond,
            float sparklePerSecond, float lifetimeScale)
        {
            Resolve(r);
            if (goldPerSecond <= 0f) return;
            float scale = Mathf.Clamp(lifetimeScale, 0.4f, 2.5f);
            r.interval[0] = 1f / Mathf.Max(0.001f, goldPerSecond);
            r.interval[1] = 1f / Mathf.Max(0.001f, sparklePerSecond);
            r.interval[2] = 1f / Mathf.Max(0.001f, stonePerSecond);
            // 基准寿命：金尘 5.5s / 星尘 3.6s×0.7 / 灵石尘 4.8s（与 Resolve 注释一致）
            r.baseDuration[0] = 5.5f * scale;
            r.baseDuration[1] = 3.6f * 0.7f * scale;
            r.baseDuration[2] = 4.8f * scale;
        }

        /// <summary>风格预设：从交付定档出发覆盖差异项，预设显式打开两层开关（预设不承载关闭语义）。</summary>
        public static void ApplyPreset(MeditationMoteTuning t, string preset)
        {
            // 先回到交付定档，再覆盖差异项（避免残留上一个预设的脏值）
            var def = CreateInstance<MeditationMoteTuning>();
            CopyStatics(def, t);
            DestroyImmediate(def);

            t.enabled = true;
            t.sparklesEnabled = true;
            t.stoneEnabled = true;
            switch (preset)
            {
                case "浓郁灵气":
                    t.density = 1.8f; t.size = 1.25f; t.brightness = 1.2f; t.lifetime = 1.15f;
                    t.sparklesDensity = 1.4f; t.sparklesBrightness = 1.25f; t.converge = 0.35f;
                    t.stoneDensity = 0.9f; t.stoneBrightness = 1.15f;
                    break;
                case "稀疏清冷":
                    t.density = 0.45f; t.size = 0.85f; t.brightness = 0.8f; t.lifetime = 1.1f;
                    t.sparklesDensity = 0.3f; t.sparklesBrightness = 0.9f; t.sway = 0.7f;
                    t.color = new Color(0.85f, 0.92f, 1f); t.sparklesColor = new Color(0.95f, 0.97f, 1f);
                    t.stoneDensity = 0.3f; t.stoneColor = new Color(0.62f, 0.85f, 1f);
                    break;
                // "默认·淡雅" = 交付定档本身
            }
        }

        /// <summary>把 src 的当前值拷到 dst（含运行时引用安全：不共享 Color 等值类型以外的东西）。</summary>
        public static void CopyStatics(MeditationMoteTuning src, MeditationMoteTuning dst)
        {
            dst.enabled = src.enabled;
            dst.density = src.density; dst.size = src.size; dst.brightness = src.brightness;
            dst.lifetime = src.lifetime; dst.color = src.color;
            dst.sparklesEnabled = src.sparklesEnabled;
            dst.sparklesDensity = src.sparklesDensity; dst.sparklesSize = src.sparklesSize;
            dst.sparklesBrightness = src.sparklesBrightness; dst.sparklesLifetime = src.sparklesLifetime;
            dst.sparklesColor = src.sparklesColor;
            dst.stoneEnabled = src.stoneEnabled;
            dst.stoneDensity = src.stoneDensity; dst.stoneSize = src.stoneSize;
            dst.stoneBrightness = src.stoneBrightness; dst.stoneLifetime = src.stoneLifetime;
            dst.stoneColor = src.stoneColor;
            dst.vanishAboveHead = src.vanishAboveHead; dst.converge = src.converge; dst.sway = src.sway;
            dst.tapBurstDensity = src.tapBurstDensity; dst.settleDelay = src.settleDelay;
            dst.expertOverride = src.expertOverride;
            dst.rawSpawnLeftMin = src.rawSpawnLeftMin; dst.rawSpawnLeftMax = src.rawSpawnLeftMax;
            dst.rawSpawnRightMin = src.rawSpawnRightMin; dst.rawSpawnRightMax = src.rawSpawnRightMax;
            dst.rawSpawnYMin = src.rawSpawnYMin; dst.rawSpawnYMax = src.rawSpawnYMax;
            dst.rawHeadTopY = src.rawHeadTopY;
            dst.rawFadeIn = src.rawFadeIn; dst.rawFadeOut = src.rawFadeOut;
            dst.rawWobbleCycles = src.rawWobbleCycles; dst.rawMaxAlive = src.rawMaxAlive;
        }
    }
}
