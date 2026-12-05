using System.Collections.Generic;
using Game.Core;
using Game.Data;
using Game.Framework.Numbers;
using NUnit.Framework;
using UnityEditor;

namespace Game.Framework.Tests
{
    /// <summary>
    /// 法宝融合（设计 §4）：逐条独立判定、失败消耗素材、同属性只升不降、槽满换属性、
    /// 越级减半、幸运值保底、零可判定词条拒绝且不消耗。
    /// </summary>
    public class ArtifactFusionTests
    {
        static GameConfigs LoadConfigs()
        {
            var manifest = AssetDatabase.LoadAssetAtPath<ConfigManifest>("Assets/_Project/Data/Json/ConfigManifest.asset");
            Assert.That(manifest, Is.Not.Null);
            return GameConfigs.Load(manifest);
        }

        static ArtifactInstanceSave Make(long uid, string id, params (string statId, int tier)[] affixes)
        {
            var inst = new ArtifactInstanceSave { uid = uid, id = id };
            foreach (var a in affixes)
                inst.affixes.Add(new ArtifactAffixSave { statId = a.statId, tier = a.tier });
            return inst;
        }

        static GameSession SessionWith(params ArtifactInstanceSave[] instances)
        {
            var save = new GameSaveData();
            save.EnsureArtifactSlots();
            save.meta.artifactInstances.AddRange(instances);
            return GameSession.Create(LoadConfigs(), save);
        }

        /// <summary>固定随机序列（每次调用取下一个，[0,1)）；耗尽后返回 1.0（必败）。</summary>
        static void SetRolls(GameSession session, params double[] rolls)
        {
            var queue = new Queue<double>(rolls);
            session.RandomSource = () => queue.Count > 0 ? queue.Dequeue() : 1.0;
        }

        static ArtifactInstanceSave Find(GameSession session, long uid)
            => session.Save.meta.artifactInstances.Find(i => i.uid == uid);

        // ---------------- 附生（进空槽） ----------------

        [Test]
        public void Fuse_NewAffix_Success_AddsAndConsumesMaterial()
        {
            var session = SessionWith(
                Make(1, "artifact_4_cult_auto"),
                Make(2, "artifact_4_cult_tap", (StatIds.CultivationPerTap, 2)));
            SetRolls(session, 0.29); // 30% → 命中

            ArtifactFuseResult result = session.FuseArtifact(1, 2);

            Assert.That(result.ok, Is.True);
            Assert.That(result.successCount, Is.EqualTo(1));
            var main = Find(session, 1);
            Assert.That(main.affixes, Has.Count.EqualTo(1));
            Assert.That(main.affixes[0].statId, Is.EqualTo(StatIds.CultivationPerTap));
            Assert.That(main.affixes[0].tier, Is.EqualTo(2));
            Assert.That(Find(session, 2), Is.Null, "素材被消耗");
            Assert.That(main.fuseLuck, Is.EqualTo(0), "成功清零");
        }

        [Test]
        public void Fuse_NewAffix_Fail_ConsumesMaterial_AndAddsLuck()
        {
            var session = SessionWith(
                Make(1, "artifact_4_cult_auto"),
                Make(2, "artifact_4_cult_tap", (StatIds.CultivationPerTap, 2)));
            SetRolls(session, 0.31); // 30% → 必败（31 >= 30）

            ArtifactFuseResult result = session.FuseArtifact(1, 2);

            Assert.That(result.ok, Is.True, "存在可判定词条就算一次融合");
            Assert.That(result.successCount, Is.EqualTo(0));
            Assert.That(Find(session, 1).affixes, Is.Empty, "主法宝不变");
            Assert.That(Find(session, 2), Is.Null, "失败也消耗素材");
            Assert.That(Find(session, 1).fuseLuck, Is.EqualTo(10), "失败累积幸运值");
        }

        // ---------------- 同属性升档（只升不降） ----------------

        [Test]
        public void Fuse_Upgrade_Success_RaisesTier()
        {
            var session = SessionWith(
                Make(1, "artifact_4_cult_auto", (StatIds.CombatPower, 1)),
                Make(2, "artifact_4_power", (StatIds.CombatPower, 3)));
            SetRolls(session, 0.0);

            Assert.That(session.FuseArtifact(1, 2).ok, Is.True);

            var main = Find(session, 1);
            Assert.That(main.affixes, Has.Count.EqualTo(1), "升档不占新槽");
            Assert.That(main.affixes[0].tier, Is.EqualTo(3));
            Assert.That(main.affixes[0].statId, Is.EqualTo(StatIds.CombatPower));
        }

        [Test]
        public void Fuse_Upgrade_Fail_KeepsOriginalTier()
        {
            var session = SessionWith(
                Make(1, "artifact_4_cult_auto", (StatIds.CombatPower, 1)),
                Make(2, "artifact_4_power", (StatIds.CombatPower, 3)));
            SetRolls(session, 0.99);

            Assert.That(session.FuseArtifact(1, 2).ok, Is.True);

            var main = Find(session, 1);
            Assert.That(main.affixes[0].tier, Is.EqualTo(1), "主法宝不会因失败变差");
            Assert.That(main.fuseLuck, Is.EqualTo(10));
            Assert.That(Find(session, 2), Is.Null);
        }

        [Test]
        public void Fuse_SameStatNotHigher_Refused_NoConsumption()
        {
            var session = SessionWith(
                Make(1, "artifact_2_power", (StatIds.CombatPower, 3)),
                Make(2, "artifact_2_power", (StatIds.CombatPower, 2)));

            ArtifactFuseResult result = session.FuseArtifact(1, 2);

            Assert.That(result.ok, Is.False, "同属性档位不高于主法宝，不可覆盖");
            Assert.That(result.reason, Is.Not.Empty);
            Assert.That(Find(session, 2), Is.Not.Null, "零可判定词条不消耗素材");
            Assert.That(Find(session, 1).affixes[0].tier, Is.EqualTo(3));
            Assert.That(Find(session, 1).fuseLuck, Is.EqualTo(0));
        }

        // ---------------- 越级与幸运值 ----------------

        [Test]
        public void Fuse_CrossTier_HalvesRate_AndBoundaryHolds()
        {
            var session = SessionWith(
                Make(1, "artifact_2_cult_auto"),
                Make(2, "artifact_3_cult_tap", (StatIds.CultivationPerTap, 1)));

            ArtifactFusePlan plan = session.PreviewFuseArtifact(1, 2);
            Assert.That(plan.gap, Is.EqualTo(1));
            Assert.That(plan.rolls, Has.Count.EqualTo(1));
            Assert.That(plan.rolls[0].ratePercent, Is.EqualTo(15), "素材高一级 → 15%");

            SetRolls(session, 0.149);
            Assert.That(session.FuseArtifact(1, 2).successCount, Is.EqualTo(1), "14.9% < 15% 命中");
        }

        [Test]
        public void Fuse_CrossTier_AtRate_Fails()
        {
            var session = SessionWith(
                Make(1, "artifact_2_cult_auto"),
                Make(2, "artifact_3_cult_tap", (StatIds.CultivationPerTap, 1)));
            SetRolls(session, 0.16);

            ArtifactFuseResult result = session.FuseArtifact(1, 2);
            Assert.That(result.plan.rolls[0].ratePercent, Is.EqualTo(15));
            Assert.That(result.successCount, Is.EqualTo(0));
        }

        [Test]
        public void Fuse_Luck_RaisesRate_AndCapsAt100()
        {
            var main = Make(1, "artifact_4_cult_auto");
            main.fuseLuck = 10;
            var session = SessionWith(main, Make(2, "artifact_4_cult_tap", (StatIds.CultivationPerTap, 1)));

            Assert.That(session.PreviewFuseArtifact(1, 2).rolls[0].ratePercent, Is.EqualTo(40));

            Assert.That(ArtifactFusionResolver.EffectiveRate(30, 80), Is.EqualTo(100), "附生率封顶 100");
            Assert.That(ArtifactFusionResolver.EffectiveRate(30, 0), Is.EqualTo(30));
        }

        [Test]
        public void Fuse_AllFail_AddsLuckPerRoll_ThenSuccessResets()
        {
            var session = SessionWith(
                Make(1, "artifact_4_cult_auto"),
                Make(2, "artifact_4_cult_tap", (StatIds.CultivationPerTap, 1), (StatIds.CombatPower, 1)),
                Make(3, "artifact_4_cult_crit", (StatIds.SpiritStonePerTap, 1)));

            SetRolls(session, 0.99, 0.99);
            ArtifactFuseResult first = session.FuseArtifact(1, 2);
            Assert.That(first.successCount, Is.EqualTo(0));
            Assert.That(Find(session, 1).fuseLuck, Is.EqualTo(20), "全部失败 +10% × 2 条");

            SetRolls(session, 0.0);
            ArtifactFuseResult second = session.FuseArtifact(1, 3);
            Assert.That(second.successCount, Is.EqualTo(1));
            Assert.That(Find(session, 1).fuseLuck, Is.EqualTo(0), "任一条成功清零");
        }

        [Test]
        public void Fuse_Luck_DoesNotExceed100()
        {
            // 越级 +3 的基础率只有 4%，幸运 95 时有效附生率 99%；再失败一次会 +10，但封顶 100。
            var main = Make(1, "artifact_1_cult_auto"); // 凡品 1 槽
            main.fuseLuck = 95;
            var session = SessionWith(main, Make(2, "artifact_4_cult_tap", (StatIds.CultivationPerTap, 1)));
            SetRolls(session, 0.999);

            ArtifactFuseResult result = session.FuseArtifact(1, 2);

            Assert.That(result.plan.rolls[0].ratePercent, Is.EqualTo(99), "4 + 95 = 99，未封顶");
            Assert.That(result.successCount, Is.EqualTo(0));
            Assert.That(Find(session, 1).fuseLuck, Is.EqualTo(100), "幸运值封顶 100");
        }

        // ---------------- 空槽不足时高档优先 ----------------

        [Test]
        public void Fuse_FreeSlotScarce_HighTierFirst_OthersBlocked()
        {
            var session = SessionWith(
                Make(1, "artifact_3_cult_auto", (StatIds.CultivationPerSec, 1)),
                Make(2, "artifact_3_cult_tap",
                    (StatIds.CultivationPerTap, 1),
                    (StatIds.CombatPower, 3)));

            ArtifactFusePlan plan = session.PreviewFuseArtifact(1, 2);

            Assert.That(plan.rolls, Has.Count.EqualTo(1), "空槽只有 1 个");
            Assert.That(plan.rolls[0].statId, Is.EqualTo(StatIds.CombatPower), "档位高的先占槽");
            Assert.That(plan.rolls[0].tier, Is.EqualTo(3));

            ArtifactFuseRoll blocked = plan.blocked.Find(b => b.statId == StatIds.CultivationPerTap);
            Assert.That(blocked, Is.Not.Null);
            Assert.That(blocked.kind, Is.EqualTo(ArtifactFuseKind.BlockedNoSlot));
        }

        // ---------------- 槽满换属性 ----------------

        [Test]
        public void Fuse_Swap_Success_ReplacesTarget()
        {
            var session = SessionWith(
                Make(1, "artifact_4_cult_auto",
                    (StatIds.SpiritStonePerSec, 1),
                    (StatIds.SpiritStonePerTap, 1),
                    (StatIds.CombatPower, 1)),
                Make(2, "artifact_1_cult_auto", (StatIds.CultivationPerSec, 3)));
            SetRolls(session, 0.29);

            ArtifactFuseResult result = session.FuseArtifact(1, 2, StatIds.CultivationPerSec, StatIds.CombatPower);

            Assert.That(result.ok, Is.True);
            Assert.That(result.successCount, Is.EqualTo(1));
            var main = Find(session, 1);
            Assert.That(main.affixes, Has.Count.EqualTo(3), "换属性不增加槽位");
            Assert.That(main.affixes[2].statId, Is.EqualTo(StatIds.CultivationPerSec));
            Assert.That(main.affixes[2].tier, Is.EqualTo(3), "允许降档 / 换属性");
            Assert.That(Find(session, 2), Is.Null);
        }

        [Test]
        public void Fuse_Swap_Fail_KeepsTarget()
        {
            var session = SessionWith(
                Make(1, "artifact_4_cult_auto",
                    (StatIds.SpiritStonePerSec, 1),
                    (StatIds.SpiritStonePerTap, 1),
                    (StatIds.CombatPower, 1)),
                Make(2, "artifact_1_cult_auto", (StatIds.CultivationPerSec, 3)));
            SetRolls(session, 0.31);

            ArtifactFuseResult result = session.FuseArtifact(1, 2, StatIds.CultivationPerSec, StatIds.CombatPower);

            Assert.That(result.successCount, Is.EqualTo(0));
            var main = Find(session, 1);
            Assert.That(main.affixes[2].statId, Is.EqualTo(StatIds.CombatPower), "原词条保留");
            Assert.That(main.affixes[2].tier, Is.EqualTo(1));
            Assert.That(main.fuseLuck, Is.EqualTo(10));
            Assert.That(Find(session, 2), Is.Null);
        }

        [Test]
        public void Fuse_Swap_NotOffered_WhenFreeSlotExists()
        {
            var session = SessionWith(
                Make(1, "artifact_3_cult_auto", (StatIds.CultivationPerSec, 1)),
                Make(2, "artifact_3_cult_tap", (StatIds.CultivationPerTap, 1)));

            ArtifactFusePlan plan = session.PreviewFuseArtifact(1, 2);

            Assert.That(plan.CanSwap, Is.False, "有空槽时不开放换属性");
            Assert.That(plan.rolls, Has.Count.EqualTo(1));
            Assert.That(plan.rolls[0].kind, Is.EqualTo(ArtifactFuseKind.New));
        }

        [Test]
        public void Fuse_SwapTargets_ExcludeUpgradedAffix()
        {
            var session = SessionWith(
                Make(1, "artifact_4_cult_auto",
                    (StatIds.CombatPower, 1),
                    (StatIds.SpiritStonePerSec, 1),
                    (StatIds.SpiritStonePerTap, 1)),
                Make(2, "artifact_4_power",
                    (StatIds.CombatPower, 3),
                    (StatIds.CultivationPerSec, 1)));

            ArtifactFusePlan plan = session.PreviewFuseArtifact(1, 2);

            Assert.That(plan.rolls.Exists(r => r.kind == ArtifactFuseKind.Upgrade && r.statId == StatIds.CombatPower), Is.True);
            Assert.That(plan.swapSources.Exists(s => s.statId == StatIds.CultivationPerSec), Is.True);
            Assert.That(plan.swapTargets.Exists(t => t.statId == StatIds.CombatPower), Is.False, "本次升档的词条不能再当替换目标");
            Assert.That(plan.swapTargets, Has.Count.EqualTo(2));
        }

        // ---------------- 防呆 / 兼容 ----------------

        [Test]
        public void Fuse_NoAffixes_Refused_NoConsumption()
        {
            var session = SessionWith(
                Make(1, "artifact_4_cult_auto"),
                Make(2, "artifact_4_cult_tap"));

            ArtifactFuseResult result = session.FuseArtifact(1, 2);

            Assert.That(result.ok, Is.False);
            Assert.That(Find(session, 2), Is.Not.Null, "没有可判定词条不消耗素材");
        }

        [Test]
        public void Fuse_EquippedMaterial_Refused()
        {
            var session = SessionWith(
                Make(1, "artifact_4_cult_auto"),
                Make(2, "artifact_4_cult_tap", (StatIds.CultivationPerTap, 1)));
            session.Save.run.equippedArtifactIds[0] = "2";

            Assert.That(session.FuseArtifact(1, 2).ok, Is.False, "上阵件不作素材");
            Assert.That(Find(session, 2), Is.Not.Null);
        }

        [Test]
        public void Fuse_IsFree_NoCurrencyRequired()
        {
            var session = SessionWith(
                Make(1, "artifact_3_cult_auto"),
                Make(2, "artifact_1_cult_tap", (StatIds.CultivationPerTap, 1)));
            SetRolls(session, 0.0);
            Assert.That(session.Currencies.Get(CurrencyIds.SpiritStone).IsZero, Is.True);

            Assert.That(session.FuseArtifact(1, 2).ok, Is.True, "零余额也能融合");
            Assert.That(session.Currencies.Get(CurrencyIds.SpiritStone).IsZero, Is.True, "融合不扣灵石");
            Assert.That(session.Currencies.Has("artifact_shard"), Is.False, "碎片货币已移除");
        }

        [Test]
        public void Preview_MatchesExecution()
        {
            var session = SessionWith(
                Make(1, "artifact_4_cult_auto"),
                Make(2, "artifact_4_cult_tap", (StatIds.CultivationPerTap, 1), (StatIds.CombatPower, 3)));
            SetRolls(session, 0.15, 0.99);

            ArtifactFusePlan preview = session.PreviewFuseArtifact(1, 2);
            ArtifactFuseResult result = session.FuseArtifact(1, 2);

            Assert.That(result.plan.rolls, Has.Count.EqualTo(preview.rolls.Count));
            for (int i = 0; i < preview.rolls.Count; i++)
            {
                Assert.That(result.plan.rolls[i].statId, Is.EqualTo(preview.rolls[i].statId));
                Assert.That(result.plan.rolls[i].ratePercent, Is.EqualTo(preview.rolls[i].ratePercent));
            }
        }

        // ---------------- 分解（规则不变） ----------------

        [Test]
        public void Decompose_GrantsStoneByTier_AndConsumesInstance()
        {
            var session = SessionWith(Make(1, "artifact_3_power")); // 珍品 → 灵石 5000

            Assert.That(session.TryDecomposeArtifact(1), Is.True);
            Assert.That(session.Currencies.Get(CurrencyIds.SpiritStone).ToDouble(), Is.EqualTo(5000).Within(1e-6));
            Assert.That(session.Save.meta.artifactInstances, Is.Empty, "实例连词条整体消耗");
        }

        [Test]
        public void Decompose_EquippedArtifact_Refused()
        {
            var session = SessionWith(Make(1, "artifact_1_cult_auto"));
            session.Save.run.equippedArtifactIds[0] = "1";

            Assert.That(session.TryDecomposeArtifact(1), Is.False, "上阵法宝不可分解");
            Assert.That(session.Save.meta.artifactInstances, Has.Count.EqualTo(1));
        }
    }
}
