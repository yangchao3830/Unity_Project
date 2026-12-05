using UnityEngine;
using UnityEngine.TextCore.Text;
using UnityEngine.UIElements;
using TextElement = UnityEngine.UIElements.TextElement;

namespace Game.UI
{
    /// <summary>
    /// UI 字体统一入口。
    ///
    /// 为什么要用代码强制设置而不是只靠 USS / PanelSettings：
    /// 运行时默认主题（UnityDefaultRuntimeTheme）会给文本元素指定自己的字体（Inter），
    /// 优先级高于继承，导致中文全部缺字。这里在构建完界面后把整棵树的文本元素
    /// 统一改成项目指定的思源黑体，之后动态创建的控件（列表行等）也会再套一次。
    /// </summary>
    public static class UIFonts
    {
        public static FontAsset Default { get; private set; }

        public static void Initialize(FontAsset font)
        {
            Default = font;
        }

        /// <summary>把整棵子树里的文本元素都设为默认字体。</summary>
        public static void Apply(VisualElement root)
        {
            if (root == null || Default == null) return;

            var definition = new StyleFontDefinition(Default);

            if (root is TextElement rootText) rootText.style.unityFontDefinition = definition;

            root.Query<TextElement>().ForEach(element => element.style.unityFontDefinition = definition);
        }
    }
}
