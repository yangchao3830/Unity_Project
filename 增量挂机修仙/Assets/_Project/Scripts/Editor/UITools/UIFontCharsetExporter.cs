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
    /// 导出项目实际用到的字符集，供「TMP Font Asset Creator / Font Asset 生成」的
    /// 「Characters from File」使用。
    ///
    /// 产出：
    ///   ConfigSource/GameCharacters.txt          纯字符（可直接喂给字体生成工具）
    ///   ConfigSource/GameCharacters_README.md    用法说明 + 字体缺失的字形清单
    ///
    /// UI 文案、配置表新增内容后重跑本菜单即可。
    /// </summary>
    public static class UIFontCharsetExporter
    {
        const string SourceFontPath = "Assets/_Project/Fonts/Body/思源黑体-Regular.otf";
        const string CharsetPath = "ConfigSource/GameCharacters.txt";
        const string ReadmePath = "ConfigSource/GameCharacters_README.md";

        /// <summary>必带字符：ASCII 可打印区 + 中文标点 + 界面符号。</summary>
        const string BaseCharacters =
            " !\"#$%&'()*+,-./0123456789:;<=>?@ABCDEFGHIJKLMNOPQRSTUVWXYZ[\\]^_`abcdefghijklmnopqrstuvwxyz{|}~" +
            "。，、；：？！“”‘’（）《》〈〉【】—…·％＋－×÷＝" +
            "◆←↑→↓★☆√○●□■①②③④⑤⑥⑦⑧⑨⑩";

        [MenuItem("Tools/UI/导出字体字符集（GameCharacters.txt）", priority = 141)]
        public static void Export()
        {
            var sorted = CollectCharacters();
            var all = new StringBuilder(sorted.Count);
            foreach (char c in sorted) all.Append(c);
            string characters = all.ToString();

            File.WriteAllText(CharsetPath, characters, new UTF8Encoding(false));

            string missing = FindMissingGlyphs(characters);
            File.WriteAllText(ReadmePath, BuildReadme(characters.Length, sorted.Count, missing), new UTF8Encoding(false));

            AssetDatabase.Refresh();

            Debug.Log($"[字体] 已导出 {sorted.Count} 个字符 → {CharsetPath}\n" +
                      (string.IsNullOrEmpty(missing) ? "  字体无缺失字形" : $"  字体缺失字形：{missing}"));
        }

        /// <summary>按码位排序去重，保证每次导出结果稳定。</summary>
        static SortedSet<char> CollectCharacters()
        {
            var set = new SortedSet<char>();
            foreach (char c in BaseCharacters) set.Add(c);

            CollectFromFiles("Assets/_Project/UI", "*.uxml", set);
            CollectFromFiles("ConfigSource", "*.csv", set);
            CollectFromFiles("Assets/_Project/Data/Json", "*.json", set);

            // 去掉这几个导出文件自身，避免把说明文字也收进来
            set.Remove('\uFEFF');
            return set;
        }

        static void CollectFromFiles(string root, string pattern, SortedSet<char> set)
        {
            if (!Directory.Exists(root)) return;

            foreach (string file in Directory.GetFiles(root, pattern, SearchOption.AllDirectories))
            {
                // 跳过本工具自己的产出
                string normalized = file.Replace('\\', '/');
                if (normalized.EndsWith("GameCharacters_README.md")) continue;

                string text;
                try { text = File.ReadAllText(file); }
                catch { continue; }

                foreach (char c in text)
                {
                    if (char.IsControl(c)) continue;
                    if (char.IsSurrogate(c)) continue;
                    if (c < 0x20) continue;
                    set.Add(c);
                }
            }
        }

        /// <summary>用源字体试烘一遍，找出字体本身没有的字形（大图集避免「图集满了」误判）。</summary>
        static string FindMissingGlyphs(string characters)
        {
            var font = AssetDatabase.LoadAssetAtPath<Font>(SourceFontPath);
            if (font == null) return string.Empty;

            FontAsset probe = FontAsset.CreateFontAsset(
                font, 32, 4, GlyphRenderMode.SDFAA,
                4096, 4096, AtlasPopulationMode.Dynamic, true);

            probe.TryAddCharacters(characters, out string missing);
            return missing ?? string.Empty;
        }

        static string BuildReadme(int totalCount, int uniqueCount, string missing)
        {
            var sb = new StringBuilder();
            sb.AppendLine("# 字体字符集说明");
            sb.AppendLine();
            sb.AppendLine($"> 由 `Tools > UI > 导出字体字符集` 自动生成，共 **{uniqueCount} 个字符**。");
            sb.AppendLine("> UI 文案或配置表改动后重跑该菜单即可更新。");
            sb.AppendLine();
            sb.AppendLine("## 用法（TMP Font Asset Creator / Font Asset 生成）");
            sb.AppendLine();
            sb.AppendLine("1. 打开 `Window > TextMeshPro > Font Asset Creator`（或 TextCore 的 Font Asset 生成器）");
            sb.AppendLine("2. Source Font File 选 `Assets/_Project/Fonts/Body/思源黑体-Regular.otf`");
            sb.AppendLine("3. Character Set 选 **Characters from File**，文件选 `ConfigSource/GameCharacters.txt`");
            sb.AppendLine("4. Atlas Resolution 建议：1024×1024 起步（当前字符量够用）；Sampling Point Size 40~72");
            sb.AppendLine("5. Render Mode 选 **SDFAA**，Padding 4~6");
            sb.AppendLine("6. Generate → Save 到 `Assets/_Project/Fonts/Body/思源黑体-Regular SDF.asset`（覆盖或另存）");
            sb.AppendLine("7. 生成后把 Text Settings 的默认字体指过去（或者告诉我，我来接）");
            sb.AppendLine();
            sb.AppendLine("## 注意");
            sb.AppendLine();
            sb.AppendLine("- 必须用 **Static** 模式生成：动态模式会把 8MB 的 .otf 打进包，且 WebGL 上首帧会卡。");
            sb.AppendLine("- 静态生成后源字体引用可以置空，包体只剩图集（1024² Alpha8 ≈ 1MB）。");
            sb.AppendLine();
            sb.AppendLine("## 字体缺失的字形");
            sb.AppendLine();

            if (string.IsNullOrEmpty(missing))
            {
                sb.AppendLine("无。思源黑体-Regular 覆盖了当前字符集的全部字形。");
            }
            else
            {
                sb.AppendLine($"思源黑体-Regular **不包含**以下字形，界面上会显示成方块，需要换字符或换字体：");
                sb.AppendLine();
                sb.AppendLine("```");
                foreach (char c in missing)
                {
                    sb.AppendLine($"{c}  U+{(int)c:X4}");
                }
                sb.AppendLine("```");
            }

            return sb.ToString();
        }
    }
}
