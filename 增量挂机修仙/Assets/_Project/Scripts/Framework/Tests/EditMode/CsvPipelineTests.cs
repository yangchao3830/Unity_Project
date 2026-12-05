using System;
using System.Collections.Generic;
using Game.Framework.Config;
using NUnit.Framework;

namespace Game.Framework.Tests
{
    /// <summary>
    /// 导表工具链核心测试：CSV 解析（含 Excel 的各种坑）、反射映射、JSON 生成。
    /// 这条链路出错的表现是"数值莫名其妙不对"，所以宁可测细一点。
    /// </summary>
    public class CsvPipelineTests
    {
        /// <summary>
        /// 注意：配置行类必须标 [Serializable]，否则 JsonUtility 会静默解析成 null（不报错），
        /// 这是导表链路最容易踩的坑之一。
        /// </summary>
        [Serializable]
        class RealmRow
        {
            public string id;
            public string name;
            public int order;
            public double breakthroughCost;
            public bool isMajor;
            public BossKind bossKind;
        }

        enum BossKind
        {
            None = 0,
            Breakthrough = 1
        }

        // ---------------- CSV 解析 ----------------

        [Test]
        public void Parse_SimpleTable()
        {
            const string csv = "id,name\nrealm_01,炼气\nrealm_02,筑基";
            var table = CsvTableReader.Parse(csv, "Realm");

            Assert.That(table.Headers, Is.EqualTo(new[] { "id", "name" }));
            Assert.That(table.Rows.Count, Is.EqualTo(2));
            Assert.That(table.Rows[0]["id"], Is.EqualTo("realm_01"));
            Assert.That(table.Rows[1]["name"], Is.EqualTo("筑基"));
        }

        [Test]
        public void Parse_QuotedFieldWithComma()
        {
            // Excel 里写了「修为+1,000」这种带逗号的单元格，导出后必须完整还原
            const string csv = "id,desc\nrealm_01,\"修为+1,000\"";
            var table = CsvTableReader.Parse(csv);

            Assert.That(table.Rows[0]["desc"], Is.EqualTo("修为+1,000"));
        }

        [Test]
        public void Parse_EscapedQuotes()
        {
            const string csv = "id,desc\nr1,\"他说\"\"你好\"\"\"";
            var table = CsvTableReader.Parse(csv);

            Assert.That(table.Rows[0]["desc"], Is.EqualTo("他说\"你好\""));
        }

        [Test]
        public void Parse_QuotedFieldWithNewline()
        {
            const string csv = "id,desc\nr1,\"第一行\n第二行\"";
            var table = CsvTableReader.Parse(csv);

            Assert.That(table.Rows.Count, Is.EqualTo(1));
            Assert.That(table.Rows[0]["desc"], Is.EqualTo("第一行\n第二行"));
        }

        [Test]
        public void Parse_HandlesCrlfAndBom()
        {
            // Excel 存 UTF-8 CSV 会带 BOM、换行是 CRLF
            const string csv = "\uFEFFid,name\r\nr1,炼气\r\n";
            var table = CsvTableReader.Parse(csv);

            Assert.That(table.Headers[0], Is.EqualTo("id"), "BOM 必须被去掉");
            Assert.That(table.Rows.Count, Is.EqualTo(1));
            Assert.That(table.Rows[0]["name"], Is.EqualTo("炼气"));
        }

        [Test]
        public void Parse_SkipsTrailingEmptyLines()
        {
            const string csv = "id,name\nr1,a\n\n\n";
            var table = CsvTableReader.Parse(csv);

            Assert.That(table.Rows.Count, Is.EqualTo(1));
        }

        [Test]
        public void Parse_MissingTrailingCell_BecomesEmpty()
        {
            // 某行少填一列时不能越界，按空值处理
            const string csv = "id,name,desc\nr1,a";
            var table = CsvTableReader.Parse(csv);

            Assert.That(table.Rows[0]["desc"], Is.EqualTo(string.Empty));
        }

        // ---------------- 反射映射 ----------------

        [Test]
        public void Map_ConvertsTypes()
        {
            const string csv =
                "id,name,order,breakthroughCost,isMajor,bossKind\n" +
                "realm_01,炼气,1,1000.5,true,1";
            var table = CsvTableReader.Parse(csv);

            RealmRow row = CsvRowMapper.Map<RealmRow>(table.Rows[0]);

            Assert.That(row.id, Is.EqualTo("realm_01"));
            Assert.That(row.order, Is.EqualTo(1));
            Assert.That(row.breakthroughCost, Is.EqualTo(1000.5).Within(1e-9));
            Assert.That(row.isMajor, Is.True);
            Assert.That(row.bossKind, Is.EqualTo(BossKind.Breakthrough));
        }

        [Test]
        public void Map_EmptyCellKeepsDefault()
        {
            const string csv = "id,name,order,breakthroughCost,isMajor,bossKind\nr1,,,0,,0";
            var table = CsvTableReader.Parse(csv);

            RealmRow row = CsvRowMapper.Map<RealmRow>(table.Rows[0]);

            Assert.That(row.name, Is.EqualTo(string.Empty));
            Assert.That(row.isMajor, Is.False);
        }

        [Test]
        public void Map_MissingColumn_ThrowsInStrictMode()
        {
            // 表头少写一列是很常见的错误，必须立刻报出来
            const string csv = "id,name,order\nr1,a,1";
            var table = CsvTableReader.Parse(csv);

            var ex = Assert.Throws<InvalidOperationException>(() => CsvRowMapper.Map<RealmRow>(table.Rows[0]));
            StringAssert.Contains("breakthroughCost", ex.Message);
        }

        [Test]
        public void Map_InvalidNumber_ThrowsWithLineInfo()
        {
            const string csv = "id,name,order,breakthroughCost,isMajor,bossKind\nr1,a,abc,1,true,1";
            var table = CsvTableReader.Parse(csv);

            var ex = Assert.Throws<InvalidOperationException>(() => CsvRowMapper.Map<RealmRow>(table.Rows[0]));
            StringAssert.Contains("order", ex.Message);
            StringAssert.Contains("abc", ex.Message);
        }

        [Test]
        public void MapAll_ReturnsAllRows()
        {
            const string csv =
                "id,name,order,breakthroughCost,isMajor,bossKind\n" +
                "r1,a,1,10,false,0\n" +
                "r2,b,2,20,true,1";
            var table = CsvTableReader.Parse(csv);

            List<RealmRow> rows = CsvRowMapper.MapAll<RealmRow>(table);

            Assert.That(rows.Count, Is.EqualTo(2));
            Assert.That(rows[1].name, Is.EqualTo("b"));
        }

        // ---------------- JSON 生成 ----------------

        [Test]
        public void WriteTable_ProducesLoadableJson()
        {
            var rows = new List<RealmRow>
            {
                new RealmRow { id = "r1", name = "炼气", order = 1, breakthroughCost = 1000, isMajor = false, bossKind = BossKind.None },
                new RealmRow { id = "r2", name = "筑基", order = 2, breakthroughCost = 5000.5, isMajor = true, bossKind = BossKind.Breakthrough }
            };

            string json = ConfigJsonWriter.WriteTable(rows, version: 2);

            // 用运行时真正的加载器读回来，验证格式自洽
            var table = ConfigLoader.LoadFromJson<RealmRow>(json, "Realm", r => r.id);

            Assert.That(ConfigLoader.ReadVersion(json), Is.EqualTo(2));
            Assert.That(table.Count, Is.EqualTo(2));
            Assert.That(table.Get("r2").name, Is.EqualTo("筑基"));
            Assert.That(table.Get("r2").breakthroughCost, Is.EqualTo(5000.5).Within(1e-9));
            Assert.That(table.Get("r2").isMajor, Is.True);
        }

        [Test]
        public void WriteTable_EscapesSpecialCharacters()
        {
            var rows = new List<RealmRow>
            {
                new RealmRow { id = "r1", name = "引号\"与\\斜杠\n换行" }
            };

            string json = ConfigJsonWriter.WriteTable(rows);
            var parsed = ConfigLoader.LoadFromJson<RealmRow>(json, "Realm", r => r.id);

            Assert.That(parsed.Get("r1").name, Is.EqualTo("引号\"与\\斜杠\n换行"));
        }

        [Test]
        public void WriteTable_EmptyRows_IsStillValid()
        {
            string json = ConfigJsonWriter.WriteTable(new List<RealmRow>());
            var table = ConfigLoader.LoadFromJson<RealmRow>(json, "Realm", r => r.id);

            Assert.That(table.Count, Is.EqualTo(0));
        }
    }
}
