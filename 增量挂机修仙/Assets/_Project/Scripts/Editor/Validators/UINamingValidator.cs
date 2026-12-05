using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using Game.Framework.UI;
using UnityEditor;
using UnityEngine;

namespace Game.Tools.Validators
{
    /// <summary>
    /// 命名校验：美术图按 UI图片命名规范 检查，UXML 控件名与代码引用互相校验。
    ///
    /// 三类问题：
    /// 1. 图片命名不合规（以后替换美术图时最容易踩）；
    /// 2. UXML 控件名不合规（kebab-case）；
    /// 3. 代码里 Q("xxx") 引用的名字在 UXML 里不存在 —— 改名后最隐蔽的 bug，
    ///    表现是"点了没反应/数字不刷新"，但不会报错。
    /// </summary>
    public static class UINamingValidator
    {
        const string ImageRoot = "Assets/_Project/Art/UI";
        const string UxmlRoot = "Assets/_Project/UI";
        const string ScriptRoot = "Assets/_Project/Scripts";

        static readonly Regex NameAttrRegex = new Regex("name=\"([^\"]+)\"", RegexOptions.Compiled);
        static readonly Regex QueryRegex = new Regex("Q<[^>]+>\\(\\s*\"([^\"]+)\"\\s*\\)", RegexOptions.Compiled);

        [MenuItem("Tools/验证/校验 UI 命名（图片 + 控件）", priority = 200)]
        public static void ValidateAll()
        {
            var report = new StringBuilder();
            int issues = 0;

            issues += ValidateImages(report);
            issues += ValidateElementNames(report);
            issues += ValidateCodeReferences(report);

            if (issues == 0) Debug.Log("[命名校验] 全部通过\n" + report);
            else Debug.LogWarning($"[命名校验] 发现 {issues} 处问题\n{report}");
        }

        static int ValidateImages(StringBuilder report)
        {
            if (!Directory.Exists(ImageRoot)) return 0;

            int issues = 0;
            report.AppendLine("—— 图片命名 ——");

            foreach (string file in Directory.GetFiles(ImageRoot, "*.*", SearchOption.AllDirectories))
            {
                string ext = Path.GetExtension(file).ToLowerInvariant();
                if (ext != ".png" && ext != ".jpg" && ext != ".jpeg") continue;

                string name = Path.GetFileNameWithoutExtension(file);
                if (!UiNamingConvention.TryValidateImageName(name, out string error))
                {
                    issues++;
                    report.AppendLine($"  ✗ {name}{ext}：{error}");
                }
            }

            if (issues == 0) report.AppendLine("  全部合规（或暂无图片）");
            return issues;
        }

        static int ValidateElementNames(StringBuilder report)
        {
            int issues = 0;
            report.AppendLine("—— 控件命名 ——");

            foreach (string file in Directory.GetFiles(UxmlRoot, "*.uxml", SearchOption.AllDirectories))
            {
                string text = File.ReadAllText(file);
                foreach (Match match in NameAttrRegex.Matches(text))
                {
                    string name = match.Groups[1].Value;
                    if (UiNamingConvention.IsValidElementName(name)) continue;

                    issues++;
                    report.AppendLine($"  ✗ {Path.GetFileName(file)}：控件名「{name}」不符合 kebab-case");
                }
            }

            if (issues == 0) report.AppendLine("  全部合规");
            return issues;
        }

        static int ValidateCodeReferences(StringBuilder report)
        {
            int issues = 0;
            report.AppendLine("—— 代码引用 ——");

            var uxmlNames = new HashSet<string>();
            foreach (string file in Directory.GetFiles(UxmlRoot, "*.uxml", SearchOption.AllDirectories))
            {
                foreach (Match match in NameAttrRegex.Matches(File.ReadAllText(file)))
                    uxmlNames.Add(match.Groups[1].Value);
            }

            var referenced = new HashSet<string>();
            foreach (string file in Directory.GetFiles(ScriptRoot, "*.cs", SearchOption.AllDirectories))
            {
                string text = File.ReadAllText(file);
                foreach (Match match in QueryRegex.Matches(text))
                {
                    string name = match.Groups[1].Value;
                    referenced.Add(name);

                    if (uxmlNames.Contains(name)) continue;

                    issues++;
                    report.AppendLine($"  ✗ {Path.GetFileName(file)}：引用了不存在的控件「{name}」");
                }
            }

            // UXML 里定义了但代码没引用的控件只做提示，不算错误（很多是纯装饰）
            var unused = new List<string>();
            foreach (string name in uxmlNames)
            {
                if (!referenced.Contains(name)) unused.Add(name);
            }

            report.AppendLine($"  UXML 控件 {uxmlNames.Count} 个，代码引用 {referenced.Count} 个，未被引用 {unused.Count} 个（提示，非错误）");
            if (issues == 0) report.AppendLine("  引用全部有效");
            return issues;
        }
    }
}
