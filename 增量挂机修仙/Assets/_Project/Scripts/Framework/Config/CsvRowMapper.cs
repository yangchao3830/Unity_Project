using System;
using System.Collections.Generic;
using System.Globalization;
using System.Reflection;

namespace Game.Framework.Config
{
    /// <summary>
    /// CSV 行 → 配置行对象的映射器（按 public 字段名匹配，大小写不敏感）。
    ///
    /// 为什么用反射而不是给每张表手写解析：
    /// 表会一直加（境界、功法、法宝、Boss、活动…），每张表手写一遍既啰嗦又容易漏字段；
    /// 反射只在导表时跑一次，运行时完全不参与，这点开销可以接受。
    /// </summary>
    public static class CsvRowMapper
    {
        /// <summary>映射单行。strict 为 true 时，CSV 缺少某个字段对应的列会直接报错（防止表头写错被静默忽略）。</summary>
        public static T Map<T>(CsvRow row, bool strict = true) where T : new()
        {
            if (row == null) throw new ArgumentNullException(nameof(row));

            var target = new T();
            FieldInfo[] fields = typeof(T).GetFields(BindingFlags.Public | BindingFlags.Instance);

            for (int i = 0; i < fields.Length; i++)
            {
                FieldInfo field = fields[i];
                string raw = row[field.Name];

                if (raw == null)
                {
                    if (strict)
                        throw new InvalidOperationException(
                            $"第 {row.LineNumber} 行缺少列「{field.Name}」（目标类型 {typeof(T).Name}）");
                    continue;
                }

                // 空单元格视为"没填"：字符串统一给空串（避免下游拿到 null），其余保留默认值
                if (raw.Length == 0)
                {
                    if (field.FieldType == typeof(string)) field.SetValue(target, string.Empty);
                    continue;
                }

                field.SetValue(target, ConvertValue(raw, field.FieldType, field.Name, row.LineNumber));
            }

            return target;
        }

        /// <summary>映射整张表。</summary>
        public static List<T> MapAll<T>(CsvTable table, bool strict = true) where T : new()
        {
            if (table == null) throw new ArgumentNullException(nameof(table));

            var result = new List<T>(table.Rows.Count);
            for (int i = 0; i < table.Rows.Count; i++) result.Add(Map<T>(table.Rows[i], strict));
            return result;
        }

        static object ConvertValue(string raw, Type type, string column, int lineNumber)
        {
            try
            {
                if (type == typeof(string)) return raw;

                if (type == typeof(bool))
                {
                    switch (raw.Trim().ToLowerInvariant())
                    {
                        case "1": case "true": case "yes": case "y": case "是": return true;
                        case "0": case "false": case "no": case "n": case "否": return false;
                        default: throw new FormatException("无法识别为布尔值");
                    }
                }

                if (type.IsEnum)
                {
                    string trimmed = raw.Trim();
                    // 允许填枚举名或数字
                    if (int.TryParse(trimmed, NumberStyles.Integer, CultureInfo.InvariantCulture, out int enumValue))
                        return enumValue;
                    return Enum.Parse(type, trimmed, ignoreCase: true);
                }

                switch (Type.GetTypeCode(type))
                {
                    case TypeCode.Int32: return int.Parse(raw, CultureInfo.InvariantCulture);
                    case TypeCode.Int64: return long.Parse(raw, CultureInfo.InvariantCulture);
                    case TypeCode.Single: return float.Parse(raw, CultureInfo.InvariantCulture);
                    case TypeCode.Double: return double.Parse(raw, CultureInfo.InvariantCulture);
                    case TypeCode.Decimal: return decimal.Parse(raw, CultureInfo.InvariantCulture);
                    case TypeCode.Byte: return byte.Parse(raw, CultureInfo.InvariantCulture);
                    case TypeCode.Int16: return short.Parse(raw, CultureInfo.InvariantCulture);
                    default: throw new NotSupportedException($"不支持的类型 {type.Name}");
                }
            }
            catch (Exception e)
            {
                throw new InvalidOperationException(
                    $"第 {lineNumber} 行字段「{column}」的值 \"{raw}\" 无法转换为 {type.Name}：{e.Message}", e);
            }
        }
    }
}
