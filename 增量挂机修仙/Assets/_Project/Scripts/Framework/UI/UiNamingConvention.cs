using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;

namespace Game.Framework.UI
{
    /// <summary>
    /// UI 命名规范校验（纯逻辑，不依赖编辑器，便于单测）。
    ///
    /// 图片命名：ui_{模块}_{组件}_{状态}[_{变体}][_{尺寸}][_9s]
    /// 控件命名：小写 kebab-case，如 nav-cave、realm-progress-label
    ///
    /// 规则来源：Docs/02_UI文档/UI图片命名规范_v1.0.md
    /// </summary>
    public static class UiNamingConvention
    {
        /// <summary>合法模块名。</summary>
        public static readonly HashSet<string> Modules = new HashSet<string>(StringComparer.Ordinal)
        {
            "main", "cave", "skill", "artifact", "pill", "shop", "ascension",
            "tower", "battle", "quest", "secret", "codex", "common"
        };

        /// <summary>合法组件名。</summary>
        public static readonly HashSet<string> Components = new HashSet<string>(StringComparer.Ordinal)
        {
            "bg", "panel", "card", "btn", "icon", "frame", "bar", "decor"
        };

        /// <summary>合法状态名。</summary>
        public static readonly HashSet<string> States = new HashSet<string>(StringComparer.Ordinal)
        {
            "normal", "pressed", "disabled", "selected", "locked"
        };

        /// <summary>合法变体名（样式/朝向/主题）。</summary>
        public static readonly HashSet<string> Variants = new HashSet<string>(StringComparer.Ordinal)
        {
            "primary", "secondary", "gold", "jade",
            "portrait", "landscape",
            "day", "night"
        };

        static readonly Regex ElementNameRegex = new Regex("^[a-z][a-z0-9]*(-[a-z0-9]+)*$", RegexOptions.Compiled);
        static readonly Regex SizeRegex = new Regex("^[0-9]+x[0-9]+$", RegexOptions.Compiled);
        static readonly Regex TailTokenRegex = new Regex("^[a-z0-9]+$", RegexOptions.Compiled);

        /// <summary>校验图片文件名（不含扩展名）。返回 false 时给出原因。</summary>
        public static bool TryValidateImageName(string fileNameWithoutExtension, out string error)
        {
            error = null;
            if (string.IsNullOrEmpty(fileNameWithoutExtension))
            {
                error = "文件名为空";
                return false;
            }

            string name = fileNameWithoutExtension;
            if (name != name.ToLowerInvariant())
            {
                error = "必须全小写";
                return false;
            }

            string[] parts = name.Split('_');
            if (parts.Length < 3)
            {
                error = "至少需要 ui_{模块}_{组件} 三段";
                return false;
            }

            if (parts[0] != "ui")
            {
                error = "必须以 ui_ 开头";
                return false;
            }

            if (!Modules.Contains(parts[1]))
            {
                error = $"未知模块「{parts[1]}」，允许：{string.Join("/", Modules)}";
                return false;
            }

            if (!Components.Contains(parts[2]))
            {
                error = $"未知组件「{parts[2]}」，允许：{string.Join("/", Components)}";
                return false;
            }

            // 剩余段：描述 / 状态 / 变体 / 尺寸 / 9s，顺序不限。
            // 描述（如 icon_cave 里的 cave、btn_meditate 里的 meditate）允许自由命名，
            // 但必须是全小写字母数字；枚举值（状态/变体）只是常见写法，不做强校验。
            for (int i = 3; i < parts.Length; i++)
            {
                string token = parts[i];
                if (token.Length == 0) { error = "存在空段（多写了 _）"; return false; }
                if (TailTokenRegex.IsMatch(token)) continue;

                error = $"段「{token}」只能是全小写字母数字";
                return false;
            }

            return true;
        }

        /// <summary>校验 UXML 控件名（小写 kebab-case）。</summary>
        public static bool IsValidElementName(string elementName)
        {
            if (string.IsNullOrEmpty(elementName)) return false;
            return ElementNameRegex.IsMatch(elementName);
        }

        /// <summary>校验控件名并给出原因。</summary>
        public static bool TryValidateElementName(string elementName, out string error)
        {
            error = null;
            if (string.IsNullOrEmpty(elementName))
            {
                error = "控件名为空";
                return false;
            }

            if (IsValidElementName(elementName)) return true;

            error = "必须是全小写 kebab-case（如 nav-cave、realm-progress-label）";
            return false;
        }
    }
}
