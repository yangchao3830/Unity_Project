using Game.Core;
using Game.Data;
using NUnit.Framework;
using UnityEditor;

namespace Game.Framework.Tests
{
    /// <summary>
    /// 法宝装备位（T9）：上阵/卸下/同件移位/替换回库/属性即时生效，以及融合素材的上阵防护。
    /// 装备位存的是实例 uid（同模板可多件），所有断言都按 uid 而不是模板 id。
    /// </summary>
    public class ArtifactEquipTests
    {
        static GameConfigs LoadConfigs()
        {
            var manifest = AssetDatabase.LoadAssetAtPath<ConfigManifest>("Assets/_Project/Data/Json/ConfigManifest.asset");
            Assert.That(manifest, Is.Not.Null);
            return GameConfigs.Load(manifest);
        }

        static ArtifactInstanceSave Make(long uid, string id)
            => new ArtifactInstanceSave { uid = uid, id = id };

        static GameSession SessionWith(params ArtifactInstanceSave[] instances)
        {
            var save = new GameSaveData();
            save.EnsureArtifactSlots();
            save.meta.artifactInstances.AddRange(instances);
            return GameSession.Create(LoadConfigs(), save);
        }

        [Test]
        public void Equip_FillsSlot_AndReportsEquipped()
        {
            var session = SessionWith(Make(1, "artifact_1_cult_auto"));

            Assert.That(session.TryEquipArtifact(1, 0), Is.True);
            Assert.That(session.IsArtifactEquipped(1), Is.True);
            Assert.That(session.GetArtifactEquipSlot(1), Is.EqualTo(0));
            Assert.That(session.GetEquippedArtifact(0).uid, Is.EqualTo(1));
        }

        [Test]
        public void Equip_SameInstance_MovesToNewSlot_WithoutDuplicating()
        {
            var session = SessionWith(Make(1, "artifact_1_cult_auto"));
            Assert.That(session.TryEquipArtifact(1, 0), Is.True);

            Assert.That(session.TryEquipArtifact(1, 2), Is.True);
            Assert.That(session.GetArtifactEquipSlot(1), Is.EqualTo(2), "一件只能占一位");
            Assert.That(session.GetEquippedArtifact(0), Is.Null, "原槽已腾空");
        }

        [Test]
        public void Equip_ReplacesOccupiedSlot_OldStaysInInventory()
        {
            var session = SessionWith(Make(1, "artifact_1_cult_auto"), Make(2, "artifact_2_power"));
            session.TryEquipArtifact(1, 0);

            Assert.That(session.TryEquipArtifact(2, 0), Is.True);
            Assert.That(session.GetEquippedArtifact(0).uid, Is.EqualTo(2));
            Assert.That(session.IsArtifactEquipped(1), Is.False, "被替换的旧件回库存");
            Assert.That(session.GetArtifactInstance(1), Is.Not.Null, "旧件实例不销毁");
        }

        [Test]
        public void Unequip_ClearsSlot()
        {
            var session = SessionWith(Make(1, "artifact_1_cult_auto"));
            session.TryEquipArtifact(1, 1);

            Assert.That(session.TryUnequipArtifact(1), Is.True);
            Assert.That(session.GetArtifactEquipSlot(1), Is.EqualTo(-1));
            Assert.That(session.GetEquippedArtifact(1), Is.Null);
        }

        [Test]
        public void Unequip_EmptySlot_ReturnsFalse()
        {
            var session = SessionWith();
            Assert.That(session.TryUnequipArtifact(0), Is.False);
        }

        [Test]
        public void Equip_InvalidSlotOrUnknownInstance_ReturnsFalse()
        {
            var session = SessionWith(Make(1, "artifact_1_cult_auto"));

            Assert.That(session.TryEquipArtifact(1, -1), Is.False);
            Assert.That(session.TryEquipArtifact(1, ArtifactInstanceSave.EquippedSlotCount), Is.False);
            Assert.That(session.TryEquipArtifact(999, 0), Is.False);
            Assert.That(session.GetArtifactEquipSlot(1), Is.EqualTo(-1), "失败零变化");
        }

        [Test]
        public void Equip_RebuildsStats_UnequipRemovesEffect()
        {
            var session = SessionWith(Make(1, "artifact_1_cult_auto"));
            Assert.That(session.Stats.CultivationPerSec.ToDouble(), Is.EqualTo(1.0).Within(1e-6), "未上阵不生效");

            session.TryEquipArtifact(1, 0);
            Assert.That(session.Stats.CultivationPerSec.ToDouble(), Is.EqualTo(1.05).Within(1e-6), "凡品主属性 +5%");

            session.TryUnequipArtifact(0);
            Assert.That(session.Stats.CultivationPerSec.ToDouble(), Is.EqualTo(1.0).Within(1e-6), "卸下立即失效");
        }

        [Test]
        public void Fusion_EquippedMaterial_Refused()
        {
            var session = SessionWith(Make(1, "artifact_3_cult_auto"), Make(2, "artifact_1_power"));
            session.TryEquipArtifact(2, 0);

            Assert.That(session.TryFuseArtifact(1, 2), Is.False, "上阵件不作素材");
            Assert.That(session.GetArtifactInstance(2), Is.Not.Null, "素材保留");
        }

        [Test]
        public void FirstEmptySlot_ReturnsMinusOneWhenFull()
        {
            var session = SessionWith(
                Make(1, "artifact_1_cult_auto"), Make(2, "artifact_1_power"), Make(3, "artifact_1_cult_tap"));
            Assert.That(session.GetFirstEmptyArtifactSlot(), Is.EqualTo(0));

            session.TryEquipArtifact(1, 0);
            session.TryEquipArtifact(2, 1);
            Assert.That(session.GetFirstEmptyArtifactSlot(), Is.EqualTo(2));

            session.TryEquipArtifact(3, 2);
            Assert.That(session.GetFirstEmptyArtifactSlot(), Is.EqualTo(-1), "三槽全满");
        }

        [Test]
        public void Inventory_SkipsNullAndEmptyEntries()
        {
            var save = new GameSaveData();
            save.EnsureArtifactSlots();
            save.meta.artifactInstances.Add(null);
            save.meta.artifactInstances.Add(new ArtifactInstanceSave { uid = 1, id = string.Empty });
            save.meta.artifactInstances.Add(Make(2, "artifact_1_power"));
            var session = GameSession.Create(LoadConfigs(), save);

            Assert.That(session.GetArtifactInventory(), Has.Count.EqualTo(1));
            Assert.That(session.GetArtifactInventory()[0].uid, Is.EqualTo(2));
        }
    }
}
