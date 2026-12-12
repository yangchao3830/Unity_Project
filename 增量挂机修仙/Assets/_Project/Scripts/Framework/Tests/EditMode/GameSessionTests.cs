using Game.Core;
using Game.Data;
using Game.Framework.Numbers;
using Game.Framework.Save;
using NUnit.Framework;
using UnityEditor;

namespace Game.Framework.Tests
{
    /// <summary>
    /// 一局游戏的集成测试：用真实配置表验证「产出 / 升级 / 突破门槛 / 离线 / 存档往返」。
    /// 这是 G3 主循环的验收标准 —— 这些用例过不了，游戏就是跑不起来。
    /// </summary>
    public class GameSessionTests
    {
        static GameConfigs LoadConfigs()
        {
            var manifest = AssetDatabase.LoadAssetAtPath<ConfigManifest>("Assets/_Project/Data/Json/ConfigManifest.asset");
            Assert.That(manifest, Is.Not.Null, "找不到 ConfigManifest，请先执行 Tools/配置/导出全部表");
            return GameConfigs.Load(manifest);
        }

        static GameSession NewSession(GameSaveData save = null) => GameSession.Create(LoadConfigs(), save);

        /// <summary>功法 v2：购买本体（空槽自动装备），之后才能升级/生效。</summary>
        static bool AcquireAndEquip(GameSession session, string skillId)
            => session.Configs.Skills.TryGet(skillId, out var row) && session.SkillLoadout.TryAcquire(row);

        [Test]
        public void NewGame_StartsAtFirstRealmWithZeroCultivation()
        {
            var session = NewSession();

            Assert.That(session.Realms.CurrentRealmId, Is.EqualTo("realm_01"));
            Assert.That(session.Currencies.Get(CurrencyIds.Cultivation).IsZero, Is.True);
            Assert.That(session.Currencies.Get(CurrencyIds.SpiritStone).IsZero, Is.True);
        }

        [Test]
        public void Tick_OneSecond_ProducesRealmBaseRate()
        {
            var session = NewSession();

            session.Tick(1.0);

            // realm_01 基础 1 修为/秒，0.5 灵石/秒（来自 GameConfig）；灵石增量四舍五入取整发放：0.5 → 1
            Assert.That(session.Currencies.Get(CurrencyIds.Cultivation).ToDouble(), Is.EqualTo(1.0).Within(1e-6));
            Assert.That(session.Currencies.Get(CurrencyIds.SpiritStone).ToDouble(), Is.EqualTo(1.0).Within(1e-6));
        }

        [Test]
        public void StartCultivationPerSec_MultipliesRealmBaseRate()
        {
            var configs = LoadConfigs();
            configs.Settings.startCultivationPerSec = 2.0;
            var session = GameSession.Create(configs);

            Assert.That(session.Stats.CultivationPerSec.ToDouble(), Is.EqualTo(2.0).Within(1e-6),
                "全局倍率 2 应把炼气基础 1 修为/秒放大到 2");
            Assert.That(session.Stats.CombatPower.ToDouble(), Is.EqualTo(200.0).Within(1e-6),
                "战力随实际秒产同步放大");

            session.Tick(1.0);
            Assert.That(session.Currencies.Get(CurrencyIds.Cultivation).ToDouble(), Is.EqualTo(2.0).Within(1e-6));
        }

        [Test]
        public void Upgrade_RaisesProduction()
        {
            var session = NewSession();
            session.Currencies.Add(CurrencyIds.SpiritStone, 1000);

            // 吐纳术（功法 v2 自动产出线）：花 12 获得本体，再花 12 升 1 级，每级 +2 修为产出
            Assert.That(AcquireAndEquip(session, "skill_tuna_auto"), Is.True);
            bool upgraded = session.Upgrades.TryUpgrade("skill_tuna_auto");

            Assert.That(upgraded, Is.True);
            Assert.That(session.Stats.CultivationPerSec.ToDouble(), Is.EqualTo(3.0).Within(1e-6));

            session.Tick(1.0);
            Assert.That(session.Currencies.Get(CurrencyIds.Cultivation).ToDouble(), Is.EqualTo(3.0).Within(1e-6));
        }

        [Test]
        public void Upgrade_DeductsSpiritStone()
        {
            var session = NewSession();
            session.Currencies.Add(CurrencyIds.SpiritStone, 24); // 获得 12 + 升级 12 正好花光

            Assert.That(AcquireAndEquip(session, "skill_tuna_auto"), Is.True);
            Assert.That(session.Upgrades.TryUpgrade("skill_tuna_auto"), Is.True);

            Assert.That(session.Currencies.Get(CurrencyIds.SpiritStone).IsZero, Is.True);
        }

        [Test]
        public void BreakthroughRequirement_MatchesConfigFormula()
        {
            var session = NewSession();

            // realm_01: 门槛直接取 base（growth=1）= 3000
            Assert.That(session.Realms.GetBreakthroughRequirement().ToDouble(), Is.EqualTo(3000).Within(1e-6));

            // 渡劫要求「本境界满层」：没满层时修为再高也不能渡劫
            Assert.That(session.Realms.CanAttemptBreakthrough(3000), Is.False, "炼气一层不能直接渡劫");

            session.Realms.SetSubLevel(session.Realms.SubLevelCount);
            Assert.That(session.Realms.CanAttemptBreakthrough(2999), Is.False);
            Assert.That(session.Realms.CanAttemptBreakthrough(3000), Is.True);
        }

        [Test]
        public void Offline_OneHour_AddsExpectedGain()
        {
            var session = NewSession();
            long now = 1_800_000_000;

            var result = session.ApplyOffline(now - 3600, now);

            Assert.That(result.EffectiveSeconds, Is.EqualTo(3600).Within(1e-6));
            Assert.That(result.Gain.ToDouble(), Is.EqualTo(1_800).Within(1e-3), "离线效率 50%：1/秒 × 3600 秒 × 0.5");
            // 全程自动进阶：1800 修为推 6 步到炼气七层(−1550)，下一层 600 不够
            Assert.That(session.Realms.CurrentRealmId, Is.EqualTo("realm_01"), "新数值下 1 小时离线推不出炼气");
            Assert.That(session.Realms.SubLevel, Is.EqualTo(7), "剩余修为停在炼气七层");
            Assert.That(session.Currencies.Get(CurrencyIds.Cultivation).ToDouble(),
                Is.EqualTo(1_800 - 1_550).Within(0.1),
                "剩余修为 = 收益 − 炼气前六层(50+100+200+300+400+500)");
        }

        [Test]
        public void Offline_IsCappedAtConfigHours()
        {
            var session = NewSession();
            long now = 1_800_000_000;

            // 20 小时离线，配置上限 8 小时
            var result = session.ApplyOffline(now - 20 * 3600, now);

            Assert.That(result.WasCapped, Is.True);
            Assert.That(result.EffectiveSeconds, Is.EqualTo(8 * 3600).Within(1e-6));
            // 离线效率 50% → 14400 修为：爬满炼气(−6650)、进筑基(−3000)、筑基两段(−1600−2400) = 剩 750；第三段 3600 不够
            Assert.That(session.Realms.CurrentRealmId, Is.EqualTo("realm_02"));
            Assert.That(session.Realms.SubLevel, Is.EqualTo(3), "筑基剩余修为不够第三段(3600)，停在第三层");
            Assert.That(session.Currencies.Get(CurrencyIds.Cultivation).ToDouble(), Is.EqualTo(750).Within(0.1));
        }

        [Test]
        public void Offline_AlsoAddsSpiritStone()
        {
            var session = NewSession();
            long now = 1_800_000_000;

            session.ApplyOffline(now - 3600, now);

            Assert.That(session.Currencies.Get(CurrencyIds.SpiritStone).ToDouble(), Is.EqualTo(900).Within(1e-3),
                "离线效率 50%：0.5/秒 × 3600 秒 × 0.5");
        }

        [Test]
        public void Offline_ExposesBothGainsForTheSummaryDialog()
        {
            // 离线弹窗要同时展示修为与灵石收益，所以两份结果都要留在 session 上
            var session = NewSession();
            long now = 1_800_000_000;

            session.ApplyOffline(now - 2 * 3600, now);

            Assert.That(session.LastOfflineResult.Gain.ToDouble(), Is.EqualTo(3_600).Within(1e-3));
            Assert.That(session.LastOfflineStoneResult.Gain.ToDouble(), Is.EqualTo(1_800).Within(1e-3));
            Assert.That(session.LastOfflineStoneResult.EffectiveSeconds,
                Is.EqualTo(session.LastOfflineResult.EffectiveSeconds).Within(1e-6));
        }

        [Test]
        public void ManualCultivation_StopsPassiveGain()
        {
            // 挂机状态切到「手动」后不再自动涨修为，但切回自动立刻恢复
            var session = NewSession();
            session.AutoCultivate = false;

            session.Tick(10);
            Assert.That(session.Currencies.Get(CurrencyIds.Cultivation).IsZero, Is.True);

            session.AutoCultivate = true;
            session.Tick(1);
            Assert.That(session.Currencies.Get(CurrencyIds.Cultivation).ToDouble(), Is.EqualTo(1).Within(1e-6));
        }

        [Test]
        public void SaveRoundTrip_PreservesProgress()
        {
            var session = NewSession();
            session.Currencies.Add(CurrencyIds.SpiritStone, 1000);
            AcquireAndEquip(session, "skill_tuna_auto");
            session.Upgrades.TryUpgrade("skill_tuna_auto");
            session.Tick(120); // 累计修为

            var storage = new MemorySaveStorage();
            var manager = new SaveManager<GameSaveData>(storage, "save", 1, () => new GameSaveData());
            manager.Save(session.ExportSave(), 1_800_000_000);

            Assert.That(manager.TryLoad(out var loaded, out var error), Is.True, error);

            var restored = GameSession.Create(LoadConfigs(), loaded);

            Assert.That(restored.Upgrades.GetLevel("skill_tuna_auto"), Is.EqualTo(1));
            Assert.That(restored.SkillLoadout.IsOwned("skill_tuna_auto"), Is.True, "功法本体拥有状态随存档往返");
            Assert.That(restored.Currencies.Get(CurrencyIds.Cultivation).ToDouble(),
                Is.EqualTo(session.Currencies.Get(CurrencyIds.Cultivation).ToDouble()).Within(1e-6));
            Assert.That(restored.Stats.CultivationPerSec.ToDouble(), Is.EqualTo(3.0).Within(1e-6));
        }

        [Test]
        public void Unlock_CorePanelsAvailableFromStart()
        {
            var session = NewSession();

            // 功法 / 丹药（无门槛）/ 洞府 / 法宝 / 秘境 开局就能用
            Assert.That(session.Unlocks.IsUnlocked("gongfa"), Is.True);
            Assert.That(session.Unlocks.IsUnlocked("dongfu"), Is.True);
            Assert.That(session.Unlocks.IsUnlocked("artifact"), Is.True);
            Assert.That(session.Unlocks.IsUnlocked("secret"), Is.True);

            // 镇妖塔仍按境界开放
            Assert.That(session.Unlocks.IsUnlocked("tower"), Is.False);
        }

        [Test]
        public void LargeNumbers_SurviveSaveRoundTrip()
        {
            // 修为到 1e40 时存档必须保住精度（double 会直接丢整数位）
            // 用大乘境：无下一境、不细分，全程自动进阶不会消化掉这笔修为
            var save = new GameSaveData();
            save.run.realmId = "realm_08";
            save.run.cultivation = BigNumberSave.From(new BigNumber(1.2345678901234, 40));

            var session = GameSession.Create(LoadConfigs(), save);

            Assert.That(session.Currencies.Get(CurrencyIds.Cultivation).Exponent, Is.EqualTo(40));
            Assert.That(session.Currencies.Get(CurrencyIds.Cultivation).Mantissa,
                Is.EqualTo(1.2345678901234).Within(1e-9));
        }
    }
}
