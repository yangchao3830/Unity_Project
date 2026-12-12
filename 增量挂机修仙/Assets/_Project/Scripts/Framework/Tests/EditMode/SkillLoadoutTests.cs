using Game.Core;
using Game.Data;
using Game.Framework.Numbers;
using Game.Framework.Save;
using Game.Framework.Stats;
using NUnit.Framework;
using UnityEditor;

namespace Game.Framework.Tests
{
    /// <summary>
    /// 功法 v2.1 槽位系统验收（2026-12-05 改版）：获得 / 装备覆盖返还 / 套装加成 / 暴击概率封顶 / 旧档迁移 / 飞升清零。
    /// 规则：三槽通用不绑属性（任意功法任意槽）、替换不限品级、换下者等级清零返还 80% 升级消耗
    /// （购买价沉没）、套装需三槽佩戴同套功法。
    /// </summary>
    public class SkillLoadoutTests
    {
        static GameConfigs LoadConfigs()
        {
            var manifest = AssetDatabase.LoadAssetAtPath<ConfigManifest>("Assets/_Project/Data/Json/ConfigManifest.asset");
            Assert.That(manifest, Is.Not.Null, "找不到 ConfigManifest，请先执行 Tools/配置/导出全部表");
            return GameConfigs.Load(manifest);
        }

        static GameSession NewSession(GameSaveData save = null) => GameSession.Create(LoadConfigs(), save);

        static SkillRow Row(GameSession session, string id)
        {
            Assert.That(session.Configs.Skills.TryGet(id, out var row), Is.True, $"配置缺少功法 {id}");
            return row;
        }

        static void AcquireAndUpgrade(GameSession session, string id, int times = 1)
        {
            Assert.That(session.SkillLoadout.TryAcquire(Row(session, id)), Is.True, $"获得 {id} 失败");
            for (int i = 0; i < times; i++)
                Assert.That(session.Upgrades.TryUpgrade(id), Is.True, $"升级 {id} 第 {i + 1} 级失败");
        }

        [Test]
        public void Acquire_SpendsBaseCost_AutoEquipsEmptySlot()
        {
            var session = NewSession();
            session.Currencies.Add(CurrencyIds.SpiritStone, 100);

            Assert.That(session.SkillLoadout.TryAcquire(Row(session, "skill_tuna_auto")), Is.True);

            Assert.That(session.SkillLoadout.IsOwned("skill_tuna_auto"), Is.True);
            Assert.That(session.SkillLoadout.GetEquipped(1), Is.EqualTo("skill_tuna_auto"), "空槽自动装备");
            Assert.That(session.Currencies.Get(CurrencyIds.SpiritStone).ToDouble(), Is.EqualTo(88).Within(1e-6),
                "获得价 = baseCost 12");
            Assert.That(session.Upgrades.GetLevel("skill_tuna_auto"), Is.EqualTo(0), "本体获得为 0 级（无效果）");
            Assert.That(session.Stats.CultivationPerSec.ToDouble(), Is.EqualTo(1.0).Within(1e-6),
                "0 级功法不提供加成");
        }

        [Test]
        public void Equip_AnyQuality_CanReplaceAnySlot()
        {
            // 直接把存档切到结丹期，解锁上品功法
            var save = new GameSaveData();
            save.run.realmId = "realm_03";
            var session = NewSession(save);
            session.Currencies.Add(CurrencyIds.SpiritStone, 100000);

            AcquireAndUpgrade(session, "skill_wuxing_auto"); // 上品（quality 2）→ 槽 1
            Assert.That(session.SkillLoadout.GetEquipped(1), Is.EqualTo("skill_wuxing_auto"));

            Assert.That(session.SkillLoadout.TryAcquire(Row(session, "skill_ningqi_auto")), Is.True,
                "凡品本体可以购买（拥有与解锁互不影响）");
            Assert.That(session.SkillLoadout.TryEquip(Row(session, "skill_ningqi_auto"), 1), Is.True,
                "凡品（1）可以替换上品（2）：替换不再限制品级");
            Assert.That(session.SkillLoadout.GetEquipped(1), Is.EqualTo("skill_ningqi_auto"));
        }

        [Test]
        public void Equip_ReplaceOccupiedSlot_Refunds80Percent_AndResetsLevel()
        {
            var session = NewSession();
            session.Currencies.Add(CurrencyIds.SpiritStone, 10000);

            // 吐纳术升 2 级：累计升级消耗 = 12 × (1 + 1.15) = 25.8
            AcquireAndUpgrade(session, "skill_tuna_auto", 2); // 槽 1
            Assert.That(session.SkillLoadout.TryAcquire(Row(session, "skill_ningqi_auto")), Is.True,
                "先获得凝气诀本体（有空槽会自动进槽 2）");
            double stoneBefore = session.Currencies.Get(CurrencyIds.SpiritStone).ToDouble();

            Assert.That(session.SkillLoadout.TryEquip(Row(session, "skill_ningqi_auto"), 1), Is.True,
                "任意品级可替换到指定槽");

            Assert.That(session.SkillLoadout.GetEquipped(1), Is.EqualTo("skill_ningqi_auto"));
            Assert.That(session.SkillLoadout.GetEquipped(2), Is.Empty, "功法换槽后原槽清空");
            Assert.That(session.Upgrades.GetLevel("skill_tuna_auto"), Is.EqualTo(0), "换下者等级清零");
            Assert.That(session.SkillLoadout.IsOwned("skill_tuna_auto"), Is.True, "本体永久拥有，套装进度不回退");
            double refund = 25.8 * 0.8;
            Assert.That(session.Currencies.Get(CurrencyIds.SpiritStone).ToDouble(),
                Is.EqualTo(stoneBefore + refund).Within(1e-6),
                "返还 80% 累计升级消耗（购买价 12 沉没，不退）");
        }

        [Test]
        public void Equip_SlotsAreTypeAgnostic()
        {
            var session = NewSession();
            session.Currencies.Add(CurrencyIds.SpiritStone, 10000);

            // 故意打乱类型进槽：暴击→槽1、自动→槽2、点击→槽3
            AcquireAndUpgrade(session, "skill_tuna_crit");
            AcquireAndUpgrade(session, "skill_tuna_auto");
            AcquireAndUpgrade(session, "skill_tuna_tap");

            Assert.That(session.SkillLoadout.GetEquipped(1), Is.EqualTo("skill_tuna_crit"));
            Assert.That(session.SkillLoadout.GetEquipped(2), Is.EqualTo("skill_tuna_auto"));
            Assert.That(session.SkillLoadout.GetEquipped(3), Is.EqualTo("skill_tuna_tap"));
            Assert.That(session.SkillLoadout.GetEquippedSlot("skill_tuna_tap"), Is.EqualTo(3));
            Assert.That(session.SkillLoadout.GetActiveSet(), Is.Not.Null, "同一套三件任意槽位都成套");
            Assert.That(session.SkillLoadout.GetActiveBonus(StatIds.CultivationPerSec), Is.EqualTo(0.05).Within(1e-9),
                "吐纳套自动线 +5%");
        }

        [Test]
        public void SetBonus_RequiresAllThreeSlotsOfSameSet()
        {
            var session = NewSession();
            session.Currencies.Add(CurrencyIds.SpiritStone, 10000);

            // 两件不成套
            AcquireAndUpgrade(session, "skill_tuna_auto");
            AcquireAndUpgrade(session, "skill_tuna_tap");
            Assert.That(session.SkillLoadout.GetActiveSet(), Is.Null);

            // 第三件补齐 → 吐纳套（三属性各 +5%）
            AcquireAndUpgrade(session, "skill_tuna_crit");
            Assert.That(session.SkillLoadout.GetActiveBonus(StatIds.CultivationPerSec), Is.EqualTo(0.05).Within(1e-9));
            Assert.That(session.Stats.CultivationPerSec.ToDouble(), Is.EqualTo(1.0 + 2 * 1.05).Within(1e-6),
                "套内自动效果 ×1.05：秒产 = 1 + 2.1");

            // 混搭另一套点击功法 → 套装失效（三槽已满，需指定槽位替换）
            AcquireAndUpgrade(session, "skill_ningqi_tap");
            Assert.That(session.SkillLoadout.IsEquipped("skill_ningqi_tap"), Is.False, "三槽已满时新功法不自动装备");
            Assert.That(session.SkillLoadout.TryEquip(Row(session, "skill_ningqi_tap")), Is.False, "无空槽不能直接装备");
            Assert.That(session.SkillLoadout.TryEquip(Row(session, "skill_ningqi_tap"), 2), Is.True);
            Assert.That(session.SkillLoadout.GetActiveSet(), Is.Null, "混套不触发套装");
        }

        [Test]
        public void CritChance_ClampsAt75Percent()
        {
            var session = NewSession();
            session.Currencies.Add(CurrencyIds.SpiritStone, 1000);
            AcquireAndUpgrade(session, "skill_tuna_crit");

            // 无限叠概率修饰器：读取侧必须封顶 75%
            session.Stats.All.GetOrCreate(StatIds.CultivationCritChance)
                .AddModifier(StatModifier.Add(10, "test:overflow"));

            Assert.That(session.Stats.CultivationCritChance, Is.EqualTo(0.75).Within(1e-9));
        }

        [Test]
        public void MigrateLegacySave_MapsOldSkillIds_AndAutoEquips()
        {
            var save = new GameSaveData();
            save.run.upgrades.Add(new UpgradeLevel { id = "skill_dayan", level = 7 }); // 旧表 50 级上限
            save.run.upgrades.Add(new UpgradeLevel { id = "skill_tuna", level = 3 });
            save.run.upgrades.Add(new UpgradeLevel { id = "skill_leiting", level = 2 }); // v1 三功法齐全

            var session = NewSession(save);

            Assert.That(session.SkillLoadout.IsOwned("skill_tuna_auto"), Is.True, "旧大衍诀 → 吐纳术（自动线）");
            Assert.That(session.Upgrades.GetLevel("skill_tuna_auto"), Is.EqualTo(5), "等级 clamp 到新上限 5");
            Assert.That(session.SkillLoadout.GetEquipped(1), Is.EqualTo("skill_tuna_auto"), "迁移后自动装备");
            Assert.That(session.SkillLoadout.IsOwned("skill_tuna_tap"), Is.True, "旧吐纳术 → 导引术（点击线）");
            Assert.That(session.Upgrades.GetLevel("skill_tuna_tap"), Is.EqualTo(3));
            Assert.That(session.SkillLoadout.GetEquipped(2), Is.EqualTo("skill_tuna_tap"));
            Assert.That(session.Stats.CultivationPerSec.ToDouble(), Is.EqualTo(1.0 + 2 * 5 * 1.05).Within(1e-6),
                "迁移后三槽 tuna 成套：吐纳术 5 级 +2/级，套内效果 ×1.05");
        }

        [Test]
        public void Ascend_ClearsLoadout()
        {
            // 飞升境界条件：化神大圆满（与 AscensionTests.SessionWithPeak 同口径）；
            // 峰值修为 1e8 远超门槛（ascensionRequirement=1e7）。
            var session = NewSession(new GameSaveData
            {
                run = new RunData
                {
                    realmId = "realm_05",
                    subLevel = 4,
                    peakCultivation = BigNumberSave.From(new BigNumber(1e8))
                }
            });
            session.Currencies.Set(CurrencyIds.SpiritStone, 10000);
            AcquireAndUpgrade(session, "skill_tuna_auto");

            Assert.That(session.Ascend(), Is.Not.Null);

            Assert.That(session.Upgrades.GetLevel("skill_tuna_auto"), Is.EqualTo(0), "旧功法等级清零");
            Assert.That(session.Save.run.skillCopies.FindAll(c => c != null && c.value > 0), Has.Count.EqualTo(1),
                "飞升后重发一本凡品功法");
            Assert.That(session.SkillLoadout.GetEquippedIds(), Has.Count.EqualTo(1), "新功法自动进空槽");
        }
    }
}
