using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using Game.Data;
using Game.Framework.Config;
using UnityEditor;
using UnityEngine;

namespace Game.Tools.ConfigPipeline
{
    /// <summary>
    /// 导表工具：ConfigSource/Export/*.csv → Assets/_Project/Data/Json/*.json
    ///
    /// 工作流：策划改 Excel → 另存为 CSV 覆盖 ConfigSource/Export/ → 菜单「Tools/配置/导出全部表」。
    /// 导出前会做一次完整校验（ID 唯一、字段类型、必填列），坏表不会写进 Assets。
    /// </summary>
    public static class ConfigTableExporter
    {
        /// <summary>源表目录（相对项目根，不打进包）。</summary>
        const string SourceFolder = "ConfigSource/Export";

        /// <summary>运行时读取目录。</summary>
        const string OutputFolder = "Assets/_Project/Data/Json";

        /// <summary>表结构版本号。字段变更时 +1，配合存档迁移使用。</summary>
        const int TableVersion = 2;

        [MenuItem("Tools/配置/导出全部表", priority = 0)]
        public static void ExportAll()
        {
            var report = new StringBuilder();
            int total = 0;

            try
            {
                total += ExportTable<RealmRow>("Realm", r => r.id, report);
                total += ExportTable<SkillRow>("Skill", r => r.id, report);
                total += ExportTable<SkillSetRow>("SkillSet", r => r.id, report);
                total += ExportTable<ArtifactRow>("Artifact", r => r.id, report);
                total += ExportTable<BossRow>("Boss", r => r.id, report);
                total += ExportTable<BuildingRow>("Building", r => r.id, report);
                total += ExportTable<GameConfigRow>("GameConfig", r => r.id, report);
                total += ExportTable<TalentRow>("Talent", r => r.id, report);
                total += ExportTable<PillRow>("Pill", r => r.id, report);
                total += ExportTable<PillEffectRow>("PillEffect", r => r.id, report);
                total += ExportTable<PillIngredientRow>("PillIngredient", r => r.id, report);
                total += ExportTable<ShopItemRow>("ShopItem", r => r.id, report);
                total += ExportTable<TowerRow>("Tower", r => r.id, report);
                total += ExportTable<QuestRow>("Quest", r => r.id, report);
                total += ExportTable<EncounterRow>("Encounter", r => r.id, report);
                total += ExportTable<EncounterOptionRow>("EncounterOption", r => r.id, report);
                total += ExportTable<HerbRow>("Herb", r => r.id, report);
                total += ExportTable<CaveExpansionRow>("CaveExpansion", r => r.id, report);
                total += ExportTable<CodexRow>("AscensionCodex", r => r.id, report);
                total += ExportTable<AffixTierRow>("ArtifactAffixTier", r => r.id, report);
                total += ExportTable<DecomposeRuleRow>("ArtifactDecomposeRule", r => r.id, report);
                total += ExportTable<FuseRateRow>("ArtifactFuseRate", r => r.id, report);
            }
            catch (Exception e)
            {
                Debug.LogError($"[导表] 失败，已中止：{e.Message}\n{e}");
                return;
            }

            AssetDatabase.Refresh();
            UpdateManifest();
            Debug.Log($"[导表] 完成，共 {total} 行\n{report}");
        }

        [MenuItem("Tools/配置/校验全部表", priority = 1)]
        public static void ValidateAll()
        {
            var report = new StringBuilder();
            int total = 0;

            try
            {
                total += ValidateTable<RealmRow>("Realm", r => r.id, report);
                total += ValidateTable<SkillRow>("Skill", r => r.id, report);
                total += ValidateTable<SkillSetRow>("SkillSet", r => r.id, report);
                total += ValidateTable<ArtifactRow>("Artifact", r => r.id, report);
                total += ValidateTable<BossRow>("Boss", r => r.id, report);
                total += ValidateTable<BuildingRow>("Building", r => r.id, report);
                total += ValidateTable<GameConfigRow>("GameConfig", r => r.id, report);
                total += ValidateTable<TalentRow>("Talent", r => r.id, report);
                total += ValidateTable<PillRow>("Pill", r => r.id, report);
                total += ValidateTable<PillEffectRow>("PillEffect", r => r.id, report);
                total += ValidateTable<PillIngredientRow>("PillIngredient", r => r.id, report);
                total += ValidateTable<ShopItemRow>("ShopItem", r => r.id, report);
                total += ValidateTable<TowerRow>("Tower", r => r.id, report);
                total += ValidateTable<QuestRow>("Quest", r => r.id, report);
                total += ValidateTable<EncounterRow>("Encounter", r => r.id, report);
                total += ValidateTable<EncounterOptionRow>("EncounterOption", r => r.id, report);
                total += ValidateTable<HerbRow>("Herb", r => r.id, report);
                total += ValidateTable<CaveExpansionRow>("CaveExpansion", r => r.id, report);
                total += ValidateTable<CodexRow>("AscensionCodex", r => r.id, report);
                total += ValidateTable<AffixTierRow>("ArtifactAffixTier", r => r.id, report);
                total += ValidateTable<FuseRateRow>("ArtifactFuseRate", r => r.id, report);
            }
            catch (Exception e)
            {
                Debug.LogError($"[导表] 校验失败：{e.Message}\n{e}");
                return;
            }

            Debug.Log($"[导表] 校验通过，共 {total} 行\n{report}");
        }

        static int ExportTable<T>(string tableName, Func<T, string> idSelector, StringBuilder report)
            where T : class, new()
        {
            List<T> rows = ReadAndValidate(tableName, idSelector);
            if (rows == null) return 0;

            string json = ConfigJsonWriter.WriteTable(rows, TableVersion);
            string outputPath = Path.Combine(ProjectRoot, OutputFolder, tableName + ".json");
            Directory.CreateDirectory(Path.GetDirectoryName(outputPath) ?? OutputFolder);

            // 不带 BOM，避免某些平台把 BOM 当成 JSON 的第一个字符
            File.WriteAllText(outputPath, json, new UTF8Encoding(false));

            report.AppendLine($"  {tableName}: {rows.Count} 行");
            return rows.Count;
        }

        static int ValidateTable<T>(string tableName, Func<T, string> idSelector, StringBuilder report)
            where T : class, new()
        {
            List<T> rows = ReadAndValidate(tableName, idSelector);
            if (rows == null) return 0;

            report.AppendLine($"  {tableName}: {rows.Count} 行");
            return rows.Count;
        }

        /// <summary>读取 + 映射 + ID 唯一性校验。任一步失败都抛异常，绝不半途写入。</summary>
        static List<T> ReadAndValidate<T>(string tableName, Func<T, string> idSelector)
            where T : class, new()
        {
            string csvPath = Path.Combine(ProjectRoot, SourceFolder, tableName + ".csv");
            if (!File.Exists(csvPath))
            {
                Debug.LogWarning($"[导表] 跳过 {tableName}：找不到 {csvPath}");
                return null;
            }

            CsvTable csv = CsvTableReader.Parse(File.ReadAllText(csvPath, Encoding.UTF8), tableName);
            List<T> rows = CsvRowMapper.MapAll<T>(csv, strict: true);

            // 复用运行时校验逻辑：重复 ID / 空 ID 在这里就会炸
            _ = new ConfigTable<T>(tableName, rows.ToArray(), idSelector);

            return rows;
        }

        static string ProjectRoot => Path.GetFullPath(Path.Combine(Application.dataPath, ".."));

        /// <summary>
        /// 维护配置清单 SO。JSON 不在 Resources 下，运行时按路径读不到，
        /// 必须由某个被场景引用的资产持有它们的引用，Unity 才会把表打进包。
        /// </summary>
        static void UpdateManifest()
        {
            const string manifestPath = OutputFolder + "/ConfigManifest.asset";

            var manifest = AssetDatabase.LoadAssetAtPath<ConfigManifest>(manifestPath);
            if (manifest == null)
            {
                manifest = ScriptableObject.CreateInstance<ConfigManifest>();
                AssetDatabase.CreateAsset(manifest, manifestPath);
            }

            manifest.realm = LoadJsonAsset("Realm");
            manifest.skill = LoadJsonAsset("Skill");
            manifest.skillSet = LoadJsonAsset("SkillSet");
            manifest.artifact = LoadJsonAsset("Artifact");
            manifest.boss = LoadJsonAsset("Boss");
            manifest.building = LoadJsonAsset("Building");
            manifest.gameConfig = LoadJsonAsset("GameConfig");
            manifest.talent = LoadJsonAsset("Talent");
            manifest.pill = LoadJsonAsset("Pill");
            manifest.pillEffect = LoadJsonAsset("PillEffect");
            manifest.pillIngredient = LoadJsonAsset("PillIngredient");
            manifest.shopItem = LoadJsonAsset("ShopItem");
            manifest.tower = LoadJsonAsset("Tower");
            manifest.quest = LoadJsonAsset("Quest");
            manifest.encounter = LoadJsonAsset("Encounter");
            manifest.encounterOption = LoadJsonAsset("EncounterOption");
            manifest.herb = LoadJsonAsset("Herb");
            manifest.caveExpansion = LoadJsonAsset("CaveExpansion");
            manifest.ascensionCodex = LoadJsonAsset("AscensionCodex");
            manifest.artifactAffixTier = LoadJsonAsset("ArtifactAffixTier");
            manifest.artifactDecomposeRule = LoadJsonAsset("ArtifactDecomposeRule");
            manifest.artifactFuseRate = LoadJsonAsset("ArtifactFuseRate");

            EditorUtility.SetDirty(manifest);
            AssetDatabase.SaveAssets();
        }

        static TextAsset LoadJsonAsset(string tableName)
            => AssetDatabase.LoadAssetAtPath<TextAsset>($"{OutputFolder}/{tableName}.json");
    }
}
