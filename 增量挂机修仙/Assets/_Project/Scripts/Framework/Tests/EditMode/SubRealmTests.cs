using Game.Battle;
using Game.Core;
using Game.Data;
using Game.Framework.Numbers;
using NUnit.Framework;

namespace Game.Framework.Tests
{
    /// <summary>
    /// 小境界（层）× 大境界（渡劫）体系测试：
    /// 层数与文案、消耗曲线、判率突破的成功/失败/丹药加成/上限、满层才能渡劫、存档往返。
    /// </summary>
    public class SubRealmTests
    {
        const string JuQiPill = "pill_juqi";
        const string ZhuJiPill = "pill_jizhu";

        static GameSession NewSession(GameSaveData save = null)
            => GameSession.Create(TestConfigs.Load(), save ?? new GameSaveData());

        /// <summary>修为给够、骰子固定，方便断言。</summary>
        static GameSession ReadyForSubBreakthrough(double cultivation, bool alwaysWin = true)
        {
            var session = NewSession();
            session.Currencies.Set(CurrencyIds.Cultivation, new BigNumber(cultivation));
            session.RandomSource = () => alwaysWin ? 0.0 : 0.999;
            return session;
        }

        [Test]
        public void NewGame_StartsAtFirstSubLevel()
        {
            var session = NewSession();

            Assert.That(session.Realms.SubLevel, Is.EqualTo(1));
            Assert.That(session.Realms.SubLevelCount, Is.EqualTo(13), "炼气期分十三层");
            Assert.That(session.Realms.DisplayName, Is.EqualTo("炼气一层"));
            Assert.That(session.Realms.IsMaxSubLevel, Is.False);
        }

        [Test]
        public void DisplayName_AtMaxSubLevel_IsSatisfied()
        {
            var session = NewSession();
            session.Realms.SetSubLevel(session.Realms.SubLevelCount);

            Assert.That(session.Realms.DisplayName, Is.EqualTo("炼气十三层"));
            Assert.That(session.Realms.IsMaxSubLevel, Is.True);
            Assert.That(session.Realms.IsRealmComplete, Is.True);
        }

        [Test]
        public void SubLevelCosts_FollowConfiguredSeries_AndStayIntegral()
        {
            var session = NewSession();
            RealmSystem realms = session.Realms;

            double previous = 0;
            var total = BigNumber.Zero;
            for (int step = 1; step < realms.SubLevelCount; step++)
            {
                double cost = realms.GetSubStepCost(step).ToDouble();
                Assert.That(cost, Is.GreaterThan(0));
                Assert.That(cost, Is.GreaterThan(previous), "越往上越贵");
                Assert.That(cost % 1, Is.EqualTo(0).Within(1e-9), "层消耗必须是整数，不能带小数");
                previous = cost;
                total = total + realms.GetSubStepCost(step);
            }

            // 炼气十三层走 Realm.csv 的 subCosts 直配：50,100,200,...,1100（批次③首境压缩 ×0.5）
            Assert.That(total.ToDouble(), Is.EqualTo(6_650).Within(1e-6),
                "炼气层消耗之和 = subCosts 直配序列之和");
        }

        [Test]
        public void SubBreakthrough_RequiresCost()
        {
            var session = NewSession();
            double cost = session.Realms.GetSubBreakthroughRequirement().ToDouble();

            session.Currencies.Set(CurrencyIds.Cultivation, cost * 0.5);
            Assert.That(session.CanAttemptSubBreakthrough, Is.False);

            session.Currencies.Set(CurrencyIds.Cultivation, cost);
            Assert.That(session.CanAttemptSubBreakthrough, Is.True);
        }

        [Test]
        public void SubBreakthrough_Success_AdvancesOneLevelAndSpendsCost()
        {
            var session = ReadyForSubBreakthrough(1000);
            double cost = session.Realms.GetSubBreakthroughRequirement().ToDouble();

            bool success;
            Assert.That(session.TrySubBreakthrough(out success), Is.True);

            Assert.That(success, Is.True);
            Assert.That(session.Realms.SubLevel, Is.EqualTo(2));
            Assert.That(session.Realms.DisplayName, Is.EqualTo("炼气二层"));
            Assert.That(session.Currencies.Get(CurrencyIds.Cultivation).ToDouble(),
                Is.EqualTo(1000 - cost).Within(1e-6), "成功要扣掉消耗");
        }

        [Test]
        public void SubBreakthrough_Failure_KeepsLevelAndReturnsMostCost()
        {
            var session = ReadyForSubBreakthrough(1000, alwaysWin: false);
            double cost = session.Realms.GetSubBreakthroughRequirement().ToDouble();

            bool success;
            Assert.That(session.TrySubBreakthrough(out success), Is.True);

            Assert.That(success, Is.False);
            Assert.That(session.Realms.SubLevel, Is.EqualTo(1), "失败不掉层");
            Assert.That(session.Currencies.Get(CurrencyIds.Cultivation).ToDouble(),
                Is.EqualTo(1000 - cost * session.Realms.SubBreakthroughFailLoss).Within(1e-6),
                "失败只损失 failLoss 比例的消耗");
        }

        [Test]
        public void SubBreakthrough_WhenNotEnoughCultivation_ReturnsFalseWithoutCost()
        {
            var session = NewSession();
            session.Currencies.Set(CurrencyIds.Cultivation, 1);

            bool success;
            Assert.That(session.TrySubBreakthrough(out success), Is.False);
            Assert.That(success, Is.False);
            Assert.That(session.Currencies.Get(CurrencyIds.Cultivation).ToDouble(), Is.EqualTo(1).Within(1e-6));
        }

        [Test]
        public void SubBreakthroughChance_DecreasesWithLevel_AndRespectsFloor()
        {
            var session = NewSession();
            RealmSystem realms = session.Realms;

            double first = realms.GetSubBreakthroughChance();
            realms.SetSubLevel(realms.SubLevelCount);
            double last = realms.GetSubBreakthroughChance();

            Assert.That(first, Is.GreaterThan(last), "越往上层越难");
            Assert.That(last, Is.GreaterThanOrEqualTo(session.Configs.Settings.subBreakthroughMinChance));
            Assert.That(first, Is.LessThanOrEqualTo(realms.MaxSubBreakthroughChance));
        }

        [Test]
        public void ZhuJiPill_NowHangsTimedBuff_NotBreakthroughBonus()
        {
            var session = NewSession();
            session.Currencies.Add(CurrencyIds.SpiritStone, 1000);
            session.Inventory.TryAdd("herb_xueshen", 2);
            session.Inventory.TryAdd("herb_juqi", 2);
            Assert.That(session.CraftPill(ZhuJiPill), Is.True);

            Assert.That(session.UsePill(ZhuJiPill), Is.True);

            // 2026-12-06：聚灵丹（原气血丹/筑基丹）为常规限时 buff，突破判率通道休眠
            Assert.That(session.BreakthroughBonus, Is.Zero, "不再提供突破判率加成");
            Assert.That(session.Buffs.Active, Has.Count.EqualTo(1), "聚灵丹挂一条常规限时 buff");
            Assert.That(session.Buffs.Active[0].StatId, Is.EqualTo("SpiritStonePerSec"));
            Assert.That(session.Buffs.Active[0].Value, Is.EqualTo(0.1).Within(1e-9));
            Assert.That(session.Pills.Count(ZhuJiPill), Is.Zero);
        }

        [Test]
        public void BreakthroughBonus_IsCappedByMaxChance()
        {
            var session = NewSession();

            session.AddBreakthroughBonus(0.5);
            session.AddBreakthroughBonus(0.5);

            Assert.That(session.BreakthroughBonus, Is.EqualTo(session.MaxBreakthroughChance).Within(1e-9));
        }

        [Test]
        public void BreakthroughBonus_IsConsumedEvenOnFailure()
        {
            var session = ReadyForSubBreakthrough(1000, alwaysWin: false);
            session.AddBreakthroughBonus(0.35);

            bool success;
            session.TrySubBreakthrough(out success);

            Assert.That(success, Is.False);
            Assert.That(session.BreakthroughBonus, Is.Zero, "吃了丹药就要消耗掉，不论成败");
        }

        [Test]
        public void Tribulation_RequiresMaxSubLevel()
        {
            var session = NewSession();
            session.Currencies.Set(CurrencyIds.Cultivation, 1_000_000);

            Assert.That(session.CanAttemptSubBreakthrough, Is.True, "修为足够时先做小境界突破");
            Assert.That(session.CanChallengeBreakthrough, Is.False, "没满层不能渡劫");

            session.Realms.SetSubLevel(session.Realms.SubLevelCount);

            Assert.That(session.CanAttemptSubBreakthrough, Is.False, "满层后没有小境界可突破了");
            Assert.That(session.CanChallengeBreakthrough, Is.True);
        }

        [Test]
        public void FullSubLevels_ThenTribulation_ResetsSubLevelToOne()
        {
            var session = NewSession();
            session.RandomSource = () => 0.0;
            // 5000 > 最大层耗 2200，也 ≥ 炼气门槛 3000：保证能爬满十三层并发起渡劫
            session.Currencies.Set(CurrencyIds.Cultivation, new BigNumber(5000));

            // 一路升到满层
            while (!session.Realms.IsMaxSubLevel)
            {
                bool ok;
                if (!session.TrySubBreakthrough(out ok) || !ok) break;
                session.Currencies.Set(CurrencyIds.Cultivation, new BigNumber(5000));
            }

            Assert.That(session.Realms.IsMaxSubLevel, Is.True);

            session.RandomSource = () => 0.0;
            BattleOutcome outcome = session.StartBreakthroughBattle();
            Assert.That(outcome.Victory, Is.True);
            Assert.That(session.Realms.CurrentRealmId, Is.EqualTo("realm_02"));
            Assert.That(session.Realms.SubLevel, Is.EqualTo(1));
            Assert.That(session.Realms.DisplayName, Is.EqualTo("筑基初期"));
        }

        [Test]
        public void Ascension_RequiresRealmGate_AndCompleteRealm()
        {
            // 化神（第 5 境）但没满层：不行
            var save = new GameSaveData();
            save.run.realmId = "realm_05";
            save.run.subLevel = 1; // 化神初期：没修满
            save.run.peakCultivation = BigNumberSave.From(new BigNumber(2e9));
            var midRealm = GameSession.Create(TestConfigs.Load(), save);
            Assert.That(midRealm.CanAscend, Is.False);
            Assert.That(midRealm.GetAscensionHint(), Does.Contain("修满"));

            // 化神满层：可以
            save.run.subLevel = 4;
            var ready = GameSession.Create(TestConfigs.Load(), save);
            Assert.That(ready.CanAscend, Is.True);

            // 元婴满层（第 4 境）：修为够也不行
            var belowSave = new GameSaveData();
            belowSave.run.realmId = "realm_04";
            belowSave.run.subLevel = 4;
            belowSave.run.peakCultivation = BigNumberSave.From(new BigNumber(2e9));
            var below = GameSession.Create(TestConfigs.Load(), belowSave);
            Assert.That(below.CanAscend, Is.False);
            Assert.That(below.GetAscensionHint(), Does.Contain("第 5 大境界"));
        }

        [Test]
        public void Ascend_ResetsSubLevelToOne()
        {
            var save = new GameSaveData();
            save.run.realmId = "realm_05";
            save.run.subLevel = 4;
            save.run.peakCultivation = BigNumberSave.From(new BigNumber(2e9));
            var session = GameSession.Create(TestConfigs.Load(), save);

            session.Ascend();

            Assert.That(session.Realms.CurrentRealmId, Is.EqualTo("realm_01"));
            Assert.That(session.Realms.SubLevel, Is.EqualTo(1), "飞升后从炼气一层重新开始");
        }

        [Test]
        public void SaveRoundTrip_KeepsSubLevel()
        {
            // 用筑基期做往返：读档时会把攒过头的修为自动进阶（爬层/进境），
            // 所以导出前把修为清零，只验证「subLevel 字段原样保存」
            var save = new GameSaveData();
            save.run.realmId = "realm_02";
            var session = GameSession.Create(TestConfigs.Load(), save);
            session.RandomSource = () => 0.0;
            session.Currencies.Set(CurrencyIds.Cultivation, 5000); // 筑基初期/中期两段消耗都够

            bool ok;
            session.TrySubBreakthrough(out ok);
            session.TrySubBreakthrough(out ok);
            Assert.That(session.Realms.SubLevel, Is.EqualTo(3));

            // 剩余修为 2600 已够筑基门槛，不清零会在读档时被自动渡劫掉
            session.Currencies.Set(CurrencyIds.Cultivation, 0);
            GameSaveData exported = session.ExportSave();
            var restored = GameSession.Create(TestConfigs.Load(), exported);

            Assert.That(restored.Realms.SubLevel, Is.EqualTo(3));
            Assert.That(restored.Realms.DisplayName, Is.EqualTo("筑基后期"));
        }

        [Test]
        public void OldSaveWithoutSubLevel_DefaultsToFirstLayer()
        {
            var save = new GameSaveData();
            save.run.subLevel = 0; // 老档反序列化后可能是 0

            var session = GameSession.Create(TestConfigs.Load(), save);

            Assert.That(session.Realms.SubLevel, Is.EqualTo(1));
            Assert.That(session.Realms.DisplayName, Is.EqualTo("炼气一层"));
        }

        [Test]
        public void EncounterRealmGate_UsesMajorRealmOrder()
        {
            var session = NewSession();
            // 秘境裂隙要求第 5 大境界，层数不影响
            session.Realms.SetRealm("realm_04");
            session.Realms.SetSubLevel(3);
            Assert.That(session.Encounters.IsUnlocked(session.Configs.Encounters.Get("enc_secret_gate")), Is.False);

            session.Realms.SetRealm("realm_05");
            Assert.That(session.Encounters.IsUnlocked(session.Configs.Encounters.Get("enc_secret_gate")), Is.True);
        }

        [Test]
        public void LianQi_HasThirteenLayers_WithChineseNumerals()
        {
            var session = NewSession();

            session.Realms.SetSubLevel(11);
            Assert.That(session.Realms.DisplayName, Is.EqualTo("炼气十一层"));

            session.Realms.SetSubLevel(13);
            Assert.That(session.Realms.DisplayName, Is.EqualTo("炼气十三层"));
            Assert.That(session.Realms.IsMaxSubLevel, Is.True);
        }

        [Test]
        public void MajorRealms_UseInitialMidLate()
        {
            var session = NewSession();
            session.Realms.SetRealm("realm_02");

            Assert.That(session.Realms.SubLevelCount, Is.EqualTo(4), "筑基起细分为初/中/后期/大圆满");
            Assert.That(session.Realms.DisplayName, Is.EqualTo("筑基初期"));

            session.Realms.SetSubLevel(2);
            Assert.That(session.Realms.DisplayName, Is.EqualTo("筑基中期"));

            session.Realms.SetSubLevel(3);
            Assert.That(session.Realms.DisplayName, Is.EqualTo("筑基后期"));
            Assert.That(session.Realms.IsMaxSubLevel, Is.False, "后期之后还有大圆满");

            session.Realms.SetSubLevel(4);
            Assert.That(session.Realms.DisplayName, Is.EqualTo("筑基大圆满"));
            Assert.That(session.Realms.IsMaxSubLevel, Is.True);
        }

        [Test]
        public void DaCheng_IsNotSubdivided_AndIsTheFinalRealm()
        {
            var session = NewSession();
            session.Realms.SetRealm("realm_08");

            Assert.That(session.Realms.SubLevelCount, Is.Zero);
            Assert.That(session.Realms.HasSubLevels, Is.False);
            Assert.That(session.Realms.DisplayName, Is.EqualTo("大乘境"));
            Assert.That(session.Realms.IsMaxSubLevel, Is.True);
            Assert.That(session.Realms.HasNextRealm, Is.False);
            Assert.That(session.Realms.NextDisplayName, Is.EqualTo("飞升"));
            Assert.That(session.Realms.CanAttemptSubBreakthrough(1e12), Is.False);
            Assert.That(session.Realms.CanAttemptTribulation(1e12), Is.False, "大乘境没有下一个大境界");
        }

        [Test]
        public void NextDisplayName_CrossesMajorRealm_WithFirstSegment()
        {
            var session = NewSession();

            session.Realms.SetSubLevel(session.Realms.SubLevelCount); // 炼气十三层
            Assert.That(session.Realms.NextDisplayName, Is.EqualTo("筑基初期"));

            session.Realms.SetRealm("realm_02");
            session.Realms.SetSubLevel(4); // 筑基大圆满
            Assert.That(session.Realms.NextDisplayName, Is.EqualTo("结丹初期"));
        }

        [Test]
        public void RealmLadder_MatchesDesignOrder()
        {
            var session = NewSession();
            var configs = session.Configs;

            string[] expected = { "炼气", "筑基", "结丹", "元婴", "化神", "炼虚", "合体", "大乘" };
            Assert.That(configs.Realms.Count, Is.EqualTo(expected.Length));

            for (int i = 0; i < expected.Length; i++)
            {
                session.Realms.SetRealm("realm_0" + (i + 1));
                Assert.That(session.Realms.Current.name, Is.EqualTo(expected[i]), "第 " + (i + 1) + " 境");
            }
        }

        [Test]
        public void FeatureUnlocks_FollowDesign()
        {
            // 功法 / 洞府 / 法宝 / 秘境 开局就能用；镇妖塔炼虚才开放
            var session = GameSession.Create(TestConfigs.Load(), new GameSaveData());

            Assert.That(session.Unlocks.IsUnlocked("gongfa"), Is.True, "功法：开局开放");
            Assert.That(session.Unlocks.IsUnlocked("dongfu"), Is.True, "洞府：开局开放");
            Assert.That(session.Unlocks.IsUnlocked("artifact"), Is.True, "法宝：开局开放");
            Assert.That(session.Unlocks.IsUnlocked("secret"), Is.True, "秘境：炼气即可挑战");
            Assert.That(session.Unlocks.IsUnlocked("tower"), Is.False, "镇妖塔：炼虚期开放");

            session.Realms.SetRealm("realm_06");
            session.Unlocks.Refresh();
            Assert.That(session.Unlocks.IsUnlocked("tower"), Is.True, "炼虚后开镇妖塔");
        }

        // ---------------- 全程自动进阶（autoSubLevelMaxOrder > 0） ----------------

        [Test]
        public void AutoSubLevel_RealmOne_AdvancesOnTick_WithoutManualBreakthrough()
        {
            var session = NewSession();
            double cost = session.Realms.GetSubBreakthroughRequirement().ToDouble();

            // 炼气基础产出 1/秒，Tick 的秒数即攒下的修为；+1 保证跨过门槛
            session.Tick(cost + 1);

            Assert.That(session.Realms.SubLevel, Is.EqualTo(2), "修为过门槛自动升一层");
            Assert.That(session.Realms.DisplayName, Is.EqualTo("炼气二层"));
            Assert.That(session.Currencies.Get(CurrencyIds.Cultivation).ToDouble(),
                Is.EqualTo(1).Within(1e-3), "升层照常扣掉该层消耗");
            Assert.That(session.CanAttemptSubBreakthrough, Is.False, "练气期不该再出现手动突破入口");
        }

        [Test]
        public void AutoSubLevel_OfflineSpike_CascadesIntoNextRealm()
        {
            var session = NewSession();
            long now = 1_800_000_000;

            // 离线效率 50%：6 小时 = 10800 修为，够爬满炼气并跨进筑基
            session.ApplyOffline(now - 21_600, now);

            Assert.That(session.Realms.CurrentRealmId, Is.EqualTo("realm_02"),
                "首境压缩后（层耗 50…1100），10800 修为爬满炼气并跨进筑基");
            Assert.That(session.Realms.SubLevel, Is.EqualTo(1), "剩余修为不够筑基第一段(1600)，停在一层");
            Assert.That(session.Currencies.Get(CurrencyIds.Cultivation).ToDouble(),
                Is.EqualTo(10_800 - 6_650 - 3_000).Within(0.1),
                "剩余修为 = 10800 − 炼气十二层(6650) − 炼气门槛(3000)");
            Assert.That(session.CanAttemptSubBreakthrough, Is.False, "剩余修为不够筑基第一段");
            Assert.That(session.CanChallengeBreakthrough, Is.False, "不够结丹门槛 11700，自动进阶停在这里");
        }

        [Test]
        public void AutoSubLevel_RealmTwo_AutoAdvancesAndTribulates()
        {
            var save = new GameSaveData();
            save.run.realmId = "realm_02";
            var session = GameSession.Create(TestConfigs.Load(), save);

            session.Tick(6_000); // 筑基期产出 4/秒 × 6000 = 24000，够爬满筑基并跨进结丹

            Assert.That(session.Realms.CurrentRealmId, Is.EqualTo("realm_03"), "筑基满层 + 修为够 → 自动进结丹");
            Assert.That(session.Realms.SubLevel, Is.EqualTo(3), "剩余修为把结丹两层也爬完，停结丹后期");
            Assert.That(session.Currencies.Get(CurrencyIds.Cultivation).ToDouble(),
                Is.EqualTo(24_000 - 1_600 - 2_400 - 3_600 - 4_000 - 4_700 - 7_000).Within(0.1),
                "剩余修为 = 24000 − 筑基三层(1600+2400+3600) − 筑基门槛(4000) − 结丹两层(4700+7000)");
        }

        [Test]
        public void AutoSubLevel_IsSilent_NoEventNoPillBonusConsumed()
        {
            var session = NewSession();
            bool gotEvent = false;
            session.Events.Subscribe<SubBreakthroughFinished>(e => gotEvent = true);
            session.AddBreakthroughBonus(0.35); // 突破加成（原筑基丹机制，休眠保留）

            session.Tick(500); // 足够连升多层

            Assert.That(session.Realms.SubLevel, Is.GreaterThan(1), "前提：确实自动升层了");
            Assert.That(gotEvent, Is.False, "自动升层是静默进度，不发手动突破的结算事件");
            Assert.That(session.BreakthroughBonus, Is.EqualTo(0.35).Within(1e-9), "突破加成留给筑基期的手动突破");
        }

        [Test]
        public void AutoSubLevel_LoadWithSpareCultivation_DigestsOnCreate()
        {
            // 老玩家存档里攒过头的修为（突破按钮时代留下来的），读档瞬间要消化：
            // 爬满小境界后修为够门槛的直接进下一大境界，否则主界面会凭空冒出「突破」按钮
            var save = new GameSaveData();
            save.run.realmId = "realm_01";
            save.run.subLevel = 1;
            save.run.cultivation = BigNumberSave.From(new BigNumber(22_000));

            var session = GameSession.Create(TestConfigs.Load(), save);

            Assert.That(session.Realms.CurrentRealmId, Is.EqualTo("realm_03"), "Create 时即消化，直进结丹");
            Assert.That(session.Realms.SubLevel, Is.EqualTo(1), "剩余修为爬不动结丹第一层");
            Assert.That(session.CanAttemptSubBreakthrough, Is.False, "剩余修为不够结丹第二层消耗");
            Assert.That(session.Currencies.Get(CurrencyIds.Cultivation).ToDouble(),
                Is.EqualTo(22_000 - 6_650 - 3_000 - 1_600 - 2_400 - 3_600 - 4_000).Within(0.1));
        }
    }
}
