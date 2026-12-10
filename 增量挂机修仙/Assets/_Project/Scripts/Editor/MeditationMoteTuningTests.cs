using Game.UI;
using NUnit.Framework;
using UnityEngine;

namespace Game.Editor
{
    /// <summary>
    /// 打坐金尘粒子回归自检（unity-tweak 验收探针）：
    /// 常量回退、生成区不越人物轮廓、参数正交、预设红线（预设必须重新打开开关）。
    /// </summary>
    public class MeditationMoteTuningTests
    {
        MeditationMoteTuning.Resolved _r = new MeditationMoteTuning.Resolved();

        [Test]
        public void Defaults_MatchDeliveredPreset()
        {
            var t = ScriptableObject.CreateInstance<MeditationMoteTuning>();
            Assert.That(t.enabled, Is.True, "交付定档默认开启");
            Assert.That(t.stoneEnabled, Is.True, "灵石蓝尘交付定档默认开启");
            Assert.That(t.density, Is.EqualTo(1f));
            Assert.That(t.stoneDensity, Is.EqualTo(0.5f));
            Assert.That(t.size, Is.EqualTo(1f));
            Assert.That(t.lifetime, Is.EqualTo(1f));
            Assert.That(t.vanishAboveHead, Is.EqualTo(80f));
            Assert.That(t.tapBurstDensity, Is.EqualTo(3f), "点击期密度爆发 3 倍");
            Assert.That(t.settleDelay, Is.EqualTo(5f), "停手后爆发汇聚维持 5 秒");
            Object.DestroyImmediate(t);
        }

        [Test]
        public void Resolve_SpawnZones_StayBesideFigure()
        {
            // 人物 bbox（设计坐标）：x∈[116,965]；生成带必须落在人物轮廓两侧，不许粒子从躯干正中生成
            var t = ScriptableObject.CreateInstance<MeditationMoteTuning>();
            t.Resolve(_r);
            Assert.That(_r.spawnLMax, Is.LessThanOrEqualTo(340f), "左带不应越过人物左侧轮廓内缘");
            Assert.That(_r.spawnRMin, Is.GreaterThanOrEqualTo(740f), "右带不应越过人物右侧轮廓内缘");
            Assert.That(_r.spawnYMax, Is.GreaterThan(_r.headTopY), "生成高度必须低于头顶（从下方升起）");
            Assert.That(_r.spawnYMin, Is.LessThan(1160f + 1f), "生成上缘不超过手部高度太多");
            Object.DestroyImmediate(t);
        }

        [Test]
        public void Resolve_DensityOnly_IsOrthogonal()
        {
            var t = ScriptableObject.CreateInstance<MeditationMoteTuning>();
            t.Resolve(_r);
            float size0 = _r.baseSize[0], dur0 = _r.baseDuration[0], peak0 = _r.peakAlpha[0];
            float stoneSize0 = _r.baseSize[2], stoneDur0 = _r.baseDuration[2];
            float lmin = _r.spawnLMin, lmax = _r.spawnLMax, y0 = _r.spawnYMin;

            t.density = 2.5f;
            t.Resolve(_r);
            Assert.That(_r.baseSize[0], Is.EqualTo(size0), "改密度不应影响尺寸");
            Assert.That(_r.baseDuration[0], Is.EqualTo(dur0), "改密度不应影响寿命");
            Assert.That(_r.peakAlpha[0], Is.EqualTo(peak0), "改密度不应影响亮度");
            Assert.That(_r.baseSize[2], Is.EqualTo(stoneSize0), "改金尘密度不应影响灵石尘尺寸");
            Assert.That(_r.baseDuration[2], Is.EqualTo(stoneDur0), "改金尘密度不应影响灵石尘寿命");
            Assert.That(_r.spawnLMin, Is.EqualTo(lmin), "改密度不应影响生成区");
            Assert.That(_r.spawnLMax, Is.EqualTo(lmax));
            Assert.That(_r.spawnYMin, Is.EqualTo(y0));
            Assert.That(_r.interval[0], Is.LessThan(0.34f / 2.5f + 0.0001f), "密度提高应加快生成间隔");
            Assert.That(_r.interval[2], Is.EqualTo(0.62f / 0.5f).Within(0.0001f), "灵石尘间隔不受金尘密度影响");
            Object.DestroyImmediate(t);
        }

        [Test]
        public void Resolve_StoneLayer_MatchesDeliveredDefaults()
        {
            // 灵石蓝尘（层 2）交付定档：基准 13px / 4.8s / 0.62s 间隔，蓝色偏冷
            var t = ScriptableObject.CreateInstance<MeditationMoteTuning>();
            t.Resolve(_r);
            Assert.That(_r.stoneEnabled, Is.True);
            Assert.That(_r.baseSize[2], Is.EqualTo(13f * 1.25f).Within(0.0001f), "基准 13px × 默认尺寸倍率 1.25（2026-11-27 用户调大）");
            Assert.That(_r.baseDuration[2], Is.EqualTo(4.8f).Within(0.0001f));
            Assert.That(_r.interval[2], Is.EqualTo(0.62f / 0.5f).Within(0.0001f), "默认密度 0.5 → 间隔 1.24s");
            Assert.That(_r.color[2].b, Is.GreaterThan(_r.color[2].r + 0.2f), "灵石尘必须是蓝色系（B 通道显著高于 R）");
            Object.DestroyImmediate(t);
        }

        [Test]
        public void Presets_ReopenLayerSwitches()
        {
            // 红线探针：先关掉两层开关，再点每个预设——预设必须显式重新打开开关
            var t = ScriptableObject.CreateInstance<MeditationMoteTuning>();
            string[] presets = { "默认·淡雅", "浓郁灵气", "稀疏清冷" };
            foreach (string p in presets)
            {
                t.enabled = false;
                t.sparklesEnabled = false;
                t.stoneEnabled = false;
                MeditationMoteTuning.ApplyPreset(t, p);
                Assert.That(t.enabled, Is.True, $"预设「{p}」必须重新打开总开关");
                Assert.That(t.sparklesEnabled, Is.True, $"预设「{p}」必须重新打开星尘开关");
                Assert.That(t.stoneEnabled, Is.True, $"预设「{p}」必须重新打开灵石尘开关");
            }
            Object.DestroyImmediate(t);
        }

        [Test]
        public void ResolveForRealm_RatesMapToIntervalsAndStayWithinBudget()
        {
            var t = ScriptableObject.CreateInstance<MeditationMoteTuning>();
            var tiers = ScriptableObject.CreateInstance<MeditationMoteRealmTiers>();
            float[] gold = { 1f, 1.5f, 2f, 2.5f, 3.5f, 4f, 5f, 5.5f };
            float[] stone = { 1f, 1.2f, 1.5f, 1.7f, 2f, 2.5f, 2.7f, 3f };
            for (int i = 0; i < MeditationMoteRealmTiers.TierCount; i++)
            {
                var tier = tiers.Get(i + 1);
                Assert.That(tier.goldPerSecond, Is.EqualTo(gold[i]), $"第 {i + 1} 境金尘速率");
                Assert.That(tier.stonePerSecond, Is.EqualTo(stone[i]), $"第 {i + 1} 境灵石尘速率");

                t.ResolveForRealm(_r, tier.goldPerSecond, tier.stonePerSecond,
                    tier.goldPerSecond * tiers.sparkleRatio, tier.lifetimeScale);
                Assert.That(_r.interval[0], Is.EqualTo(1f / gold[i]).Within(0.0001f), $"第 {i + 1} 境金尘间隔");
                Assert.That(_r.interval[2], Is.EqualTo(1f / stone[i]).Within(0.0001f), $"第 {i + 1} 境灵石尘间隔");

                float alive = gold[i] * _r.baseDuration[0]
                            + gold[i] * tiers.sparkleRatio * _r.baseDuration[1]
                            + stone[i] * _r.baseDuration[2];
                Assert.That(alive, Is.LessThanOrEqualTo(24f),
                    $"第 {i + 1} 境期望同屏不超池预算（实际 {alive:F2}）");
            }
            Object.DestroyImmediate(tiers);
            Object.DestroyImmediate(t);
        }

        [Test]
        public void Resolve_SemanticTrajectory_EqualsDeliveredConstants()
        {
            // 常量回退链：档案缺省字段（=CreateInstance 默认）经 Resolve 后 = 交付定档内联值
            var t = ScriptableObject.CreateInstance<MeditationMoteTuning>();
            t.Resolve(_r);
            Assert.That(_r.spawnLMin, Is.EqualTo(100f));
            Assert.That(_r.spawnLMax, Is.EqualTo(330f));
            Assert.That(_r.spawnRMin, Is.EqualTo(750f));
            Assert.That(_r.spawnRMax, Is.EqualTo(980f));
            Assert.That(_r.spawnYMin, Is.EqualTo(960f));
            Assert.That(_r.spawnYMax, Is.EqualTo(1160f));
            Assert.That(_r.headTopY, Is.EqualTo(640f));
            Assert.That(_r.fadeIn, Is.EqualTo(0.12f).Within(0.0001f));
            Assert.That(_r.fadeOut, Is.EqualTo(0.3f).Within(0.0001f));
            Assert.That(_r.maxAlive, Is.EqualTo(24));
            Object.DestroyImmediate(t);
        }
    }
}
