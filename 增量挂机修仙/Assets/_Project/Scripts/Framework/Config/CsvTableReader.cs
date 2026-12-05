using System;
using System.Collections.Generic;
using System.Text;

namespace Game.Framework.Config
{
    /// <summary>CSV 的一行：按表头取字段值。</summary>
    public sealed class CsvRow
    {
        readonly Dictionary<string, string> _values;

        internal CsvRow(Dictionary<string, string> values, int lineNumber)
        {
            _values = values;
            LineNumber = lineNumber;
        }

        /// <summary>该行在 CSV 里的行号（1 起，含表头），报错定位用。</summary>
        public int LineNumber { get; }

        /// <summary>按列名取值（大小写不敏感）。列不存在返回 null。</summary>
        public string this[string column]
            => _values.TryGetValue(column, out var value) ? value : null;

        public bool TryGet(string column, out string value) => _values.TryGetValue(column, out value);

        public IReadOnlyDictionary<string, string> Values => _values;
    }

    /// <summary>解析后的整张 CSV 表。</summary>
    public sealed class CsvTable
    {
        public CsvTable(string name, IReadOnlyList<string> headers, IReadOnlyList<CsvRow> rows)
        {
            Name = name;
            Headers = headers;
            Rows = rows;
        }

        public string Name { get; }
        public IReadOnlyList<string> Headers { get; }
        public IReadOnlyList<CsvRow> Rows { get; }
    }

    /// <summary>
    /// CSV 解析器（RFC 4180 子集）：
    /// 支持双引号包裹、字段内逗号、字段内换行、"" 转义的双引号、CRLF/LF、UTF-8 BOM。
    ///
    /// 为什么自己写：Excel 另存的 CSV 会用到上面这些情况，用 string.Split(',') 一定出错；
    /// 引第三方库对小游戏包体不划算，而这段逻辑只有一百多行且可以完全单测。
    /// </summary>
    public static class CsvTableReader
    {
        public static CsvTable Parse(string text, string tableName = "CsvTable")
        {
            if (string.IsNullOrEmpty(text))
                return new CsvTable(tableName, new List<string>(), new List<CsvRow>());

            // Excel 另存的 UTF-8 CSV 常带 BOM，不去掉会导致第一列表头带隐藏字符
            if (text.Length > 0 && text[0] == '\uFEFF') text = text.Substring(1);

            var rows = new List<List<string>>();
            var current = new List<string>();
            var field = new StringBuilder();
            bool inQuotes = false;

            for (int i = 0; i < text.Length; i++)
            {
                char c = text[i];

                if (inQuotes)
                {
                    if (c == '"')
                    {
                        // "" 表示一个字面双引号
                        if (i + 1 < text.Length && text[i + 1] == '"')
                        {
                            field.Append('"');
                            i++;
                        }
                        else
                        {
                            inQuotes = false;
                        }
                    }
                    else
                    {
                        field.Append(c);
                    }
                    continue;
                }

                switch (c)
                {
                    case '"':
                        inQuotes = true;
                        break;
                    case ',':
                        current.Add(field.ToString());
                        field.Length = 0;
                        break;
                    case '\r':
                        // 吞掉 CR，统一按 LF 处理
                        if (i + 1 < text.Length && text[i + 1] == '\n') i++;
                        goto case '\n';
                    case '\n':
                        current.Add(field.ToString());
                        field.Length = 0;
                        rows.Add(current);
                        current = new List<string>();
                        break;
                    default:
                        field.Append(c);
                        break;
                }
            }

            // 收尾：最后一行没有换行符时也要算进去
            if (field.Length > 0 || current.Count > 0)
            {
                current.Add(field.ToString());
                rows.Add(current);
            }

            if (rows.Count == 0)
                return new CsvTable(tableName, new List<string>(), new List<CsvRow>());

            var headers = new List<string>(rows[0].Count);
            for (int i = 0; i < rows[0].Count; i++) headers.Add(rows[0][i].Trim());

            var parsedRows = new List<CsvRow>(Math.Max(0, rows.Count - 1));
            for (int r = 1; r < rows.Count; r++)
            {
                List<string> cells = rows[r];

                // 跳过完全空行（Excel 常在末尾留空行）
                if (cells.Count == 1 && string.IsNullOrWhiteSpace(cells[0])) continue;

                var values = new Dictionary<string, string>(headers.Count, StringComparer.OrdinalIgnoreCase);
                for (int c = 0; c < headers.Count; c++)
                {
                    string value = c < cells.Count ? cells[c] : string.Empty;
                    values[headers[c]] = value;
                }

                parsedRows.Add(new CsvRow(values, r + 1)); // +1：转成"人看的行号"
            }

            return new CsvTable(tableName, headers, parsedRows);
        }
    }
}
