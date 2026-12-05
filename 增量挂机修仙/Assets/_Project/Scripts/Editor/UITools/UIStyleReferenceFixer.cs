using System.IO;
using System.Text.RegularExpressions;
using UnityEditor;
using UnityEngine;
using UnityEngine.UIElements;

namespace Game.Tools.UITools
{
    /// <summary>
    /// 把 UXML 里 &lt;Style src&gt; 的统一改为 Unity 规范的完整 URI。
    ///
    /// 为什么需要：UI Builder 只认 Unity 自己生成的形式
    ///   project://database/{路径}?fileID={本地文件ID}&amp;guid={GUID}&amp;type=3
    /// 只写 project://database/路径 时，运行时能加载（我们的 Play 已验证），
    /// 但 UI Builder 的画布可能解析不出来，表现就是「打开什么也看不到」。
    /// </summary>
    public static class UIStyleReferenceFixer
    {
        const string StyleSheetPath = "Assets/_Project/UI/Styles/DesignSystem.uss";
        const string UxmlRoot = "Assets/_Project/UI";

        [MenuItem("Tools/UI/修复 UXML 样式引用（UI Builder 用）", priority = 130)]
        public static void FixAll()
        {
            var styleSheet = AssetDatabase.LoadAssetAtPath<StyleSheet>(StyleSheetPath);
            if (styleSheet == null)
            {
                Debug.LogError($"[UI] 找不到样式表：{StyleSheetPath}");
                return;
            }

            if (!AssetDatabase.TryGetGUIDAndLocalFileIdentifier(styleSheet, out string guid, out long fileId))
            {
                Debug.LogError("[UI] 无法取到样式表的 GUID");
                return;
            }

            string uri = $"project://database/{StyleSheetPath}?fileID={fileId}&guid={guid}&type=3";
            uri = uri.Replace("&", "&amp;"); // XML 属性里 & 必须转义

            string[] files = Directory.GetFiles(UxmlRoot, "*.uxml", SearchOption.AllDirectories);
            int fixedCount = 0;

            foreach (string file in files)
            {
                string text = File.ReadAllText(file);
                string replaced = Regex.Replace(text, "<Style[^>]*src=\"[^\"]*\"[^>]*/>", $"<Style src=\"{uri}\" />");
                if (replaced == text) continue;

                File.WriteAllText(file, replaced);
                AssetDatabase.ImportAsset(file, ImportAssetOptions.ForceUpdate);
                fixedCount++;
            }

            AssetDatabase.Refresh();
            Debug.Log($"[UI] 已修复 {fixedCount} 个 UXML 的样式引用：\n{uri}");
        }
    }
}
