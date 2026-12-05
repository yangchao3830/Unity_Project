using System;
using UnityEngine;

namespace Game.Framework.Config
{
    /// <summary>
    /// JSON 配置读取入口。
    ///
    /// 表结构约定（导表工具必须遵守）：
    /// {
    ///   "version": 1,
    ///   "rows": [ { "id": "realm_01", ... }, ... ]
    /// }
    /// 用对象包一层而不是裸数组，是为了后续能加元数据（版本号、校验和）而不破坏旧代码。
    ///
    /// 这里用 JsonUtility 而不是第三方 JSON 库：
    /// 小游戏包体敏感，能少一个依赖就少一个；代价是只支持数据类，不支持 Dictionary。
    /// </summary>
    public static class ConfigLoader
    {
        /// <summary>由导表工具生成的每张表的最外层结构。</summary>
        [Serializable]
        public class TableFile<TRow>
        {
            public int version = 1;
            public TRow[] rows;
        }

        /// <summary>解析 JSON 文本为表结构。解析失败会抛异常（启动期失败优于运行期空引用）。</summary>
        public static ConfigTable<TRow> LoadFromJson<TRow>(
            string json,
            string tableName,
            Func<TRow, string> idSelector)
        {
            if (string.IsNullOrEmpty(json))
                throw new ArgumentException($"配置表 {tableName} 的 JSON 为空", nameof(json));

            TableFile<TRow> file;
            try
            {
                file = JsonUtility.FromJson<TableFile<TRow>>(json);
            }
            catch (Exception e)
            {
                throw new InvalidOperationException($"配置表 {tableName} 解析失败：{e.Message}", e);
            }

            if (file == null || file.rows == null)
                throw new InvalidOperationException($"配置表 {tableName} 缺少 rows 字段");

            return new ConfigTable<TRow>(tableName, file.rows, idSelector);
        }

        /// <summary>从 TextAsset 读取（对应 Assets/_Project/Data/Json 下的表）。</summary>
        /// <param name="asset">JSON 资源。其资源名会作为表名用于报错定位。</param>
        /// <param name="idSelector">取行 ID 的方法。</param>
        /// <param name="tableName">表名覆盖值；为空时用资源名。</param>
        public static ConfigTable<TRow> LoadFromTextAsset<TRow>(
            TextAsset asset,
            Func<TRow, string> idSelector,
            string tableName = null)
        {
            if (asset == null) throw new ArgumentNullException(nameof(asset));

            // 运行时的 TextAsset 一定有资源名；编辑器里 new TextAsset(text) 时可能为空，
            // 所以允许调用方显式指定表名，避免报错信息里出现空表名。
            string name = string.IsNullOrEmpty(tableName) ? asset.name : tableName;
            if (string.IsNullOrEmpty(name))
                throw new ArgumentException("无法确定配置表名：资源没有名字，请显式传入 tableName", nameof(tableName));

            return LoadFromJson<TRow>(asset.text, name, idSelector);
        }

        /// <summary>读出表里的版本号，用于存档兼容性判断。</summary>
        public static int ReadVersion(string json)
        {
            if (string.IsNullOrEmpty(json)) return 0;
            try
            {
                var meta = JsonUtility.FromJson<TableVersion>(json);
                return meta?.version ?? 0;
            }
            catch
            {
                return 0;
            }
        }

        [Serializable]
        class TableVersion
        {
            public int version;
        }
    }
}
