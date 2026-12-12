using System.Collections.Generic;
using Game.Core;
using Game.Data;
using Game.Framework.Core;
using Game.Framework.Numbers;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

namespace Game.Framework.Tests
{
    /// <summary>
    /// 奇遇系统：计时触发、随机挑选、境界门槛、冷却、事件广播。
    /// 随机源用固定种子，保证测试可复现。
    /// </summary>
    public class EncounterSystemTests
    {
        const string TideId = "enc_lingqi_tide";
        const string StoneId = "enc_stone_rain";
        const string SecretGateId = "enc_secret_gate";

        sealed class Fixture
        {
            public GameConfigs Configs;
            public GameSaveData Save;
            public RealmSystem Realms;
            public EventBus Events;
            public EncounterSystem Encounters;
            public List<EncounterOffered> Received = new List<EncounterOffered>();
        }

        static Fixture Create(int seed = 12345)
        {
            var configs = TestConfigs.Load();
            var save = new GameSaveData();
            var realms = new RealmSystem(configs, save.run);
            var events = new EventBus();

            var fixture = new Fixture
            {
                Configs = configs,
                Save = save,
                Realms = realms,
                Events = events,
                Encounters = new EncounterSystem(configs, realms, events, new System.Random(seed), save.run)
            };

            events.Subscribe<EncounterOffered>(fixture.Received.Add);
            return fixture;
        }

        static EncounterRow Row(Fixture f, string id) => f.Configs.Encounters.Get(id);

        [Test]
        public void NewSystem_HasNoPending()
        {
            Fixture f = Create();
            Assert.That(f.Encounters.HasPending, Is.False);
            Assert.That(f.Encounters.Pending, Is.Null);
        }

        [Test]
        public void Tick_BeforeInterval_DoesNotOffer()
        {
            Fixture f = Create();

            f.Encounters.Tick(f.Encounters.Interval - 1);

            Assert.That(f.Encounters.HasPending, Is.False);
            Assert.That(f.Received, Is.Empty);
        }

        [Test]
        public void Tick_ReachesInterval_OffersOneEncounter()
        {
            Fixture f = Create();

            f.Encounters.Tick(f.Encounters.Interval);

            Assert.That(f.Encounters.HasPending, Is.True);
            Assert.That(f.Received.Count, Is.EqualTo(1));
            Assert.That(f.Encounters.Pending.id, Is.EqualTo(f.Received[0].Row.id));
        }

        [Test]
        public void Tick_WhilePending_DoesNotOfferSecond()
        {
            Fixture f = Create();
            f.Encounters.Tick(f.Encounters.Interval);

            f.Encounters.Tick(f.Encounters.Interval * 3);

            Assert.That(f.Encounters.HasPending, Is.True);
            Assert.That(f.Received.Count, Is.EqualTo(1), "一次只给一条，等玩家处理完");
        }

        [Test]
        public void Tick_OnlyPicksUnlockedEncounters()
        {
            Fixture f = Create();

            int unlockedAtFirstRealm = 0;
            foreach (EncounterRow row in f.Configs.Encounters.Rows)
            {
                if (f.Encounters.IsUnlocked(row)) unlockedAtFirstRealm++;
            }

            // 炼气期（第 1 重）：境界专属池——只有炼气池（min=max=1）可抽
            for (int i = 0; i < 20; i++)
            {
                f.Encounters.Tick(f.Encounters.Interval);
                if (f.Encounters.HasPending)
                {
                    Assert.That(f.Encounters.Pending.minRealmOrder, Is.LessThanOrEqualTo(1));
                    Assert.That(f.Encounters.Pending.id, Is.Not.EqualTo(SecretGateId));
                }
                f.Encounters.Consume();
                f.Encounters.Tick(f.Encounters.ManualCooldownSeconds);
            }

            f.Encounters.Tick(1000); // 把所有条目冷却走完，只看解锁条件
            Assert.That(f.Encounters.AvailableCount, Is.EqualTo(unlockedAtFirstRealm));
        }

        [Test]
        public void TryTrigger_Manual_StartsManualCooldown()
        {
            Fixture f = Create();

            Assert.That(f.Encounters.TryTrigger(StoneId), Is.True);
            Assert.That(f.Encounters.HasPending, Is.True);
            Assert.That(f.Encounters.SecondsToManual, Is.EqualTo(f.Encounters.ManualCooldownSeconds).Within(1e-6),
                "手动感应要进冷却，防止反复点");

            f.Encounters.Consume();
            Assert.That(f.Encounters.TryTrigger(TideId), Is.False, "手动冷却没结束不能再感应");

            f.Encounters.Tick(f.Encounters.ManualCooldownSeconds + 1);
            Assert.That(f.Encounters.TryTrigger(TideId), Is.True);
        }

        [Test]
        public void TryTrigger_LockedRealm_ReturnsFalse()
        {
            Fixture f = Create();

            Assert.That(f.Encounters.TryTrigger(SecretGateId), Is.False);
            Assert.That(f.Encounters.HasPending, Is.False);
        }

        [Test]
        public void TryTrigger_UnlocksWithRealmOrder()
        {
            Fixture f = Create();
            f.Realms.SetRealm("realm_05");

            Assert.That(f.Encounters.TryTrigger(SecretGateId), Is.True);
        }

        [Test]
        public void TryTriggerRandom_OffersFromCurrentPool_AndStartsManualCooldown()
        {
            Fixture f = Create();

            Assert.That(f.Encounters.TryTriggerRandom(), Is.True);
            Assert.That(f.Encounters.HasPending, Is.True, "随机感应必须抛出一条机缘");
            Assert.That(f.Encounters.IsUnlocked(f.Encounters.Pending), Is.True, "只抽当前境界池");
            Assert.That(f.Encounters.SecondsToManual, Is.EqualTo(f.Encounters.ManualCooldownSeconds).Within(1e-6),
                "随机感应同样要吃手动冷却");

            f.Encounters.Consume();
            Assert.That(f.Encounters.TryTriggerRandom(), Is.False, "手动冷却没结束不能再感应");
        }

        [Test]
        public void TryTriggerRandom_WhilePending_ReturnsFalse()
        {
            Fixture f = Create();
            f.Encounters.Tick(f.Encounters.Interval);
            Assert.That(f.Encounters.HasPending, Is.True);

            Assert.That(f.Encounters.TryTriggerRandom(), Is.False, "一次只给一条，等玩家处理完");
        }

        [Test]
        public void Consume_StartsRowCooldown_AndTickRecovers()
        {
            Fixture f = Create();
            EncounterRow row = Row(f, StoneId);

            f.Encounters.TryTrigger(StoneId);
            f.Encounters.Consume();

            Assert.That(f.Encounters.IsCoolingDown(row), Is.True);
            Assert.That(f.Encounters.CooldownRemaining(row), Is.EqualTo(row.cooldownSeconds).Within(1e-6));

            int availableAfterConsume = 0;
            foreach (EncounterRow other in f.Configs.Encounters.Rows)
            {
                if (other.id != StoneId && f.Encounters.IsUnlocked(other)) availableAfterConsume++;
            }
            Assert.That(f.Encounters.AvailableCount, Is.EqualTo(availableAfterConsume),
                "灵石雨进冷却后，炼气池其余条目仍可触发");

            f.Encounters.Tick(row.cooldownSeconds + 1);

            Assert.That(f.Encounters.IsCoolingDown(row), Is.False);
            Assert.That(f.Encounters.CooldownRemaining(row), Is.Zero);
        }

        [Test]
        public void GetRows_ReturnsCurrentPool()
        {
            Fixture f = Create();

            int firstRealmPool = 0;
            foreach (EncounterRow row in f.Configs.Encounters.Rows)
            {
                if (f.Encounters.IsUnlocked(row)) firstRealmPool++;
            }

            List<EncounterRow> rows = f.Encounters.GetRows();
            Assert.That(rows.Count, Is.EqualTo(firstRealmPool), "面板只显示当前境界池");
            foreach (EncounterRow row in rows)
            {
                Assert.That(f.Encounters.IsUnlocked(row), Is.True);
            }
        }

        [Test]
        public void RealmPool_AdvancesWithRealm_OldPoolExpires()
        {
            Fixture f = Create();
            f.Realms.SetRealm("realm_02");

            // 炼气池已过境：手动感应拒之门外，随机池也抽不到
            Assert.That(f.Encounters.TryTrigger(TideId), Is.False, "炼气池条目在筑基期应退场");

            for (int i = 0; i < 20; i++)
            {
                f.Encounters.Tick(f.Encounters.Interval);
                if (f.Encounters.HasPending)
                {
                    // 炼气专属池（max=1）必须退场；事件链/云游商人（max=0）与筑基池（max=2）仍可出现
                    Assert.That(f.Encounters.Pending.id, Is.Not.EqualTo(TideId), "炼气池条目在筑基期不应再出现");
                    Assert.That(f.Encounters.Pending.maxRealmOrder, Is.Not.EqualTo(1));
                }
                f.Encounters.Consume();
                f.Encounters.Tick(f.Encounters.ManualCooldownSeconds);
            }
        }

        [Test]
        public void IsUnlocked_MaxRealmOrderZero_NeverExpires()
        {
            Fixture f = Create();

            var permanent = new EncounterRow { id = "enc_test_permanent", minRealmOrder = 1, maxRealmOrder = 0 };
            var expired = new EncounterRow { id = "enc_test_expired", minRealmOrder = 1, maxRealmOrder = 1 };

            f.Realms.SetRealm("realm_02");
            Assert.That(f.Encounters.IsUnlocked(permanent), Is.True, "maxRealmOrder=0 表示永不过期");
            Assert.That(f.Encounters.IsUnlocked(expired), Is.False, "超过 maxRealmOrder 后退池");
        }

        [Test]
        public void EncounterTable_HasFiveEncountersPerRealm()
        {
            Fixture f = Create();

            var perRealm = new Dictionary<int, int>();
            foreach (EncounterRow row in f.Configs.Encounters.Rows)
            {
                if (row.maxRealmOrder == 0) continue;
                perRealm.TryGetValue(row.maxRealmOrder, out int count);
                perRealm[row.maxRealmOrder] = count + 1;
            }

            Assert.That(perRealm.Count, Is.EqualTo(8), "八大境界各有专属池");
            for (int order = 1; order <= 8; order++)
            {
                // 第一批扩展：炼气/筑基/炼虚各补了一条新 kind，池至少 5 条
                Assert.That(perRealm[order], Is.GreaterThanOrEqualTo(5), $"境界序号 {order} 的池至少 5 条");
            }
        }

        [Test]
        public void IntervalAndManualCooldown_ComeFromGameConfig()
        {
            Fixture f = Create();
            Assert.That(f.Encounters.Interval, Is.EqualTo(f.Configs.Settings.encounterIntervalSeconds).Within(1e-6));
            Assert.That(f.Encounters.ManualCooldownSeconds,
                Is.EqualTo(f.Configs.Settings.encounterManualCooldownSeconds).Within(1e-6));
        }

        [Test]
        public void PityThreshold_ComesFromGameConfig()
        {
            Fixture f = Create();
            Assert.That(f.Encounters.PityThreshold, Is.EqualTo(f.Configs.Settings.encounterPityRare));
        }

        [Test]
        public void OptionEncounter_ExposesOrderedOptions()
        {
            Fixture f = Create();

            Assert.That(f.Encounters.TryTrigger(TideId), Is.True);
            Assert.That(f.Encounters.HasPendingOptions, Is.True);
            Assert.That(f.Encounters.PendingOptions.Count, Is.EqualTo(2));
            Assert.That(f.Encounters.PendingOptions[0].label, Is.EqualTo("顺势打坐"));
            Assert.That(f.Encounters.PendingOptions[1].label, Is.EqualTo("引潮入体"));
        }

        [Test]
        public void GetOptions_ReturnsEmptyForSingleChoiceEncounter()
        {
            Fixture f = Create();
            EncounterRow row = Row(f, "enc_chukui");

            Assert.That(f.Encounters.HasOptions(row), Is.False);
            Assert.That(f.Encounters.GetOptions(row), Is.Empty);
        }

        [Test]
        public void Pity_RareResetsCounter_CommonIncrements()
        {
            Fixture f = Create();

            // 炼气池全部是凡/上品：连续感应两次，保底计数累加
            // （行冷却 120s 长于手动冷却 60s，等行冷却走完才能再次感应同一条）
            double tideCooldown = Row(f, TideId).cooldownSeconds;
            Assert.That(f.Encounters.TryTrigger(TideId), Is.True);
            Assert.That(f.Encounters.PityCounter, Is.EqualTo(1));
            f.Encounters.Consume();
            f.Encounters.Tick(tideCooldown + 1);

            Assert.That(f.Encounters.TryTrigger(TideId), Is.True);
            Assert.That(f.Encounters.PityCounter, Is.EqualTo(2));
            f.Encounters.Consume();

            // 抽到珍品（心有灵犀 rarity=3）后保底清零
            f.Realms.SetRealm("realm_02");
            f.Encounters.Tick(tideCooldown + 1);
            Assert.That(f.Encounters.TryTrigger("enc_xinxi"), Is.True);
            Assert.That(f.Encounters.PityCounter, Is.Zero);
        }

        [Test]
        public void OfferGuaranteed_OffersCurrentPoolOnce()
        {
            Fixture f = Create();

            Assert.That(f.Encounters.OfferGuaranteed(), Is.True);
            Assert.That(f.Encounters.HasPending, Is.True);
            Assert.That(f.Encounters.IsUnlocked(f.Encounters.Pending), Is.True);
            Assert.That(f.Encounters.OfferGuaranteed(), Is.False, "已有待抉择时不再抛第二条");
        }

        [Test]
        public void Chain_OnlyNextStepAvailable_AndNextOfferedOnAccept()
        {
            Fixture f = Create();
            EncounterRow step1 = Row(f, "enc_chain_cave_1");
            EncounterRow step2 = Row(f, "enc_chain_cave_2");
            EncounterRow step3 = Row(f, "enc_chain_cave_3");

            Assert.That(f.Encounters.IsUnlocked(step1), Is.True);
            Assert.That(f.Encounters.IsUnlocked(step2), Is.False, "未完成第一步时第二步不可见");
            Assert.That(f.Encounters.IsUnlocked(step3), Is.False);

            Assert.That(f.Encounters.TryTrigger(step1.id), Is.True);
            f.Encounters.OnAccepted();

            Assert.That(f.Encounters.GetChainProgress("chain_cave"), Is.EqualTo(1));
            Assert.That(f.Encounters.Pending, Is.Not.Null);
            Assert.That(f.Encounters.Pending.id, Is.EqualTo(step2.id), "接受后立即抛下一环");
            Assert.That(f.Encounters.IsUnlocked(step1), Is.False, "已完成的环退场");
            Assert.That(f.Encounters.IsUnlocked(step2), Is.True);

            f.Encounters.OnAccepted();
            Assert.That(f.Encounters.GetChainProgress("chain_cave"), Is.EqualTo(2));
            Assert.That(f.Encounters.Pending.id, Is.EqualTo(step3.id));

            f.Encounters.OnAccepted();
            Assert.That(f.Encounters.GetChainProgress("chain_cave"), Is.EqualTo(3));
            Assert.That(f.Encounters.Pending, Is.Null, "最后一环后没有下一环");
        }

        [Test]
        public void Chain_DeclineDoesNotAdvance()
        {
            Fixture f = Create();

            Assert.That(f.Encounters.TryTrigger("enc_chain_cave_1"), Is.True);
            f.Encounters.Consume(); // 拒绝

            Assert.That(f.Encounters.GetChainProgress("chain_cave"), Is.Zero);
            Assert.That(f.Encounters.HasPending, Is.False);
            Assert.That(f.Encounters.IsUnlocked(Row(f, "enc_chain_cave_1")), Is.True);
            Assert.That(f.Encounters.IsUnlocked(Row(f, "enc_chain_cave_2")), Is.False);
        }

        [Test]
        public void Chain_ProgressPersistsInRunData_AndAscensionClears()
        {
            Fixture f = Create();

            Assert.That(f.Encounters.TryTrigger("enc_chain_cave_1"), Is.True);
            f.Encounters.OnAccepted();

            Assert.That(f.Save.run.encounterChainProgress, Is.Not.Null);
            Assert.That(f.Encounters.GetChainProgress("chain_cave"), Is.EqualTo(1));

            f.Encounters.ResetForAscension();
            Assert.That(f.Encounters.GetChainProgress("chain_cave"), Is.Zero);
            Assert.That(f.Save.run.encounterChainProgress.Count, Is.Zero);
        }
    }

    /// <summary>奇遇与主循环接线：接受/拒绝的效果结算、自动触发广播、设置持久化。</summary>
    public class EncounterSessionTests
    {
        static GameSession NewSession()
            => GameSession.Create(TestConfigs.Load(), new GameSaveData());

        static EncounterRow Row(GameSession session, string id) => session.Configs.Encounters.Get(id);

        [Test]
        public void Accept_InstantResource_GrantsCurrency()
        {
            var session = NewSession();
            EncounterRow row = Row(session, "enc_stone_rain");

            Assert.That(session.TryTriggerEncounter(row.id), Is.True);
            BigNumber before = session.Currencies.Get(CurrencyIds.SpiritStone);

            Assert.That(session.AcceptEncounter(), Is.True);

            // M1 数值止血：灵石雨按「当前灵石秒产 × rewardTimeSeconds」动态定价，随进度保值
            double expected = session.Stats.SpiritStonePerSec.ToDouble() * row.rewardTimeSeconds;
            Assert.That(session.Currencies.Get(CurrencyIds.SpiritStone).ToDouble(),
                Is.EqualTo(before.ToDouble() + expected).Within(1e-6));
            Assert.That(session.Encounters.HasPending, Is.False);
        }

        [Test]
        public void Accept_Buff_AppliesTimedModifier_AndExpires()
        {
            var session = NewSession();
            EncounterRow row = Row(session, "enc_lingqi_tide");
            double baseRate = session.Stats.CultivationPerSec.ToDouble();

            session.TryTriggerEncounter(row.id);
            Assert.That(session.AcceptEncounter(), Is.True);

            Assert.That(session.Stats.CultivationPerSec.ToDouble(),
                Is.EqualTo(baseRate * row.effectValue).Within(1e-6), "灵气潮汐应立即生效");

            session.Tick(row.durationSeconds + 1);

            Assert.That(session.Stats.CultivationPerSec.ToDouble(), Is.EqualTo(baseRate).Within(1e-6),
                "到期后加成要撤销");
        }

        [Test]
        public void Accept_Buff_DoesNotStackNumerically()
        {
            var session = NewSession();
            EncounterRow row = Row(session, "enc_lingqi_tide");
            double baseRate = session.Stats.CultivationPerSec.ToDouble();

            session.TryTriggerEncounter(row.id);
            session.AcceptEncounter();
            session.Encounters.Consume(); // 防御性：确保 pending 清空
            session.TryTriggerEncounter(row.id);
            session.AcceptEncounter();

            Assert.That(session.Stats.CultivationPerSec.ToDouble(),
                Is.EqualTo(baseRate * row.effectValue).Within(1e-6), "同来源只刷新时长，不能叠乘");
        }

        [Test]
        public void Accept_SecretAttempt_ReturnsOneAttempt()
        {
            var session = NewSession();
            session.Realms.SetRealm("realm_05");
            EncounterRow row = Row(session, "enc_secret_gate");

            // 先用掉一次挑战次数
            BossRow boss = session.Configs.Bosses.Get("boss_secret_01");
            Assert.That(session.ChallengeSecret(boss), Is.Not.Null);
            Assert.That(session.Secrets.AttemptsLeft(boss), Is.EqualTo(session.Secrets.MaxAttempts - 1));

            session.TryTriggerEncounter(row.id);
            session.AcceptEncounter();

            Assert.That(session.Secrets.AttemptsLeft(boss), Is.EqualTo(session.Secrets.MaxAttempts));
        }

        [Test]
        public void Decline_AppliesNoEffect_ButConsumesEncounter()
        {
            var session = NewSession();
            BigNumber stoneBefore = session.Currencies.Get(CurrencyIds.SpiritStone);

            session.TryTriggerEncounter("enc_stone_rain");
            session.DeclineEncounter();

            Assert.That(session.Encounters.HasPending, Is.False);
            Assert.That(session.Currencies.Get(CurrencyIds.SpiritStone).ToDouble(),
                Is.EqualTo(stoneBefore.ToDouble()).Within(1e-9));
        }

        [Test]
        public void SessionTick_PublishesEncounterOffered()
        {
            var session = NewSession();
            EncounterOffered received = default;
            bool got = false;
            session.Events.Subscribe<EncounterOffered>(e => { received = e; got = true; });

            session.Tick(session.Encounters.Interval + 1);

            Assert.That(got, Is.True);
            Assert.That(received.Row, Is.Not.Null);
        }

        [Test]
        public void Accept_WithoutPending_ReturnsFalse()
        {
            var session = NewSession();
            Assert.That(session.AcceptEncounter(), Is.False);
        }

        [Test]
        public void AcceptOption_FreeOption_AppliesEffect()
        {
            var session = NewSession();
            session.Currencies.Set(CurrencyIds.SpiritStone, new BigNumber(1000));
            double baseRate = session.Stats.CultivationPerSec.ToDouble();

            Assert.That(session.TryTriggerEncounter("enc_lingqi_tide"), Is.True);
            Assert.That(session.AcceptEncounterOption("opt_lingqi_gamble"), Is.True);

            Assert.That(session.Currencies.Get(CurrencyIds.SpiritStone).ToDouble(), Is.EqualTo(1000).Within(1e-6),
                "引潮入体已改为免费选项");
            Assert.That(session.Stats.CultivationPerSec.ToDouble(), Is.EqualTo(baseRate * 1.15).Within(1e-6));
            Assert.That(session.Encounters.HasPending, Is.False);
        }

        [Test]
        public void AcceptOption_InsufficientCost_NoEffect()
        {
            var session = NewSession();
            session.Currencies.Set(CurrencyIds.SpiritStone, BigNumber.Zero);
            double baseRate = session.Stats.CultivationPerSec.ToDouble();

            // 以石炼道仍收 200 灵石：代价不足时必须拒绝且不结算
            Assert.That(session.TryTriggerEncounter("enc_stone_rain"), Is.True);
            Assert.That(session.AcceptEncounterOption("opt_stone_refine"), Is.False);

            Assert.That(session.Currencies.Get(CurrencyIds.SpiritStone).ToDouble(), Is.Zero);
            Assert.That(session.Stats.CultivationPerSec.ToDouble(), Is.EqualTo(baseRate).Within(1e-6));
            Assert.That(session.Encounters.HasPending, Is.True, "代价不足时奇遇保持待抉择");
        }

        [Test]
        public void Accept_Item_GrantsInventory()
        {
            var session = NewSession();

            Assert.That(session.TryTriggerEncounter("enc_herb_gift"), Is.True);
            Assert.That(session.AcceptEncounter(), Is.True);
            Assert.That(session.Inventory.Get("herb_juqi"), Is.EqualTo(2));
        }

        [Test]
        public void Accept_StoneGift_GrantsSpiritStone()
        {
            var session = NewSession();
            session.Realms.SetRealm("realm_06");

            Assert.That(session.TryTriggerEncounter("enc_stone_gift"), Is.True);
            Assert.That(session.AcceptEncounter(), Is.True);
            Assert.That(session.Currencies.Get(CurrencyIds.SpiritStone).ToDouble(), Is.GreaterThan(0));
        }

        [Test]
        public void Accept_Skill_GrantsOwned()
        {
            var session = NewSession();
            session.Realms.SetRealm("realm_02");

            Assert.That(session.TryTriggerEncounter("enc_skill_scroll"), Is.True);
            Assert.That(session.AcceptEncounter(), Is.True);
            Assert.That(session.SkillLoadout.IsOwned("skill_changchun_tap"), Is.True);
        }

        [Test]
        public void Decline_OptionEncounter_ClearsOptions()
        {
            var session = NewSession();

            Assert.That(session.TryTriggerEncounter("enc_lingqi_tide"), Is.True);
            session.DeclineEncounter();

            Assert.That(session.Encounters.HasPending, Is.False);
            Assert.That(session.Encounters.HasPendingOptions, Is.False);
        }

        [Test]
        public void RiskOption_Success_GrantsReward()
        {
            var session = NewSession();
            session.Configs.Settings.autoSubLevelMaxOrder = 0; // 关闭自动进阶，精确校验奖励
            session.Realms.SetRealm("realm_03");
            session.Realms.SetSubLevel(session.Realms.SubLevelCount);
            session.RebuildStats();
            session.RandomSource = () => 0.0; // 必成功

            BigNumber before = session.Currencies.Get(CurrencyIds.Cultivation);
            double expected = session.Stats.CultivationPerSec.ToDouble() * 30;

            Assert.That(session.TryTriggerEncounter("enc_risk_heartdemon"), Is.True);
            Assert.That(session.AcceptEncounterOption("opt_heart_face"), Is.True);

            Assert.That(session.LastEncounterOptionWasRisky, Is.True);
            Assert.That(session.LastEncounterOptionSucceeded, Is.True);
            Assert.That(session.Currencies.Get(CurrencyIds.Cultivation).ToDouble(),
                Is.EqualTo(before.ToDouble() + expected).Within(1e-6));
        }

        [Test]
        public void RiskOption_Failure_AppliesPenalty()
        {
            var session = NewSession();
            session.Configs.Settings.autoSubLevelMaxOrder = 0; // 关闭自动进阶，精确校验惩罚
            session.Realms.SetRealm("realm_03");
            session.Realms.SetSubLevel(session.Realms.SubLevelCount);
            session.RebuildStats();
            session.RandomSource = () => 1.0; // 必失败

            session.Currencies.Set(CurrencyIds.Cultivation, new BigNumber(100000));
            double penalty = session.Stats.CultivationPerSec.ToDouble() * 30;

            Assert.That(session.TryTriggerEncounter("enc_risk_heartdemon"), Is.True);
            Assert.That(session.AcceptEncounterOption("opt_heart_face"), Is.True);

            Assert.That(session.LastEncounterOptionSucceeded, Is.False);
            Assert.That(session.Currencies.Get(CurrencyIds.Cultivation).ToDouble(),
                Is.EqualTo(100000 - penalty).Within(1e-6));
        }

        [Test]
        public void CombatOption_Victory_GrantsReward()
        {
            var session = NewSession();
            session.Realms.SetRealm("realm_04");
            session.Realms.SetSubLevel(session.Realms.SubLevelCount);
            session.RebuildStats();

            BigNumber before = session.Currencies.Get(CurrencyIds.SpiritStone);
            double expected = session.Stats.SpiritStonePerSec.ToDouble() * 30;

            Assert.That(session.TryTriggerEncounter("enc_combat_beast"), Is.True);
            Assert.That(session.AcceptEncounterOption("opt_beast_fight"), Is.True);

            Assert.That(session.LastEncounterOptionWasRisky, Is.True);
            Assert.That(session.LastEncounterOptionSucceeded, Is.True);
            Assert.That(session.LastEncounterCombatOutcome.HasValue, Is.True);
            Assert.That(session.LastEncounterCombatOutcome.Value.Victory, Is.True);
            Assert.That(session.Currencies.Get(CurrencyIds.SpiritStone).ToDouble(),
                Is.EqualTo(before.ToDouble() + expected).Within(1e-6));
        }

        [Test]
        public void CombatOption_Defeat_AppliesPenalty()
        {
            var session = NewSession();
            session.Realms.SetRealm("realm_04");
            session.Realms.SetSubLevel(session.Realms.SubLevelCount);
            session.RebuildStats();

            session.Currencies.Set(CurrencyIds.SpiritStone, new BigNumber(1000));

            // opt_rival_fight：消耗 100，ratio 1.15 → 零投资玩家 TTK 51.75s > 45s，必败
            Assert.That(session.TryTriggerEncounter("enc_combat_rival"), Is.True);
            Assert.That(session.AcceptEncounterOption("opt_rival_fight"), Is.True);

            Assert.That(session.LastEncounterOptionSucceeded, Is.False);
            Assert.That(session.LastEncounterCombatOutcome.HasValue, Is.True);
            Assert.That(session.LastEncounterCombatOutcome.Value.Victory, Is.False);
            // 1000 - 100 代价 - 30s×0.5 罚金 = 885
            Assert.That(session.Currencies.Get(CurrencyIds.SpiritStone).ToDouble(), Is.EqualTo(885).Within(1e-6));
        }

        [Test]
        public void MerchantOption_BuysItemWithCost()
        {
            var session = NewSession();
            session.Currencies.Set(CurrencyIds.SpiritStone, new BigNumber(400));

            Assert.That(session.TryTriggerEncounter("enc_merchant_wander"), Is.True);
            Assert.That(session.AcceptEncounterOption("opt_merchant_pill"), Is.True);

            Assert.That(session.Currencies.Get(CurrencyIds.SpiritStone).ToDouble(), Is.EqualTo(340).Within(1e-6));
            Assert.That(session.Inventory.Get("pill_juqi"), Is.EqualTo(1));
        }

        [Test]
        public void Codex_ObservesEncounterOnOffer()
        {
            var session = NewSession();

            Assert.That(session.Codex.IsEncounterDiscovered("enc_lingqi_tide"), Is.False);
            Assert.That(session.TryTriggerEncounter("enc_lingqi_tide"), Is.True);

            Assert.That(session.Codex.IsEncounterDiscovered("enc_lingqi_tide"), Is.True,
                "奇遇出现即收录（选择与否不影响）");
            Assert.That(session.Codex.Total(CodexCategories.Encounter), Is.EqualTo(session.Configs.Encounters.Count));
            Assert.That(session.Codex.Discovered(CodexCategories.Encounter), Is.GreaterThan(0));
        }

        [Test]
        public void History_RecordsAcceptedAndDeclined()
        {
            var session = NewSession();

            Assert.That(session.TryTriggerEncounter("enc_lingqi_tide"), Is.True);
            session.AcceptEncounter();

            Assert.That(session.Save.meta.encounterHistory, Is.Not.Null);
            Assert.That(session.Save.meta.encounterHistory.Count, Is.EqualTo(1));
            Assert.That(session.Save.meta.encounterHistory[0].id, Is.EqualTo("enc_lingqi_tide"));
            Assert.That(session.Save.meta.encounterHistory[0].result, Is.EqualTo(1), "1 = 接受");

            session.Encounters.Tick(session.Encounters.ManualCooldownSeconds + 1);
            Assert.That(session.TryTriggerEncounter("enc_stone_rain"), Is.True);
            session.DeclineEncounter();

            Assert.That(session.Save.meta.encounterHistory.Count, Is.EqualTo(2));
            Assert.That(session.Save.meta.encounterHistory[0].id, Is.EqualTo("enc_stone_rain"));
            Assert.That(session.Save.meta.encounterHistory[0].result, Is.EqualTo(2), "2 = 错过");
        }

        [Test]
        public void Seclusion_ChargesPercentCost_AndAppliesBuff()
        {
            var session = NewSession();
            session.Configs.Settings.autoSubLevelMaxOrder = 0; // 关闭自动进阶，精确校验百分比扣费
            session.Realms.SetRealm("realm_02");
            session.RebuildStats();

            double baseRate = session.Stats.CultivationPerSec.ToDouble();
            session.Currencies.Set(CurrencyIds.Cultivation, new BigNumber(1000));

            Assert.That(session.TryTriggerEncounter("enc_seclusion"), Is.True);
            Assert.That(session.AcceptEncounterOption("opt_seclusion_enter"), Is.True);

            Assert.That(session.Currencies.Get(CurrencyIds.Cultivation).ToDouble(), Is.EqualTo(990).Within(1e-6),
                "闭关扣当前修为的 1%");
            Assert.That(session.Stats.CultivationPerSec.ToDouble(), Is.EqualTo(baseRate * 1.2).Within(1e-6),
                "闭关 buff：修为产出 ×1.2");
        }
    }

    /// <summary>设置：默认值、存档往返、飞升不清空。</summary>
    public class SettingsTests
    {
        [Test]
        public void NewSave_DefaultsToBothAudioTogglesAndVibrationOn()
        {
            var save = new GameSaveData();
            Assert.That(save.settings.bgmOn, Is.True);
            Assert.That(save.settings.sfxOn, Is.True);
            Assert.That(save.settings.vibrationOn, Is.True);
            Assert.That(save.settings.particlesOn, Is.True);
        }

        [Test]
        public void Settings_SurviveJsonRoundTrip()
        {
            var save = new GameSaveData();
            save.settings.bgmOn = false;
            save.settings.sfxOn = false;
            save.settings.vibrationOn = false;
            save.settings.particlesOn = false;

            string json = JsonUtility.ToJson(save);
            GameSaveData loaded = JsonUtility.FromJson<GameSaveData>(json);

            Assert.That(loaded.settings, Is.Not.Null);
            Assert.That(loaded.settings.bgmOn, Is.False);
            Assert.That(loaded.settings.sfxOn, Is.False);
            Assert.That(loaded.settings.vibrationOn, Is.False);
            Assert.That(loaded.settings.particlesOn, Is.False);
        }

        [Test]
        public void LegacySoundOff_MigratesBothAudioTogglesOnlyOnce()
        {
            var legacy = new GameSaveData();
            legacy.settings.soundOn = false;
            legacy.settings.audioSplitDone = false;

            GameSaveData loaded = JsonUtility.FromJson<GameSaveData>(JsonUtility.ToJson(legacy));
            loaded.EnsureAudioSettings();

            Assert.That(loaded.settings.bgmOn, Is.False);
            Assert.That(loaded.settings.sfxOn, Is.False);
            Assert.That(loaded.settings.audioSplitDone, Is.True);

            // 迁移只做一次：之后单独打开背景音乐，重新读档不会被音效开关覆盖
            loaded.settings.bgmOn = true;
            GameSaveData reloaded = JsonUtility.FromJson<GameSaveData>(JsonUtility.ToJson(loaded));
            reloaded.EnsureAudioSettings();

            Assert.That(reloaded.settings.bgmOn, Is.True);
            Assert.That(reloaded.settings.sfxOn, Is.False);
        }

        [Test]
        public void Session_MigratesAudioTogglesFromLegacySave()
        {
            var legacy = new GameSaveData();
            legacy.settings.soundOn = false;

            var session = GameSession.Create(TestConfigs.Load(),
                JsonUtility.FromJson<GameSaveData>(JsonUtility.ToJson(legacy)));

            Assert.That(session.Save.settings.bgmOn, Is.False);
            Assert.That(session.Save.settings.sfxOn, Is.False);
        }

        [Test]
        public void Session_KeepsPartiallyChangedAudioToggles()
        {
            var save = new GameSaveData();
            save.settings.bgmOn = true;
            save.settings.sfxOn = false;
            save.settings.soundOn = false;

            var session = GameSession.Create(TestConfigs.Load(), save);

            Assert.That(session.Save.settings.bgmOn, Is.True, "已拆分的开关不能被老档迁移覆盖");
            Assert.That(session.Save.settings.sfxOn, Is.False);
        }

        [Test]
        public void Ascend_KeepsSettings()
        {
            var session = GameSession.Create(TestConfigs.Load(), new GameSaveData());
            session.Save.settings.bgmOn = false;
            session.Save.settings.sfxOn = false;
            session.Save.settings.vibrationOn = false;
            session.Save.settings.particlesOn = false;

            // 飞升要化神圆满：把境界与层数摆好
            session.Realms.SetRealm("realm_05");
            session.Realms.SetSubLevel(session.Realms.SubLevelCount);
            session.Currencies.Set(CurrencyIds.Cultivation, new BigNumber(2e9));
            session.Tick(0.01);
            Assert.That(session.CanAscend, Is.True);

            session.Ascend();

            Assert.That(session.Save.settings.bgmOn, Is.False, "设置不随飞升重置");
            Assert.That(session.Save.settings.sfxOn, Is.False, "设置不随飞升重置");
            Assert.That(session.Save.settings.vibrationOn, Is.False);
            Assert.That(session.Save.settings.particlesOn, Is.False);
        }

        [Test]
        public void Session_ExposesSettingsFromSave()
        {
            var save = new GameSaveData();
            save.settings.bgmOn = false;
            save.settings.sfxOn = false;

            var session = GameSession.Create(TestConfigs.Load(), save);

            Assert.That(session.Save.settings.bgmOn, Is.False);
            Assert.That(session.Save.settings.sfxOn, Is.False);
        }

        [Test]
        public void GuideStep_DefaultsToStart_AndSurvivesRoundTrip()
        {
            var save = new GameSaveData();
            Assert.That(save.settings.guideStep, Is.Zero, "新档从第一步开始");

            save.settings.guideStep = 2;
            string json = JsonUtility.ToJson(save);
            GameSaveData loaded = JsonUtility.FromJson<GameSaveData>(json);

            Assert.That(loaded.settings.guideStep, Is.EqualTo(2), "引导进度要跟着存档走，下次进来接着走");
        }
    }
}
