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

        // 采样与图集参数：40pt 采样 + 2048² 正方形图集。
        // 曾试过 2048x1024 半面积图集降低启动上传量，但 TextCore 对非正方形图集的字形布局异常，
        // 实测部分字不显示，因此固定正方形；要减启动耗时请从资源数量/堆大小入手。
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

                foreach (char c in ExtractLiteralCharacters(text)) set.Add(c);
            }
        }

        /// <summary>按 C# 词法提取字符串字面量里的字符：跳过注释与字符字面量，兼容 @ / $ 前缀和转义。
        /// 旧版用正则匹配双引号，遇到 '"' 这类字符字面量会打断引号配对，导致后续整段文案（如「危险」）漏收。</summary>
        static IEnumerable<char> ExtractLiteralCharacters(string source)
        {
            int i = 0;
            while (i < source.Length)
            {
                char c = source[i];
                if (c == '/' && i + 1 < source.Length && source[i + 1] == '/')
                {
                    i += 2;
                    while (i < source.Length && source[i] != '\n') i++;
                    continue;
                }
                if (c == '/' && i + 1 < source.Length && source[i + 1] == '*')
                {
                    i += 2;
                    while (i + 1 < source.Length && !(source[i] == '*' && source[i + 1] == '/')) i++;
                    i = System.Math.Min(source.Length, i + 2);
                    continue;
                }
                if (c == '\'')
                {
                    i++;
                    while (i < source.Length)
                    {
                        if (source[i] == '\\') { i += 2; continue; }
                        if (source[i] == '\'') { i++; break; }
                        i++;
                    }
                    continue;
                }

                int prefix = 0;
                bool verbatim = false;
                if (c == '@' && i + 1 < source.Length && source[i + 1] == '"') { verbatim = true; prefix = 1; }
                else if (c == '$' && i + 1 < source.Length && source[i + 1] == '"') { prefix = 1; }
                else if (c == '$' && i + 2 < source.Length && (source[i + 1] == '@' || source[i + 1] == '$') && source[i + 2] == '"') { verbatim = true; prefix = 2; }

                if (c != '"' && prefix == 0) { i++; continue; }

                i += prefix + 1;
                while (i < source.Length)
                {
                    if (verbatim && source[i] == '"' && i + 1 < source.Length && source[i + 1] == '"')
                    {
                        yield return '"';
                        i += 2;
                        continue;
                    }
                    if (!verbatim && source[i] == '\\' && i + 1 < source.Length) { i += 2; continue; }
                    if (source[i] == '"') { i++; break; }
                    if (!char.IsControl(source[i]) && !char.IsSurrogate(source[i])) yield return source[i];
                    i++;
                }
            }
        }
    }
}
