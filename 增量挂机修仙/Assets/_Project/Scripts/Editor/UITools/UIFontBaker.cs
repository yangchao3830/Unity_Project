using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;
using UnityEngine.TextCore.LowLevel;
using UnityEngine.TextCore.Text;

namespace Game.Tools.UITools
{
    /// <summary>
    /// 按项目实际用到的字符集烘焙「静态」SDF 字体资产。
    ///
    /// 为什么不用动态字体：
    /// 动态字体在运行时按需生成字形，必须把整个 .otf（本项目的思源黑体约 8.4MB）打进包，
    /// 并且 WebGL 上首次出现新字会触发光栅化卡顿。
    /// 静态字体只带已烘焙的字形图集，源字体可以置空，包体更小、运行时零开销。
    ///
    /// 字符集来源：UI 的 UXML + 配置表 CSV + 导出的 JSON + 基础 ASCII/标点。
    /// 新增文案（新境界名、新道具名）后重跑本菜单即可。
    /// </summary>
    public static class UIFontBaker
    {
        const string SourceFontPath = "Assets/_Project/Fonts/Body/思源黑体-Regular.otf";
        const string OutputPath = "Assets/_Project/Fonts/Body/思源黑体-Regular SDF Static.asset";
        const string TextSettingsPath = "Assets/_Project/Fonts/Body/UITK Text Settings.asset";

        // 采样与图集参数：40pt 采样 + 2048 图集，兼顾清晰度与包体（≈2MB）
        // 包体优化时字符集扩到约 1000 字（含 UI 代码文案），1024 图集会溢出到第二张图集，
        // 因此固定 2048；若字符数继续增长到约 1600，再减小采样或改用多图集评估。
        const int SamplingPointSize = 40;
        const int AtlasPadding = 5;
        const int AtlasWidth = 2048;
        const int AtlasHeight = 2048;

        /// <summary>必带的字符：ASCII 可打印区 + 中文标点 + 界面常用符号。</summary>
        const string BaseCharacters =
            " !\"#$%&'()*+,-./0123456789:;<=>?@ABCDEFGHIJKLMNOPQRSTUVWXYZ[\\]^_`abcdefghijklmnopqrstuvwxyz{|}~" +
            "。，、；：？！“”‘’（）《》〈〉【】—…·％＋－×÷＝" +
            "◆←↑→↓★☆√○●□■①②③④⑤⑥⑦⑧⑨⑩";

        [MenuItem("Tools/UI/烘焙静态中文字体（按项目字符集）", priority = 140)]
        public static void Bake()
        {
            var font = AssetDatabase.LoadAssetAtPath<Font>(SourceFontPath);
            if (font == null)
            {
                Debug.LogError($"[字体] 找不到源字体：{SourceFontPath}");
                return;
            }

            string characters = CollectCharacters();
            Debug.Log($"[字体] 收集到 {characters.Length} 个唯一字符，开始烘焙（{SamplingPointSize}pt / {AtlasWidth}×{AtlasHeight}）…");

            FontAsset fontAsset = FontAsset.CreateFontAsset(
                font, SamplingPointSize, AtlasPadding, GlyphRenderMode.SDFAA,
                AtlasWidth, AtlasHeight, AtlasPopulationMode.Dynamic, true);

            if (!fontAsset.TryAddCharacters(characters, out string missing))
            {
                Debug.LogWarning($"[字体] 有字符无法烘焙（可能字体不含该字形）：{missing}");
            }

            // 烘焙完转静态：运行时不再需要源字体，也不会再做光栅化
            fontAsset.atlasPopulationMode = AtlasPopulationMode.Static;
            fontAsset.name = "思源黑体-Regular SDF Static";

            // 先清掉旧文件，避免残留旧图集
            if (AssetDatabase.LoadAssetAtPath<Object>(OutputPath) != null)
                AssetDatabase.DeleteAsset(OutputPath);

            AssetDatabase.CreateAsset(fontAsset, OutputPath);

            // 图集纹理与材质必须作为子资源保存
            if (fontAsset.atlasTextures != null)
            {
                for (int i = 0; i < fontAsset.atlasTextures.Length; i++)
                {
                    Texture2D texture = fontAsset.atlasTextures[i];
                    if (texture == null) continue;
                    texture.name = fontAsset.name + " Atlas " + i;
                    AssetDatabase.AddObjectToAsset(texture, fontAsset);
                }
            }

            if (fontAsset.material != null)
            {
                fontAsset.material.name = fontAsset.name + " Material";
                AssetDatabase.AddObjectToAsset(fontAsset.material, fontAsset);
            }

            EditorUtility.SetDirty(fontAsset);
            AssetDatabase.SaveAssets();
            AssetDatabase.ImportAsset(OutputPath, ImportAssetOptions.ForceUpdate);

            // 静态字体不再需要源字体引用，置空避免把 8MB 的 otf 打进包
            var serialized = new SerializedObject(fontAsset);
            var sourceProp = serialized.FindProperty("m_SourceFontFile");
            if (sourceProp != null) sourceProp.objectReferenceValue = null;
            serialized.ApplyModifiedPropertiesWithoutUndo();
            EditorUtility.SetDirty(fontAsset);
            AssetDatabase.SaveAssets();

            WireUp(fontAsset);
            ReportSize(fontAsset, characters.Length);
        }

        static void WireUp(FontAsset fontAsset)
        {
            // UI Toolkit 文本设置：默认字体换成静态字体，清空 fallback
            var textSettings = AssetDatabase.LoadAssetAtPath<Object>(TextSettingsPath);
            if (textSettings != null)
            {
                var so = new SerializedObject(textSettings);
                so.FindProperty("m_DefaultFontAsset").objectReferenceValue = fontAsset;
                var fallback = so.FindProperty("m_FallbackFontAssets");
                if (fallback != null) fallback.arraySize = 0;
                so.ApplyModifiedPropertiesWithoutUndo();
                EditorUtility.SetDirty(textSettings);
            }

            // 场景里的 uiFont 字段
            var controllers = Object.FindObjectsOfType<Game.UI.MainScreenController>(true);
            foreach (var controller in controllers)
            {
                var so = new SerializedObject(controller);
                var prop = so.FindProperty("uiFont");
                if (prop == null) continue;
                prop.objectReferenceValue = fontAsset;
                so.ApplyModifiedPropertiesWithoutUndo();
                EditorUtility.SetDirty(controller);
            }

            AssetDatabase.SaveAssets();
        }

        static void ReportSize(FontAsset fontAsset, int characterCount)
        {
            long totalBytes = 0;
            var sb = new StringBuilder();
            sb.AppendLine($"[字体] 烘焙完成：{characterCount} 个字符");

            foreach (Object asset in AssetDatabase.LoadAllAssetsAtPath(OutputPath))
            {
                if (asset is Texture2D texture)
                {
                    long bytes = UnityEngine.Profiling.Profiler.GetRuntimeMemorySizeLong(texture);
                    totalBytes += bytes;
                    sb.AppendLine($"  图集 {texture.width}×{texture.height} {texture.format} ≈ {bytes / 1024f / 1024f:F2}MB（未压缩）");
                }
            }

            sb.AppendLine($"  源字体引用已置空（.otf 不会被打进包）");
            sb.AppendLine($"  资产路径：{OutputPath}");
            Debug.Log(sb.ToString());
        }

        /// <summary>扫描 UXML / CSV / JSON，收集所有会显示在界面上的字符。</summary>
        static string CollectCharacters()
        {
            var set = new HashSet<char>();
            foreach (char c in BaseCharacters) set.Add(c);

            CollectFromFiles("Assets/_Project/UI", "*.uxml", set);
            CollectFromFiles("ConfigSource", "*.csv", set);
            CollectFromFiles("Assets/_Project/Data/Json", "*.json", set);
            CollectFromCSharpLiterals("Assets/_Project/Scripts", set);

            var builder = new StringBuilder(set.Count);
            foreach (char c in set) builder.Append(c);
            return builder.ToString();
        }

        static void CollectFromFiles(string root, string pattern, HashSet<char> set)
        {
            if (!Directory.Exists(root)) return;

            foreach (string file in Directory.GetFiles(root, pattern, SearchOption.AllDirectories))
            {
                string text;
                try { text = File.ReadAllText(file); }
                catch { continue; }

                foreach (char c in text)
                {
                    // 只收集可见字符，跳过控制符与代理对
                    if (char.IsControl(c)) continue;
                    if (char.IsSurrogate(c)) continue;
                    if (c < 0x20) continue;
                    set.Add(c);
                }
            }
        }

        /// <summary>UI 代码里的文案（面板标题、按钮文字、单位符号）不在 UXML/CSV 中，单独收集字符串字面量。
        /// 数字格式化（万/亿）与状态提示分散在 Framework 层，因此扫描整个 Scripts，只跳过 Editor 目录。</summary>
        static void CollectFromCSharpLiterals(string root, HashSet<char> set)
        {
            if (!Directory.Exists(root)) return;

            foreach (string file in Directory.GetFiles(root, "*.cs", SearchOption.AllDirectories))
            {
                if (file.Replace('\\', '/').Contains("/Editor/")) continue;
                string text;
                try { text = File.ReadAllText(file); }
                catch { continue; }

                // 去掉注释，只取双引号字面量
                text = System.Text.RegularExpressions.Regex.Replace(text, @"/\*.*?\*/", " ", System.Text.RegularExpressions.RegexOptions.Singleline);
                text = System.Text.RegularExpressions.Regex.Replace(text, @"//[^\n]*", " ");
                foreach (System.Text.RegularExpressions.Match m in System.Text.RegularExpressions.Regex.Matches(text, "\"((?:[^\"\\\\]|\\\\.)*)\""))
                {
                    foreach (char c in m.Groups[1].Value)
                    {
                        if (char.IsControl(c)) continue;
                        if (char.IsSurrogate(c)) continue;
                        set.Add(c);
                    }
                }
            }
        }
    }
}
