using System;
using Game.Framework.Numbers;
using Game.Framework.Stats;
using NUnit.Framework;

namespace Game.Framework.Tests
{
    /// <summary>
    /// 属性系统测试。守三条底线：
    /// 1. 四个乘区的作用顺序固定，不能被后续改动调换；
    /// 2. 按来源移除后数值必须精确回落到应有值；
    /// 3. 大数基础值参与运算后精度不丢。
    /// </summary>
    public class StatTests
    {
        const double Tolerance = 1e-9;

        static void AssertValue(Stat stat, double expected, double tolerance = Tolerance)
        {
            double got = stat.Value.ToDouble();
            double rel = Math.Abs(expected) > 1e-12
                ? Math.Abs(got - expected) / Math.Abs(expected)
                : Math.Abs(got - expected);
            Assert.That(rel, Is.LessThan(tolerance), $"{stat.Id} 期望 {expected}，实际 {got}");
        }

        [Test]
        public void NoModifiers_ReturnsBaseValue()
        {
            var stat = new Stat("CultivationPerSec", 10);
            AssertValue(stat, 10);
        }

        [Test]
        public void AddValue_IsSummed()
        {
            var stat = new Stat("CultivationPerSec", 10);
            stat.AddModifier(StatModifier.Add(5));
            stat.AddModifier(StatModifier.Add(2.5));

            AssertValue(stat, 17.5);
        }

        [Test]
        public void AddPercent_StacksAdditively()
        {
            // 多个百分比来源先求和，再整体乘：1 + 0.2 + 0.3 = 1.5
            var stat = new Stat("CultivationPerSec", 100);
            stat.AddModifier(StatModifier.AddPercent(0.2));
            stat.AddModifier(StatModifier.AddPercent(0.3));

            AssertValue(stat, 150);
        }

        [Test]
        public void Multiply_StacksMultiplicatively()
        {
            // 乘法区各来源相乘：100 × 2 × 3 = 600
            var stat = new Stat("CultivationPerSec", 100);
            stat.AddModifier(StatModifier.Multiply(2));
            stat.AddModifier(StatModifier.Multiply(3));

            AssertValue(stat, 600);
        }

        [Test]
        public void FinalMultiply_AppliesAfterMultiply()
        {
            var stat = new Stat("CultivationPerSec", 100);
            stat.AddModifier(StatModifier.Multiply(2));
            stat.AddModifier(StatModifier.FinalMultiply(1.5));

            AssertValue(stat, 300);
        }

        [Test]
        public void MixedFormula_AppliesInFixedOrder()
        {
            // (100 + 50) × (1 + 0.2 + 0.3) × 2 × 1.5 = 675
            var stat = new Stat("CultivationPerSec", 100);
            stat.AddModifier(StatModifier.Add(50, "聚灵阵"));
            stat.AddModifier(StatModifier.AddPercent(0.2, "功法"));
            stat.AddModifier(StatModifier.AddPercent(0.3, "境界"));
            stat.AddModifier(StatModifier.Multiply(2, "法宝"));
            stat.AddModifier(StatModifier.FinalMultiply(1.5, "天赋"));

            AssertValue(stat, 675);
        }

        [Test]
        public void ChangingBase_InvalidatesCache()
        {
            // Value 有脏标记缓存，改基础值必须让缓存失效，否则界面永远不更新
            var stat = new Stat("CultivationPerSec", 10);
            stat.AddModifier(StatModifier.AddPercent(0.5));
            AssertValue(stat, 15);

            stat.BaseValue = 20;
            AssertValue(stat, 30);
        }

        [Test]
        public void RemoveModifiersFromSource_RestoresValue()
        {
            // 功法升级时「先清旧等级、再注册新等级」，靠的就是按来源移除
            var stat = new Stat("CultivationPerSec", 100);
            stat.AddModifier(StatModifier.AddPercent(0.5, "功法:聚灵阵"));
            stat.AddModifier(StatModifier.AddPercent(1.0, "功法:聚灵阵"));
            AssertValue(stat, 250);

            int removed = stat.RemoveModifiersFromSource("功法:聚灵阵");

            Assert.That(removed, Is.EqualTo(2));
            AssertValue(stat, 100);
        }

        [Test]
        public void RemoveModifiersFromSource_DoesNotTouchOtherSources()
        {
            var stat = new Stat("CultivationPerSec", 100);
            stat.AddModifier(StatModifier.AddPercent(0.5, "功法"));
            stat.AddModifier(StatModifier.AddPercent(1.0, "法宝"));

            stat.RemoveModifiersFromSource("功法");

            AssertValue(stat, 200);
        }

        [Test]
        public void RemoveUnknownSource_ReturnsZero()
        {
            var stat = new Stat("CultivationPerSec", 100);
            stat.AddModifier(StatModifier.AddPercent(0.5, "功法"));

            Assert.That(stat.RemoveModifiersFromSource("不存在"), Is.EqualTo(0));
            AssertValue(stat, 150);
        }

        [Test]
        public void ClearModifiers_ResetsToBase()
        {
            var stat = new Stat("CultivationPerSec", 100);
            stat.AddModifier(StatModifier.Add(50));
            stat.AddModifier(StatModifier.Multiply(2));

            stat.ClearModifiers();

            Assert.That(stat.ModifierCount, Is.EqualTo(0));
            AssertValue(stat, 100);
        }

        [Test]
        public void ZeroBase_WithAddValue_ProducesPositiveValue()
        {
            // 新系统刚解锁时基础值常常是 0，加成必须能看到效果
            var stat = new Stat("ArtifactBonus");
            stat.AddModifier(StatModifier.Add(12.5));

            AssertValue(stat, 12.5);
        }

        [Test]
        public void NegativePercent_ReducesValue()
        {
            var stat = new Stat("CultivationPerSec", 100);
            stat.AddModifier(StatModifier.AddPercent(-0.5));

            AssertValue(stat, 50);
        }

        [Test]
        public void LargeMagnitude_StaysPrecise()
        {
            // 1e100 × 2 必须精确落在 mantissa=2、exp=100，不能被 double 溢出
            var stat = new Stat("CultivationPerSec", new BigNumber(1.0, 100));
            stat.AddModifier(StatModifier.Multiply(2));

            Assert.That(stat.Value.Exponent, Is.EqualTo(100));
            Assert.That(stat.Value.Mantissa, Is.EqualTo(2.0).Within(1e-9));
        }

        [Test]
        public void InvalidModifierValue_Throws()
        {
            // NaN/Infinity 一旦进入属性系统会一路污染存档，必须在构造时拦住
            Assert.Throws<ArgumentException>(() => StatModifier.Multiply(double.NaN));
            Assert.Throws<ArgumentException>(() => StatModifier.Add(double.PositiveInfinity));
        }

        [Test]
        public void StatCollection_GetOrCreate_ReturnsSameInstance()
        {
            var collection = new StatCollection();
            var first = collection.GetOrCreate("CultivationPerSec", 10);
            var second = collection.GetOrCreate("CultivationPerSec", 999);

            Assert.That(second, Is.SameAs(first));
            Assert.That(collection.Count, Is.EqualTo(1));
            Assert.That(second.BaseValue.ToDouble(), Is.EqualTo(10).Within(1e-9));
        }

        [Test]
        public void StatCollection_TryGet_MissingReturnsFalse()
        {
            var collection = new StatCollection();
            Assert.That(collection.TryGet("Missing", out _), Is.False);
        }

        [Test]
        public void StatCollection_ClearAllModifiers_ResetsAllStats()
        {
            // 飞升重置时统一清修饰器，避免逐个系统手写清理逻辑漏掉
            var collection = new StatCollection();
            var cultivation = collection.GetOrCreate("CultivationPerSec", 100);
            var spiritStone = collection.GetOrCreate("SpiritStonePerSec", 50);
            cultivation.AddModifier(StatModifier.AddPercent(1.0));
            spiritStone.AddModifier(StatModifier.AddPercent(1.0));

            collection.ClearAllModifiers();

            AssertValue(cultivation, 100);
            AssertValue(spiritStone, 50);
        }
    }
}
