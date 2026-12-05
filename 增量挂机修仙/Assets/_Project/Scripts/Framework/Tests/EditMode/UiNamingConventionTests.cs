using Game.Framework.UI;
using NUnit.Framework;

namespace Game.Framework.Tests
{
    /// <summary>UI 命名规范测试：图片名与控件名的合法性判定。</summary>
    public class UiNamingConventionTests
    {
        [Test]
        public void ImageName_ValidExamples()
        {
            string[] valid =
            {
                "ui_main_bg_portrait_1080x1920",
                "ui_cave_panel_9s",
                "ui_common_btn_primary_normal",
                "ui_main_icon_cave_normal",
                "ui_main_bar_progress_fill_9s",
                "ui_battle_bg_1440x2560",
                "ui_ascension_decor_gate"
            };

            foreach (string name in valid)
            {
                Assert.That(UiNamingConvention.TryValidateImageName(name, out string error), Is.True, $"{name} 应合法：{error}");
            }
        }

        [Test]
        public void ImageName_RejectsUppercase()
        {
            Assert.That(UiNamingConvention.TryValidateImageName("UI_Main_BG", out string error), Is.False);
            StringAssert.Contains("小写", error);
        }

        [Test]
        public void ImageName_RejectsUnknownModule()
        {
            Assert.That(UiNamingConvention.TryValidateImageName("ui_unknown_bg_normal", out string error), Is.False);
            StringAssert.Contains("模块", error);
        }

        [Test]
        public void ImageName_RejectsUnknownComponent()
        {
            Assert.That(UiNamingConvention.TryValidateImageName("ui_main_sprite_normal", out string error), Is.False);
            StringAssert.Contains("组件", error);
        }

        [Test]
        public void ImageName_RejectsTooFewSegments()
        {
            Assert.That(UiNamingConvention.TryValidateImageName("ui_main", out _), Is.False);
        }

        [Test]
        public void ImageName_RejectsIllegalTailToken()
        {
            // 尾段允许自由命名，但必须是纯小写字母数字（不能带连字符/大写/符号）
            Assert.That(UiNamingConvention.TryValidateImageName("ui_main_btn_super-big", out string error), Is.False);
            StringAssert.Contains("小写字母数字", error);
            Assert.That(UiNamingConvention.TryValidateImageName("ui_main_btn_superBig", out _), Is.False);
        }

        [Test]
        public void ElementName_AcceptsKebabCase()
        {
            Assert.That(UiNamingConvention.IsValidElementName("nav-cave"), Is.True);
            Assert.That(UiNamingConvention.IsValidElementName("realm-progress-label"), Is.True);
            Assert.That(UiNamingConvention.IsValidElementName("progress-fill"), Is.True);
        }

        [Test]
        public void ElementName_RejectsCamelCaseAndUnderscore()
        {
            Assert.That(UiNamingConvention.IsValidElementName("navCave"), Is.False);
            Assert.That(UiNamingConvention.IsValidElementName("nav_cave"), Is.False);
            Assert.That(UiNamingConvention.IsValidElementName("Nav-Cave"), Is.False);
            Assert.That(UiNamingConvention.IsValidElementName("nav--cave"), Is.False);
        }

        [Test]
        public void TryValidateElementName_GivesReason()
        {
            Assert.That(UiNamingConvention.TryValidateElementName("navCave", out string error), Is.False);
            StringAssert.Contains("kebab-case", error);
        }
    }
}
