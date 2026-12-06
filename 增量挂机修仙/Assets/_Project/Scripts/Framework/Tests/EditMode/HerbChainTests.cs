using Game.Battle;
using Game.Core;
using Game.Data;
using Game.Framework.Numbers;
using Game.Framework.Stats;
using NUnit.Framework;

namespace Game.Framework.Tests
{
    /// <summary>
    /// 草药 × 秘境 × 炼丹闭环链路测试（07 清单任务 10）：
    /// 秘境 40% 概率掉草药进背包 → 草药不足炼丹拒绝且零净变化 → 足够则灵石/草药同扣 → 飞升清背包含草药。
    /// </summary>
    public class HerbChainTests
    {
        static GameSession NewSession() => GameSession.Create(TestConfigs.Load(), new GameSaveData());

        [Test]
        public void SecretVictory_DropsHerbIntoInventory()
        {
            var session = NewSession();
            var configs = TestConfigs.Load();
            session.Stats.All.GetOrCreate(StatIds.CombatPower)
                .AddModifier(StatModifier.FinalMultiply(1000, "test:boost"));

            BossRow boss = configs.Bosses.Get("boss_secret_01");
            Assert.That(boss.herbDropId, Is.Not.Empty, "一阶秘境应配置草药掉落");
            session.RandomSource = () => 0.0; // 0~40% = 草药

            BattleOutcome? outcome = session.ChallengeSecret(boss);
            Assert.That(outcome, Is.Not.Null);
            Assert.That(outcome.Value.Victory, Is.True);

            Assert.That(session.Inventory.Get(boss.herbDropId), Is.EqualTo(boss.herbDropCount));
            Assert.That(session.LastHerbDrop.HasDrop, Is.True);
            Assert.That(session.LastHerbDrop.Herb.id, Is.EqualTo(boss.herbDropId));
            Assert.That(session.LastHerbDrop.Count, Is.EqualTo(boss.herbDropCount));
        }

        [Test]
        public void Craft_InsufficientHerb_RejectsWithZeroNetChange()
        {
            var session = NewSession();
            session.Currencies.Set(CurrencyIds.SpiritStone, 1000);

            Assert.That(session.Pills.Craft("pill_juqi"), Is.False);
            Assert.That(session.Currencies.Get(CurrencyIds.SpiritStone).ToDouble(),
                Is.EqualTo(1000).Within(1e-6), "草药不足时灵石不能被扣");
            Assert.That(session.Pills.Count("pill_juqi"), Is.EqualTo(0));
            Assert.That(session.Inventory.Get("herb_juqi"), Is.EqualTo(0));
        }

        [Test]
        public void Craft_PartialHerb_RejectsWithoutTouchingStone()
        {
            var session = NewSession();
            session.Currencies.Set(CurrencyIds.SpiritStone, 1000);
            session.Inventory.TryAdd("herb_juqi", 1); // 配方要 2 株，只有 1 株

            Assert.That(session.Pills.Craft("pill_juqi"), Is.False);
            Assert.That(session.Currencies.Get(CurrencyIds.SpiritStone).ToDouble(), Is.EqualTo(1000).Within(1e-6));
            Assert.That(session.Inventory.Get("herb_juqi"), Is.EqualTo(1));
        }

        [Test]
        public void Craft_SufficientHerb_DeductsStoneAndHerbTogether()
        {
            var session = NewSession();
            session.Currencies.Set(CurrencyIds.SpiritStone, 1000);
            session.Inventory.TryAdd("herb_juqi", 3);

            Assert.That(session.Pills.Craft("pill_juqi"), Is.True);
            // 动态定价（P0-1）：炼气基础灵石秒产 0.5 × 120s = 60
            Assert.That(session.Currencies.Get(CurrencyIds.SpiritStone).ToDouble(), Is.EqualTo(940).Within(1e-6));
            Assert.That(session.Inventory.Get("herb_juqi"), Is.EqualTo(1));
            Assert.That(session.Pills.Count("pill_juqi"), Is.EqualTo(1));
        }

        [Test]
        public void Ascend_ClearsHerbsFromInventory()
        {
            var session = GameSession.Create(TestConfigs.Load(), new GameSaveData
            {
                run = new RunData
                {
                    realmId = "realm_05",
                    subLevel = 4,
                    peakCultivation = BigNumberSave.From(new BigNumber(1e9))
                }
            });
            session.Inventory.TryAdd("herb_juqi", 5);
            session.Inventory.TryAdd("herb_hundunlinggen", 2);

            session.Ascend();

            Assert.That(session.Inventory.Get("herb_juqi"), Is.Zero, "飞升清空背包含草药");
            Assert.That(session.Inventory.Get("herb_hundunlinggen"), Is.Zero);
        }
    }
}
