using System;
using Game.Core;
using Game.Data;
using Game.Framework.Numbers;
using Game.Framework.Stats;
using NUnit.Framework;

namespace Game.Framework.Tests
{
    /// <summary>
    /// P0 批次（07 清单 §三）：
    /// P0-1 聚气丹动态定价（2 分钟灵石产出）+ 90s 服用冷却；
    /// P0-2 灵气余韵——大境界进阶瞬间秒产 ×2，15 分钟线性衰减回 ×1。
    /// </summary>
    public class P0BatchTests
    {
        static GameSession NewSession() => GameSession.Create(TestConfigs.Load(), new GameSaveData());

        // ---------------- P0-1 动态定价 ----------------

        [Test]
        public void Pill_DynamicPrice_ScalesWithStoneRate()
        {
            var session = NewSession();
            // 炼气基础灵石秒产 0.5 → 聚气丹 = 0.5 × 120 = 60
            Assert.That(session.Pills.GetCraftCost("pill_juqi").ToDouble(), Is.EqualTo(60).Within(1e-6));

            session.Stats.All.GetOrCreate(StatIds.SpiritStonePerSec)
                .AddModifier(StatModifier.Multiply(10, "test:rate"));

            Assert.That(session.Pills.GetCraftCost("pill_juqi").ToDouble(), Is.EqualTo(600).Within(1e-6),
                "动态价 = 当前灵石秒产 × costTimeSeconds");

            session.Currencies.Set(CurrencyIds.SpiritStone, 1000);
            session.Inventory.TryAdd("herb_juqi", 2);
            Assert.That(session.Pills.Craft("pill_juqi"), Is.True);
            Assert.That(session.Currencies.Get(CurrencyIds.SpiritStone).ToDouble(), Is.EqualTo(400).Within(1e-6),
                "扣费与显示同一个动态价");
        }

        [Test]
        public void Pill_DynamicPrice_FallsBackToFixedCost_WithoutResolver()
        {
            var session = NewSession();
            session.Pills.PriceResolver = null;

            Assert.That(session.Pills.GetCraftCost("pill_juqi").ToDouble(), Is.EqualTo(80).Within(1e-6),
                "未注入 resolver 时回退 Pill.cost 固定价");
        }

        [Test]
        public void Pill_FixedPricePills_IgnoreDynamicPricing()
        {
            var session = NewSession();
            session.Stats.All.GetOrCreate(StatIds.SpiritStonePerSec)
                .AddModifier(StatModifier.Multiply(10, "test:rate"));

            Assert.That(session.Pills.GetCraftCost("pill_jizhu").ToDouble(), Is.EqualTo(300).Within(1e-6),
                "costTimeSeconds=0 的丹药仍按固定价");
        }

        // ---------------- P0-1 服用冷却 ----------------

        [Test]
        public void Pill_UseCooldown_BlocksWithinWindow_AllowsAfter()
        {
            var session = NewSession();
            long ticks = 6_371_000_000_000_000_000;
            session.Pills.TicksSource = () => ticks;

            session.Currencies.Set(CurrencyIds.SpiritStone, 1000);
            session.Inventory.TryAdd("herb_juqi", 4);
            Assert.That(session.Pills.Craft("pill_juqi"), Is.True);
            Assert.That(session.Pills.Craft("pill_juqi"), Is.True);

            Assert.That(session.Pills.Use("pill_juqi"), Is.True, "首次服用成功");
            Assert.That(session.Pills.Use("pill_juqi"), Is.False, "90s 冷却内第二次服用应被挡");
            Assert.That(session.Pills.CooldownRemaining("pill_juqi"), Is.GreaterThan(0));

            ticks += (long)(89 * TimeSpan.TicksPerSecond);
            Assert.That(session.Pills.Use("pill_juqi"), Is.False, "冷却还剩 1 秒，仍要挡");

            ticks += 2 * TimeSpan.TicksPerSecond;
            Assert.That(session.Pills.Use("pill_juqi"), Is.True, "冷却结束后可再服用");
            Assert.That(session.Pills.Count("pill_juqi"), Is.Zero);
        }

        [Test]
        public void Pill_Cooldown_PersistsAcrossSaveRoundTrip()
        {
            var session = NewSession();
            long ticks = 6_371_000_000_000_000_000;
            session.Pills.TicksSource = () => ticks;

            session.Currencies.Set(CurrencyIds.SpiritStone, 1000);
            session.Inventory.TryAdd("herb_juqi", 4);
            session.Pills.Craft("pill_juqi");
            session.Pills.Craft("pill_juqi");
            Assert.That(session.Pills.Use("pill_juqi"), Is.True);

            var restored = GameSession.Create(TestConfigs.Load(), session.ExportSave());
            restored.Pills.TicksSource = () => ticks;

            Assert.That(restored.Pills.CooldownRemaining("pill_juqi"), Is.GreaterThan(0),
                "冷却持久化（批次④-N4）：重启后仍在冷却");
            Assert.That(restored.Pills.Use("pill_juqi"), Is.False, "重启不能清冷却刷服用");

            ticks += (long)(91 * TimeSpan.TicksPerSecond);
            Assert.That(restored.Pills.Use("pill_juqi"), Is.True, "冷却随绝对时间戳自然结束");
        }

        // ---------------- P0-2 灵气余韵 ----------------

        [Test]
        public void LingQiEcho_DoublesThenDecaysBackToBase()
        {
            var session = NewSession();
            double baseline = session.Stats.CultivationPerSec.ToDouble();

            session.ApplyLingQiEcho();
            Assert.That(session.Stats.CultivationPerSec.ToDouble(), Is.EqualTo(baseline * 2).Within(1e-6),
                "进阶瞬间秒产 ×2");

            session.Tick(16); // 跨过第一个 15s 重算档
            double expected = baseline * (1.0 + (900.0 - 16.0) / 900.0);
            Assert.That(session.Stats.CultivationPerSec.ToDouble(), Is.EqualTo(expected).Within(1e-6),
                "线性衰减：有效倍率 = 1 + 1 × 剩余/900");

            session.Tick(885); // 累计 901s，buff 到期
            Assert.That(session.Stats.CultivationPerSec.ToDouble(), Is.EqualTo(baseline).Within(1e-6),
                "15 分钟后衰减回基线");
        }

        [Test]
        public void LingQiEcho_TriggeredOnMajorRealmAdvance_Only()
        {
            var save = new GameSaveData();
            save.run.realmId = "realm_01";
            save.run.subLevel = 13; // 炼气满层
            save.run.cultivation = BigNumberSave.From(new BigNumber(5000)); // 够炼气门槛 + 筑基一层

            var session = GameSession.Create(TestConfigs.Load(), save);

            Assert.That(session.Realms.CurrentRealmId, Is.EqualTo("realm_02"), "读档消化进筑基");
            Assert.That(session.Stats.CultivationPerSec.ToDouble(), Is.EqualTo(8).Within(1e-6),
                "大境界进境瞬间：筑基基础 4/s × 灵气余韵 2 = 8");
        }

        [Test]
        public void LingQiEcho_DoesNotLeakIntoCombatPower()
        {
            var session = NewSession();
            double powerBefore = session.Stats.CombatPower.ToDouble();

            session.ApplyLingQiEcho();

            Assert.That(session.Stats.CultivationPerSec.ToDouble(), Is.EqualTo(2.0).Within(1e-6));
            Assert.That(session.Stats.CombatPower.ToDouble(), Is.EqualTo(powerBefore).Within(1e-6),
                "秒产 buff 不外溢到战力（与 M1 约束一致）");
        }
    }
}
