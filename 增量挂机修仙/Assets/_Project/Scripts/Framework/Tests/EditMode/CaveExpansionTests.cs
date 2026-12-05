using Game.Core;
using Game.Data;
using Game.Framework.Numbers;
using NUnit.Framework;

namespace Game.Framework.Tests
{
    /// <summary>
    /// 批次⑤ P1-1：洞府扩建——顺序购买、三选一效果、跨飞升保留、秘境次数加成。
    /// </summary>
    public class CaveExpansionTests
    {
        static GameSession NewSession() => GameSession.Create(TestConfigs.Load(), new GameSaveData());

        [Test]
        public void Expand_SequentialPurchases_DeductStoneAndAdvanceTier()
        {
            var session = NewSession();
            session.Currencies.Set(CurrencyIds.SpiritStone, 1_000_000);

            CaveExpansionRow first = session.CaveExpansionNext;
            Assert.That(first.id, Is.EqualTo("cave_exp_1"), "按表顺序从第一档开始");
            double firstCost = first.cost;

            Assert.That(session.TryExpandCave(), Is.True);
            Assert.That(session.CaveExpansionTier, Is.EqualTo(1));
            Assert.That(session.Currencies.Get(CurrencyIds.SpiritStone).ToDouble(),
                Is.EqualTo(1_000_000 - firstCost).Within(1e-6), "扩建扣灵石");

            Assert.That(session.CaveExpansionNext.id, Is.EqualTo("cave_exp_2"));
            Assert.That(session.ChooseCaveExpansion(1), Is.True);
            Assert.That(session.ChooseCaveExpansion(1), Is.False, "同一档不能重复选");

            // 灵石不足时扩建失败且零净变化
            session.Currencies.Set(CurrencyIds.SpiritStone, 10);
            int tierBefore = session.CaveExpansionTier;
            Assert.That(session.TryExpandCave(), Is.False);
            Assert.That(session.CaveExpansionTier, Is.EqualTo(tierBefore));
        }

        [Test]
        public void ChooseCultivation_RaisesCpsAndFeedsCombatPower()
        {
            var session = NewSession();
            session.Currencies.Set(CurrencyIds.SpiritStone, 1_000_000);
            double baseline = session.Stats.CultivationPerSec.ToDouble();

            session.TryExpandCave();
            session.ChooseCaveExpansion(CaveExpansionOptions.Cultivation);

            Assert.That(session.Stats.CultivationPerSec.ToDouble(),
                Is.EqualTo(baseline * 1.25).Within(1e-6), "灵脉扩容：秒产 +25%");
            Assert.That(session.Stats.CombatPower.ToDouble(),
                Is.EqualTo(baseline * 1.25 * 100).Within(1e-6), "秒产增益接进战力线（战力 = 秒产 × 100）");
        }

        [Test]
        public void ChooseCombatPower_RaisesPowerOnly()
        {
            var session = NewSession();
            session.Currencies.Set(CurrencyIds.SpiritStone, 1_000_000);
            double cpsBefore = session.Stats.CultivationPerSec.ToDouble();
            double powerBefore = session.Stats.CombatPower.ToDouble();

            session.TryExpandCave();
            session.ChooseCaveExpansion(CaveExpansionOptions.CombatPower);

            Assert.That(session.Stats.CultivationPerSec.ToDouble(), Is.EqualTo(cpsBefore).Within(1e-6));
            Assert.That(session.Stats.CombatPower.ToDouble(), Is.EqualTo(powerBefore * 1.25).Within(1e-6));
        }

        [Test]
        public void ChooseSecretAttempts_RaisesMaxAttempts()
        {
            var session = NewSession();
            session.Currencies.Set(CurrencyIds.SpiritStone, 1_000_000_000);
            int baseLimit = session.Secrets.MaxAttempts;

            for (int i = 0; i < 3; i++)
            {
                Assert.That(session.TryExpandCave(), Is.True);
                Assert.That(session.ChooseCaveExpansion(CaveExpansionOptions.SecretAttempts), Is.True);
            }

            Assert.That(session.Secrets.MaxAttempts, Is.EqualTo(baseLimit + 3), "每档秘境密道 +1 次上限");
            Assert.That(session.Secrets.AttemptsLeft, Is.EqualTo(baseLimit + 3));
        }

        [Test]
        public void Ascend_KeepsCaveExpansion()
        {
            var session = GameSession.Create(TestConfigs.Load(), new GameSaveData
            {
                run = new RunData
                {
                    realmId = "realm_05",
                    subLevel = 3,
                    peakCultivation = BigNumberSave.From(new BigNumber(1e9))
                }
            });
            session.Currencies.Set(CurrencyIds.SpiritStone, 1_000_000_000);
            session.TryExpandCave();
            session.ChooseCaveExpansion(CaveExpansionOptions.Cultivation);

            session.Ascend();

            Assert.That(session.CaveExpansionTier, Is.EqualTo(1), "扩建档数跨飞升保留");
            Assert.That(session.Save.meta.caveExpansionChoices.Count, Is.EqualTo(1));
            Assert.That(session.Stats.CultivationPerSec.ToDouble(), Is.EqualTo(1.25).Within(1e-6),
                "飞升后炼气 1/秒 × 洞府 1.25，增益仍生效");
        }

        [Test]
        public void OldSave_WithoutCaveFields_DefaultsToEmpty()
        {
            var save = new GameSaveData();
            Assert.That(save.meta.caveExpansionTier, Is.Zero);
            Assert.That(save.meta.caveExpansionChoices, Is.Empty);
        }
    }
}
