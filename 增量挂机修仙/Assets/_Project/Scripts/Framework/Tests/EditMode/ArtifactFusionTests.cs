using Game.Core;
using Game.Data;
using Game.Framework.Numbers;
using NUnit.Framework;
using UnityEditor;

namespace Game.Framework.Tests
{
    /// <summary>法宝融合/分解（T5，设计 §4/§9-6）：词条转移、同词条不叠加、素材消耗、槽满拒绝；融合免费、分解产灵石。</summary>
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

        [Test]
        public void Fuse_TransfersAffixes_AndConsumesMaterial()
        {
            // 珍品主法宝（2 槽，已有 1 条）+ 素材 2 条不同 statId → 只转入 1 条（槽满即停）
            var session = SessionWith(
                Make(1, "artifact_3_cult_auto", (StatIds.CultivationPerSec, 2)),
                Make(2, "artifact_1_power", (StatIds.SpiritStonePerTap, 1), (StatIds.CombatPower, 3)));

            Assert.That(session.TryFuseArtifact(1, 2), Is.True);

            var main = session.Save.meta.artifactInstances.Find(i => i.uid == 1);
            Assert.That(main.affixes, Has.Count.EqualTo(2), "转入 1 条（槽 2 满即停，素材第 2 条丢弃）");
            Assert.That(main.affixes[1].statId, Is.EqualTo(StatIds.SpiritStonePerTap), "词条属性保留");
            Assert.That(main.affixes[1].tier, Is.EqualTo(1), "词条档位保留");
            Assert.That(session.Save.meta.artifactInstances.Find(i => i.uid == 2), Is.Null, "素材法宝被消耗");
        }

        [Test]
        public void Fuse_SameStatIdAffix_Skipped_NotStacked()
        {
            var session = SessionWith(
                Make(1, "artifact_3_cult_auto", (StatIds.CultivationPerSec, 3)),
                Make(2, "artifact_1_cult_tap", (StatIds.CultivationPerSec, 2), (StatIds.CultivationCritMultiplier, 1)));

            Assert.That(session.TryFuseArtifact(1, 2), Is.True);

            var main = session.Save.meta.artifactInstances.Find(i => i.uid == 1);
            Assert.That(main.affixes, Has.Count.EqualTo(2), "同 statId 词条跳过，另一条转入");
            Assert.That(main.affixes[1].statId, Is.EqualTo(StatIds.CultivationCritMultiplier), "同词条不叠加，随素材消失");
            Assert.That(session.Save.meta.artifactInstances.Find(i => i.uid == 2), Is.Null);
        }

        [Test]
        public void Fuse_SlotsFull_Refused_ZeroChange()
        {
            var session = SessionWith(
                Make(1, "artifact_4_power",
                    (StatIds.CultivationPerSec, 1), (StatIds.CultivationPerTap, 1), (StatIds.CombatPower, 2)),
                Make(2, "artifact_1_cult_tap", (StatIds.SpiritStonePerTap, 1)));

            Assert.That(session.TryFuseArtifact(1, 2), Is.False, "词条槽已满不可融合");
            Assert.That(session.Save.meta.artifactInstances.Find(i => i.uid == 2), Is.Not.Null, "素材不被消耗");
            Assert.That(session.Save.meta.artifactInstances.Find(i => i.uid == 1).affixes, Has.Count.EqualTo(3),
                "主法宝词条不变");
        }

        [Test]
        public void Fuse_IsFree_NoCurrencyRequired()
        {
            // 融合不消耗任何货币：零余额也能成功，且不会产生已废弃的碎片货币
            var session = SessionWith(
                Make(1, "artifact_3_cult_auto"),
                Make(2, "artifact_1_cult_tap", (StatIds.CultivationPerTap, 1)));
            Assert.That(session.Currencies.Get(CurrencyIds.SpiritStone).IsZero, Is.True);

            Assert.That(session.TryFuseArtifact(1, 2), Is.True, "零余额也能融合");
            Assert.That(session.Currencies.Get(CurrencyIds.SpiritStone).IsZero, Is.True, "融合不扣灵石");
            Assert.That(session.Currencies.Has("artifact_shard"), Is.False, "碎片货币已移除");
        }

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
