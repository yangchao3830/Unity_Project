using System;
using System.Collections.Generic;
using Game.Framework.Core;
using Game.Framework.Numbers;
using Game.Framework.Systems;
using NUnit.Framework;

namespace Game.Framework.Tests
{
    /// <summary>货币系统测试：增减、扣费校验、余额不为负、事件广播。</summary>
    public class CurrencySystemTests
    {
        static (CurrencySystem system, List<CurrencyChanged> received) Create()
        {
            var bus = new EventBus();
            var received = new List<CurrencyChanged>();
            bus.Subscribe<CurrencyChanged>(received.Add);
            return (new CurrencySystem(bus), received);
        }

        [Test]
        public void Get_UnknownCurrency_ReturnsZero()
        {
            var (system, _) = Create();
            Assert.That(system.Get("spirit_stone").IsZero, Is.True);
        }

        [Test]
        public void Add_IncreasesAndPublishes()
        {
            var (system, received) = Create();

            system.Add("spirit_stone", 100);

            Assert.That(system.Get("spirit_stone").ToDouble(), Is.EqualTo(100).Within(1e-9));
            Assert.That(received.Count, Is.EqualTo(1));
            Assert.That(received[0].CurrencyId, Is.EqualTo("spirit_stone"));
            Assert.That(received[0].Delta.ToDouble(), Is.EqualTo(100).Within(1e-9));
        }

        [Test]
        public void Add_Negative_Throws()
        {
            // 扣钱必须走 TrySpend，否则余额校验会被绕过
            var (system, _) = Create();
            system.Add("spirit_stone", 100);

            Assert.Throws<ArgumentOutOfRangeException>(() => system.Add("spirit_stone", -10));
        }

        [Test]
        public void Add_Zero_DoesNotPublish()
        {
            var (system, received) = Create();
            system.Set("spirit_stone", 100);
            received.Clear();

            system.Add("spirit_stone", BigNumber.Zero);

            Assert.That(received, Is.Empty);
        }

        [Test]
        public void TrySpend_Insufficient_ReturnsFalseAndKeepsBalance()
        {
            var (system, _) = Create();
            system.Add("spirit_stone", 50);

            Assert.That(system.TrySpend("spirit_stone", 100), Is.False);
            Assert.That(system.Get("spirit_stone").ToDouble(), Is.EqualTo(50).Within(1e-9));
        }

        [Test]
        public void TrySpend_Sufficient_DeductsAndPublishesNegativeDelta()
        {
            var (system, received) = Create();
            system.Add("spirit_stone", 100);
            received.Clear();

            Assert.That(system.TrySpend("spirit_stone", 30), Is.True);
            Assert.That(system.Get("spirit_stone").ToDouble(), Is.EqualTo(70).Within(1e-9));
            Assert.That(received[0].Delta.ToDouble(), Is.EqualTo(-30).Within(1e-9));
        }

        [Test]
        public void Spend_ThrowsWhenInsufficient()
        {
            var (system, _) = Create();
            Assert.Throws<InvalidOperationException>(() => system.Spend("spirit_stone", 1));
        }

        [Test]
        public void Set_Negative_Throws()
        {
            var (system, _) = Create();
            Assert.Throws<ArgumentOutOfRangeException>(() => system.Set("spirit_stone", -1));
        }

        [Test]
        public void LargeAmounts_StayPrecise()
        {
            // 灵石后期会到 1e50 以上，货币层必须撑得住
            var (system, _) = Create();
            system.Add("spirit_stone", new BigNumber(1.0, 50));

            Assert.That(system.CanAfford("spirit_stone", new BigNumber(9.0, 49)), Is.True);
        }
    }

    /// <summary>升级系统测试：花费曲线、扣费、满级、事件。</summary>
    public class UpgradeSystemTests
    {
        const string Currency = "spirit_stone";

        static (UpgradeSystem upgrades, CurrencySystem currencies, List<UpgradeCompleted> events) Create(int maxLevel = 10)
        {
            var bus = new EventBus();
            var currencies = new CurrencySystem(bus);
            var upgrades = new UpgradeSystem(currencies, bus);
            var events = new List<UpgradeCompleted>();
            bus.Subscribe<UpgradeCompleted>(events.Add);

            upgrades.AddDefinition(new UpgradeDefinition("juling", Currency, baseCost: 100, costGrowth: 1.5, maxLevel: maxLevel));
            return (upgrades, currencies, events);
        }

        [Test]
        public void Cost_FollowsExponentialCurve()
        {
            var (upgrades, _, _) = Create();

            Assert.That(upgrades.GetNextCost("juling").ToDouble(), Is.EqualTo(100).Within(1e-6), "0 级 → 1 级花费");
            upgrades.SetLevel("juling", 1);
            Assert.That(upgrades.GetNextCost("juling").ToDouble(), Is.EqualTo(150).Within(1e-6));
            upgrades.SetLevel("juling", 2);
            Assert.That(upgrades.GetNextCost("juling").ToDouble(), Is.EqualTo(225).Within(1e-6));
        }

        [Test]
        public void TryUpgrade_SpendsAndIncrementsLevel()
        {
            var (upgrades, currencies, events) = Create();
            currencies.Add(Currency, 1000);

            Assert.That(upgrades.TryUpgrade("juling", out int level), Is.True);

            Assert.That(level, Is.EqualTo(1));
            Assert.That(upgrades.GetLevel("juling"), Is.EqualTo(1));
            Assert.That(currencies.Get(Currency).ToDouble(), Is.EqualTo(900).Within(1e-6));
            Assert.That(events.Count, Is.EqualTo(1));
            Assert.That(events[0].UpgradeId, Is.EqualTo("juling"));
        }

        [Test]
        public void TryUpgrade_InsufficientFunds_NoSideEffect()
        {
            var (upgrades, currencies, events) = Create();
            currencies.Add(Currency, 50);

            Assert.That(upgrades.TryUpgrade("juling"), Is.False);
            Assert.That(upgrades.GetLevel("juling"), Is.EqualTo(0));
            Assert.That(currencies.Get(Currency).ToDouble(), Is.EqualTo(50).Within(1e-6));
            Assert.That(events, Is.Empty);
        }

        [Test]
        public void TryUpgrade_AtMaxLevel_ReturnsFalse()
        {
            var (upgrades, currencies, _) = Create(maxLevel: 1);
            currencies.Add(Currency, 100000);
            Assert.That(upgrades.TryUpgrade("juling"), Is.True);

            Assert.That(upgrades.IsMaxLevel("juling"), Is.True);
            Assert.That(upgrades.TryUpgrade("juling"), Is.False);
            Assert.That(upgrades.GetNextCost("juling").IsZero, Is.True);
        }

        [Test]
        public void SetLevel_ClampsToMaxLevel()
        {
            var (upgrades, _, _) = Create(maxLevel: 3);
            upgrades.SetLevel("juling", 99);

            Assert.That(upgrades.GetLevel("juling"), Is.EqualTo(3));
        }

        [Test]
        public void UnknownUpgrade_Throws()
        {
            var (upgrades, _, _) = Create();
            Assert.Throws<KeyNotFoundException>(() => upgrades.TryUpgrade("not_exist"));
        }

        [Test]
        public void DuplicateDefinition_Throws()
        {
            var (upgrades, _, _) = Create();
            Assert.Throws<InvalidOperationException>(() =>
                upgrades.AddDefinition(new UpgradeDefinition("juling", Currency, 100, 1.5)));
        }

        [Test]
        public void HighLevelCost_DoesNotOverflow()
        {
            // 高等级时 double 幂会溢出，必须走大数幂
            var bus = new EventBus();
            var currencies = new CurrencySystem(bus);
            var upgrades = new UpgradeSystem(currencies, bus);
            upgrades.AddDefinition(new UpgradeDefinition("deep", Currency, baseCost: 10, costGrowth: 3.0, maxLevel: 1000));
            upgrades.SetLevel("deep", 500);

            Assert.That(double.IsInfinity(upgrades.GetNextCost("deep").ToDouble()), Is.False);
            Assert.That(upgrades.GetNextCost("deep").Exponent, Is.GreaterThan(200));
        }
    }

    /// <summary>解锁系统测试：条件轮询、只广播一次、手动解锁、重置。</summary>
    public class UnlockSystemTests
    {
        static (UnlockSystem unlocks, List<FeatureUnlocked> events) Create()
        {
            var bus = new EventBus();
            var events = new List<FeatureUnlocked>();
            bus.Subscribe<FeatureUnlocked>(events.Add);
            return (new UnlockSystem(bus), events);
        }

        [Test]
        public void UnregisteredFeature_IsLocked()
        {
            var (unlocks, _) = Create();
            Assert.That(unlocks.IsUnlocked("dongfu"), Is.False);
        }

        [Test]
        public void ConditionMet_UnlocksOnRefresh()
        {
            var (unlocks, events) = Create();
            int realmOrder = 1;
            unlocks.Register("dongfu", () => realmOrder >= 2, "洞府");

            Assert.That(unlocks.Refresh(), Is.EqualTo(0));

            realmOrder = 2;
            Assert.That(unlocks.Refresh(), Is.EqualTo(1));
            Assert.That(unlocks.IsUnlocked("dongfu"), Is.True);
            Assert.That(events.Count, Is.EqualTo(1));
            Assert.That(events[0].DisplayName, Is.EqualTo("洞府"));
        }

        [Test]
        public void Refresh_DoesNotRepublishForAlreadyUnlocked()
        {
            var (unlocks, events) = Create();
            unlocks.Register("dongfu", () => true);

            unlocks.Refresh();
            unlocks.Refresh();

            Assert.That(events.Count, Is.EqualTo(1), "同一次解锁只能广播一次，否则会重复弹提示");
        }

        [Test]
        public void ThrowingCondition_IsTreatedAsLocked()
        {
            // 条件函数写错不能拖垮整轮检查
            var (unlocks, _) = Create();
            unlocks.Register("broken", () => throw new InvalidOperationException("条件异常"));
            unlocks.Register("ok", () => true);

            Assert.DoesNotThrow(() => unlocks.Refresh());
            Assert.That(unlocks.IsUnlocked("ok"), Is.True);
            Assert.That(unlocks.IsUnlocked("broken"), Is.False);
        }

        [Test]
        public void ManualFeature_RequiresExplicitUnlock()
        {
            var (unlocks, events) = Create();
            unlocks.RegisterManual("story_first", "初入仙途");

            Assert.That(unlocks.Refresh(), Is.EqualTo(0), "手动解锁的功能不会被轮询解开");

            unlocks.Unlock("story_first");

            Assert.That(unlocks.IsUnlocked("story_first"), Is.True);
            Assert.That(events.Count, Is.EqualTo(1));
        }

        [Test]
        public void Reset_LocksEverythingAgain()
        {
            // 飞升重置后功能要重新走解锁流程
            var (unlocks, _) = Create();
            unlocks.Register("dongfu", () => true);
            unlocks.Refresh();

            unlocks.Reset();

            Assert.That(unlocks.IsUnlocked("dongfu"), Is.False);
            Assert.That(unlocks.GetUnlockedIds(), Is.Empty);
        }

        [Test]
        public void DuplicateRegister_Throws()
        {
            var (unlocks, _) = Create();
            unlocks.Register("dongfu", () => false);
            Assert.Throws<InvalidOperationException>(() => unlocks.Register("dongfu", () => true));
        }

        [Test]
        public void Unlock_UnknownFeature_Throws()
        {
            var (unlocks, _) = Create();
            Assert.Throws<KeyNotFoundException>(() => unlocks.Unlock("nope"));
        }
    }
}
