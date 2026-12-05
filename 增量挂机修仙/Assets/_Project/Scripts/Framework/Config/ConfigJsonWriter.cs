using System;
using System.Collections.Generic;
using System.Globalization;
using System.Reflection;
using System.Text;

namespace Game.Framework.Config
{
    /// <summary>
    /// 配置 JSON 生成器：把行对象列表写成 {version, rows:[...]}。
    ///
    /// 为什么不用 JsonUtility 序列化：配置表是泛型集合，JsonUtility 对泛型/数组外层支持不佳，
    /// 且需要为每张表写一个包装类。这里用反射直接读 public 字段，一次写好对所有表生效。
    /// 只支持基础类型（数字/字符串/布尔/枚举）——配置表本来就不该有嵌套结构。
    /// </summary>
    public static class ConfigJsonWriter
    {
        public static string WriteTable<T>(IReadOnlyList<T> rows, int version = 1)
        {
            if (rows == null) throw new ArgumentNullException(nameof(rows));

            var sb = new StringBuilder(1024);
            sb.Append("{\n  \"version\": ").Append(version.ToString(CultureInfo.InvariantCulture)).Append(",\n  \"rows\": [");

            for (int i = 0; i < rows.Count; i++)
            {
                if (i > 0) sb.Append(',');
                sb.Append("\n    ");
                AppendObject(sb, rows[i]);
            }

            if (rows.Count > 0) sb.Append('\n');
            sb.Append("  ]\n}\n");
            return sb.ToString();
        }

        /// <summary>把任意配置行对象序列化为 JSON 对象文本。</summary>
        public static string ToJson(object value)
        {
            var sb = new StringBuilder(128);
            AppendObject(sb, value);
            return sb.ToString();
        }

        static void AppendObject(StringBuilder sb, object obj)
        {
            if (obj == null) { sb.Append("null"); return; }

            Type type = obj.GetType();
            FieldInfo[] fields = type.GetFields(BindingFlags.Public | BindingFlags.Instance);

            sb.Append('{');
            bool first = true;

            for (int i = 0; i < fields.Length; i++)
            {
                FieldInfo field = fields[i];
                if (!IsSupported(field.FieldType)) continue;

                if (!first) sb.Append(',');
                first = false;

                AppendString(sb, field.Name);
                sb.Append(':');
                AppendValue(sb, field.GetValue(obj), field.FieldType);
            }

            sb.Append('}');
        }

        static bool IsSupported(Type type)
            => type == typeof(string) || type == typeof(bool) || type.IsEnum || IsNumeric(type);

        static bool IsNumeric(Type type)
        {
            switch (Type.GetTypeCode(type))
            {
                case TypeCode.Byte:
                case TypeCode.SByte:
                case TypeCode.Int16:
                case TypeCode.UInt16:
                case TypeCode.Int32:
                case TypeCode.UInt32:
                case TypeCode.Int64:
                case TypeCode.UInt64:
                case TypeCode.Single:
                case TypeCode.Double:
                case TypeCode.Decimal:
                    return true;
                default:
                    return false;
            }
        }

        static void AppendValue(StringBuilder sb, object value, Type type)
        {
            if (value == null) { sb.Append("null"); return; }

            if (type == typeof(string)) { AppendString(sb, (string)value); return; }
            if (type == typeof(bool)) { sb.Append((bool)value ? "true" : "false"); return; }
            if (type.IsEnum) { sb.Append(Convert.ToInt64(value, CultureInfo.InvariantCulture).ToString(CultureInfo.InvariantCulture)); return; }

            if (type == typeof(float))
            {
                float f = (float)value;
                if (float.IsNaN(f) || float.IsInfinity(f)) throw new InvalidOperationException("配置值不能是 NaN/Infinity");
                sb.Append(f.ToString("R", CultureInfo.InvariantCulture));
                return;
            }

            if (type == typeof(double))
            {
                double d = (double)value;
                if (double.IsNaN(d) || double.IsInfinity(d)) throw new InvalidOperationException("配置值不能是 NaN/Infinity");
                sb.Append(d.ToString("R", CultureInfo.InvariantCulture));
                return;
            }

            sb.Append(Convert.ToString(value, CultureInfo.InvariantCulture));
        }

        static void AppendString(StringBuilder sb, string value)
        {
            sb.Append('"');
            for (int i = 0; i < value.Length; i++)
            {
                char c = value[i];
                switch (c)
                {
                    case '"': sb.Append("\\\""); break;
                    case '\\': sb.Append("\\\\"); break;
                    case '\n': sb.Append("\\n"); break;
                    case '\r': sb.Append("\\r"); break;
                    case '\t': sb.Append("\\t"); break;
                    default:
                        if (c < 0x20)
                            sb.Append("\\u").Append(((int)c).ToString("x4", CultureInfo.InvariantCulture));
                        else
                            sb.Append(c);
                        break;
                }
            }
            sb.Append('"');
        }
    }
}
