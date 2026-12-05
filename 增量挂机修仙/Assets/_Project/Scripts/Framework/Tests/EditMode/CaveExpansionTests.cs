using Game.Core;
using Game.Data;
using Game.Framework.Numbers;
using NUnit.Framework;

namespace Game.Framework.Tests
{
    /// <summary>
    /// 批次⑤ P1-1：洞府扩建——顺序购买、每档固定灵脉扩容 +20% 修为秒产、跨飞升保留。
    /// 2026-12-05 起取消三选一，旧存档按已建成档数统一折算（历史选择不再生效）。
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

            // 灵石不足时扩建失败且零净变化
            session.Currencies.Set(CurrencyIds.SpiritStone, 10);
            int tierBefore = session.CaveExpansionTier;
            Assert.That(session.TryExpandCave(), Is.False);
            Assert.That(session.CaveExpansionTier, Is.EqualTo(tierBefore));
        }

        [Test]
        public void Expand_GrantsFixedCultivationBonusAndFeedsCombatPower()
        {
            var session = NewSession();
            session.Currencies.Set(CurrencyIds.SpiritStone, 1_000_000);
            double baseline = session.Stats.CultivationPerSec.ToDouble();

            Assert.That(session.TryExpandCave(), Is.True);

            Assert.That(session.CaveCultivationBonusPercent, Is.EqualTo(0.2).Within(1e-9));
            Assert.That(session.Stats.CultivationPerSec.ToDouble(),
                Is.EqualTo(baseline * 1.2).Within(1e-6), "灵脉扩容：每档秒产 +20%");
            Assert.That(session.Stats.CombatPower.ToDouble(),
                Is.EqualTo(baseline * 1.2 * 100).Within(1e-6), "秒产增益接进战力线（战力 = 秒产 × 100）");
        }

        [Test]
        public void Expand_MultipleTiers_StackAdditively()
        {
            var session = NewSession();
            session.Currencies.Set(CurrencyIds.SpiritStone, 1_000_000_000);
            double baseline = session.Stats.CultivationPerSec.ToDouble();

            for (int i = 0; i < 3; i++)
            {
                Assert.That(session.TryExpandCave(), Is.True);
            }

            Assert.That(session.CaveExpansionTier, Is.EqualTo(3));
            Assert.That(session.CaveCultivationBonusPercent, Is.EqualTo(0.6).Within(1e-9), "三档叠成 +60%");
            Assert.That(session.Stats.CultivationPerSec.ToDouble(),
                Is.EqualTo(baseline * 1.6).Within(1e-6));
        }

        [Test]
        public void OldSave_ChoicesIgnored_FoldsByBuiltTier()
        {
            // 旧档：建成 2 档，历史选择是战力 + 秘境次数（旧规则），现在统一折算为两档灵脉扩容。
            var save = new GameSaveData();
            save.meta.caveExpansionTier = 2;
            save.meta.caveExpansionChoices.Add(2);
            save.meta.caveExpansionChoices.Add(3);

            var session = GameSession.Create(TestConfigs.Load(), save);
            int baseLimit = session.Configs.Settings.secretMaxAttempts;

            Assert.That(session.Stats.CultivationPerSec.ToDouble(), Is.EqualTo(1.4).Within(1e-6),
                "两档统一折算为 +40% 修为秒产");
            Assert.That(session.Secrets.MaxAttempts, Is.EqualTo(baseLimit), "旧「秘境密道」加成不再生效");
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

            session.Ascend();

            Assert.That(session.CaveExpansionTier, Is.EqualTo(1), "扩建档数跨飞升保留");
            Assert.That(session.Stats.CultivationPerSec.ToDouble(), Is.EqualTo(1.2).Within(1e-6),
                "飞升后炼气 1/秒 × 洞府 1.2，增益仍生效");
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
