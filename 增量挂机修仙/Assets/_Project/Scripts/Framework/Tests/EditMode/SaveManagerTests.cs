using System;
using Game.Framework.Save;
using NUnit.Framework;
using UnityEngine;

namespace Game.Framework.Tests
{
    /// <summary>
    /// 存档测试。守四件事：往返一致、版本迁移、主档损坏回退备份、写入必须 Flush。
    /// </summary>
    public class SaveManagerTests
    {
        [Serializable]
        class SaveDataV1
        {
            public int level;
        }

        [Serializable]
        class SaveDataV2
        {
            public int level;
            public int prestige;
            public string petId;
        }

        /// <summary>v1 → v2：新增飞升次数与宠物字段。</summary>
        sealed class AddPrestigeMigration : ISaveMigration
        {
            public int FromVersion => 1;

            public string Migrate(string payloadJson)
            {
                var old = JsonUtility.FromJson<SaveDataV1>(payloadJson);
                return JsonUtility.ToJson(new SaveDataV2 { level = old.level, prestige = 0, petId = string.Empty });
            }
        }

        /// <summary>与 SaveManager 内部信封同结构，用于构造"历史版本存档"。</summary>
        [Serializable]
        class TestEnvelope
        {
            public int version;
            public long savedAtUnixSeconds;
            public string payload;
        }

        const string Key = "save_test";

        /// <summary>模拟"旧版本客户端写下的存档"。</summary>
        static void WriteRawEnvelope(ISaveStorage storage, int version, string payloadJson, long savedAt = 123)
        {
            var envelope = new TestEnvelope
            {
                version = version,
                savedAtUnixSeconds = savedAt,
                payload = payloadJson
            };
            storage.Write(Key, JsonUtility.ToJson(envelope));
        }

        static SaveManager<SaveDataV2> CreateManager(ISaveStorage storage, params ISaveMigration[] migrations)
            => new SaveManager<SaveDataV2>(storage, Key, 2, () => new SaveDataV2(), migrations);

        [Test]
        public void SaveThenLoad_RoundTrips()
        {
            var storage = new MemorySaveStorage();
            var manager = CreateManager(storage);
            var data = new SaveDataV2 { level = 5, prestige = 2, petId = "fox" };

            manager.Save(data, 1000);
            var loaded = manager.Load();

            Assert.That(loaded.level, Is.EqualTo(5));
            Assert.That(loaded.prestige, Is.EqualTo(2));
            Assert.That(loaded.petId, Is.EqualTo("fox"));
        }

        [Test]
        public void Save_FlushesStorage()
        {
            // WebGL 上不 Flush 就会丢档，这条必须守住
            var storage = new MemorySaveStorage();
            var manager = CreateManager(storage);

            manager.Save(new SaveDataV2 { level = 1 }, 1000);

            Assert.That(storage.FlushCount, Is.GreaterThan(0));
        }

        [Test]
        public void Load_NoSave_ThrowsNotFound()
        {
            var manager = CreateManager(new MemorySaveStorage());
            Assert.Throws<SaveNotFoundException>(() => manager.Load());
        }

        [Test]
        public void TryLoad_NoSave_ReturnsFalseWithReason()
        {
            var manager = CreateManager(new MemorySaveStorage());

            Assert.That(manager.TryLoad(out var data, out var error), Is.False);
            Assert.That(data, Is.Null);
            Assert.That(error, Is.Not.Null.And.Not.Empty);
        }

        [Test]
        public void NewerSaveVersion_ThrowsMismatch()
        {
            // 玩家装了旧包（版本 2）读新档（版本 3）：必须拒绝，否则会把新档写坏
            var storage = new MemorySaveStorage();
            storage.Write(Key, "{\"version\":3,\"savedAtUnixSeconds\":0,\"payload\":\"{}\"}");

            var manager = CreateManager(storage);
            Assert.Throws<SaveVersionMismatchException>(() => manager.Load());
        }

        [Test]
        public void OlderSaveVersion_IsMigrated()
        {
            var storage = new MemorySaveStorage();
            WriteRawEnvelope(storage, 1, JsonUtility.ToJson(new SaveDataV1 { level = 7 }));

            var manager = CreateManager(storage, new AddPrestigeMigration());
            var loaded = manager.Load();

            Assert.That(loaded.level, Is.EqualTo(7), "旧字段必须保留");
            Assert.That(loaded.prestige, Is.EqualTo(0), "新字段必须补默认值");
        }

        [Test]
        public void MissingMigration_ThrowsMismatch()
        {
            var storage = new MemorySaveStorage();
            WriteRawEnvelope(storage, 1, JsonUtility.ToJson(new SaveDataV1 { level = 7 }));

            var manager = CreateManager(storage); // 没注册迁移函数
            Assert.Throws<SaveVersionMismatchException>(() => manager.Load());
        }

        [Test]
        public void CorruptMain_FallsBackToBackup()
        {
            // 写一半被杀进程：主档是垃圾，必须能回到上一份备份
            var storage = new MemorySaveStorage();
            var manager = CreateManager(storage);

            manager.Save(new SaveDataV2 { level = 1 }, 1000);
            manager.Save(new SaveDataV2 { level = 2 }, 2000);
            storage.Write(Key, "这不是 JSON");

            var loaded = manager.Load();

            Assert.That(loaded.level, Is.EqualTo(1), "应回退到上一份备份");
        }

        [Test]
        public void CorruptBoth_ThrowsCorrupted()
        {
            var storage = new MemorySaveStorage();
            storage.Write(Key, "坏档");
            storage.Write(Key + ".bak", "也坏");

            var manager = CreateManager(storage);
            Assert.Throws<SaveCorruptedException>(() => manager.Load());
        }

        [Test]
        public void SaveTwice_KeepsBackupOfPrevious()
        {
            var storage = new MemorySaveStorage();
            var manager = CreateManager(storage);

            manager.Save(new SaveDataV2 { level = 1 }, 1000);
            manager.Save(new SaveDataV2 { level = 2 }, 2000);

            Assert.That(storage.HasKey(Key + ".bak"), Is.True);
        }

        [Test]
        public void Delete_RemovesMainAndBackup()
        {
            var storage = new MemorySaveStorage();
            var manager = CreateManager(storage);
            manager.Save(new SaveDataV2 { level = 1 }, 1000);
            manager.Save(new SaveDataV2 { level = 2 }, 2000);

            manager.Delete();

            Assert.That(manager.HasSave, Is.False);
            Assert.That(storage.HasKey(Key), Is.False);
            Assert.That(storage.HasKey(Key + ".bak"), Is.False);
        }

        [Test]
        public void LastSavedUnixSeconds_ReturnsStoredTime()
        {
            // 离线收益依赖这个时间点，读错了会直接算错离线时长
            var storage = new MemorySaveStorage();
            var manager = CreateManager(storage);

            manager.Save(new SaveDataV2 { level = 1 }, 1735689600);

            Assert.That(manager.LastSavedUnixSeconds, Is.EqualTo(1735689600));
        }

        [Test]
        public void CreateDefault_ReturnsConfiguredDefault()
        {
            var manager = CreateManager(new MemorySaveStorage());
            var defaultData = manager.CreateDefault();

            Assert.That(defaultData, Is.Not.Null);
            Assert.That(defaultData.level, Is.EqualTo(0));
        }

        [Test]
        public void HasSave_ReflectsStorageState()
        {
            var storage = new MemorySaveStorage();
            var manager = CreateManager(storage);

            Assert.That(manager.HasSave, Is.False);
            manager.Save(new SaveDataV2 { level = 1 }, 1);
            Assert.That(manager.HasSave, Is.True);
        }
    }
}
