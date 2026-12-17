using System.Collections.Generic;
using Game.Core;
using Game.Data;
using Game.Framework.Numbers;
using Game.UI;
using NUnit.Framework;
using UnityEditor;

namespace Game.Framework.Tests
{
    /// <summary>
    /// 修炼图鉴集齐（10/10）通关弹窗回归：
    /// 1. 收满 10 部才触发；2. 只触发一次（标记进存档，往返后不再弹）；3. 差一部不触发；
    /// 4. 弹窗数据复用现有统计（本轮累计修为 / 灵石余额 / meta 累计飞升）。
    /// </summary>
    public class CodexMilestoneTests
    {
        static GameConfigs LoadConfigs()
        {
            var manifest = AssetDatabase.LoadAssetAtPath<ConfigManifest>("Assets/_Project/Data/Json/ConfigManifest.asset");
            Assert.That(manifest, Is.Not.Null);
            return GameConfigs.Load(manifest);
        }

        /// <summary>天赋点一次性给足（10 部合计 5115 点），让兑换只受图鉴表约束。</summary>
        static GameSession NewSession()
        {
            var session = GameSession.Create(LoadConfigs(), new GameSaveData());
            session.Currencies.Set(CurrencyIds.TalentPoints, 20000);
            return session;
        }

        static List<string> CodexIds(GameSession session)
        {
            var ids = new List<string>();
            foreach (CodexRow row in session.AscensionCodex.Definitions) ids.Add(row.id);
            return ids;
        }

        /// <summary>按表内顺序兑换前 count 部（价格从低到高，余额一定够）。</summary>
        static void BuyFirst(GameSession session, int count)
        {
            List<string> ids = CodexIds(session);
            for (int i = 0; i < count; i++)
                Assert.That(session.AscensionCodex.TryPurchase(ids[i]), Is.True, "兑换失败：" + ids[i]);
        }

        [Test]
        public void BelowTarget_DoesNotTrigger()
        {
            var session = NewSession();
            BuyFirst(session, CodexMilestoneSystem.TargetCount - 1);

            Assert.That(session.AscensionCodex.OwnedCount, Is.EqualTo(CodexMilestoneSystem.TargetCount - 1));
            Assert.That(session.CodexMilestone.IsReached, Is.False);
            Assert.That(session.CodexMilestone.ShouldShow, Is.False, "差一部图鉴不应弹通关庆祝");
        }

        [Test]
        public void ReachingTarget_TriggersExactlyOnce()
        {
            var session = NewSession();
            BuyFirst(session, CodexMilestoneSystem.TargetCount - 1);
            Assert.That(session.CodexMilestone.ShouldShow, Is.False, "第 9 部还不弹");

            // 兑换第 10 部：正好集齐
            List<string> ids = CodexIds(session);
            Assert.That(session.AscensionCodex.TryPurchase(ids[CodexMilestoneSystem.TargetCount - 1]), Is.True);

            Assert.That(session.CodexMilestone.IsReached, Is.True);
            Assert.That(session.CodexMilestone.ShouldShow, Is.True, "集齐 10 部应当触发通关弹窗");

            // 文案常量表接线：正文包含三项统计标签
            string body = CodexMilestoneText.BuildBody(session.CodexMilestone.BuildReport());
            Assert.That(body, Does.Contain("累计修为"));
            Assert.That(body, Does.Contain("累计灵石"));
            Assert.That(body, Does.Contain("累计飞升"));

            session.CodexMilestone.MarkShown();
            Assert.That(session.CodexMilestone.ShouldShow, Is.False, "已展示过不再弹");

            // 标记在永久区：存档往返后仍不弹
            GameSession restored = GameSession.Create(LoadConfigs(), session.ExportSave());
            Assert.That(restored.Save.meta.codexMilestoneShown, Is.True);
            Assert.That(restored.CodexMilestone.ShouldShow, Is.False, "存档往返后也不应重弹");
        }

        [Test]
        public void Report_ReusesExistingStats()
        {
            var session = NewSession();
            BuyFirst(session, CodexMilestoneSystem.TargetCount);

            // 口径：开局至今累计获得的修为 / 灵石（跨飞升不清零）、meta 累计飞升次数
            double cultivationBefore = session.TotalCultivationEarned.ToDouble();
            double stoneBefore = session.TotalSpiritStoneEarned.ToDouble();
            session.Currencies.Add(CurrencyIds.Cultivation, new BigNumber(3e6));
            session.Currencies.Add(CurrencyIds.SpiritStone, new BigNumber(12345));
            session.Save.meta.ascensionCount = 7;

            CodexMilestoneReport report = session.CodexMilestone.BuildReport();
            Assert.That(report.TotalCultivation.ToDouble(),
                Is.EqualTo(cultivationBefore + 3e6).Within(1e-6), "修为取跨飞升累计获得口径");
            Assert.That(report.SpiritStone.ToDouble(),
                Is.EqualTo(stoneBefore + 12345).Within(1e-6), "灵石取累计赚取口径");
            Assert.That(report.AscensionCount, Is.EqualTo(7), "飞升次数取 meta 累计值");
        }

        [Test]
        public void LifetimeEarned_SurvivesAscensionAndSaveRoundTrip()
        {
            // 化神大圆满 + 累计 1e7 → 可飞升
            var session = GameSession.Create(LoadConfigs(), new GameSaveData
            {
                run = new RunData { realmId = "realm_05", subLevel = 4 }
            });
            session.Currencies.Add(CurrencyIds.Cultivation, new BigNumber(1e7));
            session.Currencies.Add(CurrencyIds.SpiritStone, new BigNumber(50000));

            double earnedCultivation = session.TotalCultivationEarned.ToDouble();
            double earnedStone = session.TotalSpiritStoneEarned.ToDouble();
            Assert.That(session.CanAscend, Is.True, "化神大圆满 + 累计 1e7 应可飞升");

            session.Ascend();

            Assert.That(session.TotalCultivationGained.IsZero, Is.True, "本轮累计修为飞升清零");
            Assert.That(session.TotalCultivationEarned.ToDouble(),
                Is.EqualTo(earnedCultivation).Within(1e-6), "跨飞升累计修为不清零");
            Assert.That(session.TotalSpiritStoneEarned.ToDouble(),
                Is.EqualTo(earnedStone).Within(1e-6), "跨飞升累计灵石不清零");

            GameSession restored = GameSession.Create(LoadConfigs(), session.ExportSave());
            Assert.That(restored.TotalCultivationEarned.ToDouble(),
                Is.EqualTo(earnedCultivation).Within(1e-6), "累计修为随存档往返保留");
            Assert.That(restored.TotalSpiritStoneEarned.ToDouble(),
                Is.EqualTo(earnedStone).Within(1e-6), "累计灵石随存档往返保留");
        }
    }
}
