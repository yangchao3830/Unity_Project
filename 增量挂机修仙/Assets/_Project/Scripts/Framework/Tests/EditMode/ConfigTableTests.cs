using System;
using System.Collections.Generic;
using Game.Framework.Config;
using NUnit.Framework;
using UnityEngine;

namespace Game.Framework.Tests
{
    /// <summary>
    /// 配置表测试。核心是「配置错误必须在启动时暴露」：
    /// 重复 ID、空 ID、缺字段、JSON 解析失败，全部要抛异常而不是静默放过。
    /// </summary>
    public class ConfigTableTests
    {
        [Serializable]
        class TestRow
        {
            public string id;
            public int value;
        }

        static ConfigTable<TestRow> Build(params TestRow[] rows)
            => new ConfigTable<TestRow>("TestTable", rows, r => r.id);

        [Test]
        public void Build_AndLookup_ById()
        {
            var table = Build(
                new TestRow { id = "a", value = 1 },
                new TestRow { id = "b", value = 2 });

            Assert.That(table.Count, Is.EqualTo(2));
            Assert.That(table.Get("b").value, Is.EqualTo(2));
            Assert.That(table.Contains("a"), Is.True);
            Assert.That(table.Contains("zzz"), Is.False);
        }

        [Test]
        public void DuplicateId_Throws()
        {
            // 重复 ID 会让两个系统拿到不同行，必须在构造时炸掉
            var ex = Assert.Throws<InvalidOperationException>(() => Build(
                new TestRow { id = "same", value = 1 },
                new TestRow { id = "same", value = 2 }));

            StringAssert.Contains("重复 ID", ex.Message);
        }

        [Test]
        public void EmptyId_Throws()
        {
            var ex = Assert.Throws<InvalidOperationException>(() => Build(
                new TestRow { id = "", value = 1 }));

            StringAssert.Contains("ID 为空", ex.Message);
        }

        [Test]
        public void Get_Missing_ThrowsWithTableName()
        {
            // 报错要带上表名，否则几十张表里根本定位不到
            var table = Build(new TestRow { id = "a", value = 1 });

            var ex = Assert.Throws<KeyNotFoundException>(() => table.Get("missing"));
            StringAssert.Contains("TestTable", ex.Message);
            StringAssert.Contains("missing", ex.Message);
        }

        [Test]
        public void TryGet_Missing_ReturnsFalse()
        {
            var table = Build(new TestRow { id = "a", value = 1 });

            Assert.That(table.TryGet("missing", out var row), Is.False);
            Assert.That(row, Is.Null);
        }

        [Test]
        public void Rows_PreservesConfigOrder()
        {
            // UI 列表按表内顺序展示，不能因为建索引被打乱
            var table = Build(
                new TestRow { id = "third", value = 3 },
                new TestRow { id = "first", value = 1 },
                new TestRow { id = "second", value = 2 });

            Assert.That(table.Rows[0].id, Is.EqualTo("third"));
            Assert.That(table.Rows[1].id, Is.EqualTo("first"));
        }

        [Test]
        public void LoadFromJson_ParsesRows()
        {
            const string json = @"{""version"": 2, ""rows"": [
                {""id"": ""realm_01"", ""value"": 10},
                {""id"": ""realm_02"", ""value"": 20}
            ]}";

            var table = ConfigLoader.LoadFromJson<TestRow>(json, "Realm", r => r.id);

            Assert.That(table.Count, Is.EqualTo(2));
            Assert.That(table.Get("realm_02").value, Is.EqualTo(20));
            Assert.That(ConfigLoader.ReadVersion(json), Is.EqualTo(2));
        }

        [Test]
        public void LoadFromJson_EmptyJson_Throws()
        {
            Assert.Throws<ArgumentException>(() =>
                ConfigLoader.LoadFromJson<TestRow>(string.Empty, "Realm", r => r.id));
        }

        [Test]
        public void LoadFromJson_MissingRows_Throws()
        {
            const string json = @"{""version"": 1}";

            var ex = Assert.Throws<InvalidOperationException>(() =>
                ConfigLoader.LoadFromJson<TestRow>(json, "Realm", r => r.id));

            StringAssert.Contains("rows", ex.Message);
        }

        [Test]
        public void LoadFromTextAsset_UsesProvidedTableName()
        {
            const string json = @"{""version"": 1, ""rows"": [{""id"": ""a"", ""value"": 5}]}";
            var asset = new TextAsset(json); // 编辑器里 new 出来的 TextAsset 没有资源名，需显式指定表名

            var table = ConfigLoader.LoadFromTextAsset<TestRow>(asset, r => r.id, "Realm");

            Assert.That(table.Name, Is.EqualTo("Realm"));
            Assert.That(table.Get("a").value, Is.EqualTo(5));
        }
    }
}
