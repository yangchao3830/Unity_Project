using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UIElements;

namespace Game.UI
{
    /// <summary>
    /// 镇妖塔 Boss 立绘：一张灰黑基调基础怪图 + 运行时按塔层做色相/饱和度染色。
    /// 不同层显示不同颜色的怪物，不为每层单独制图，控制包体。
    /// 基础图由 USS 类 .boss-portrait-tower 挂载（保证打进包体），源纹理首次从
    /// resolvedStyle 读出后静态持有；染色变体只缓存当前层（约 1.6MB RGBA32）。
    /// </summary>
    public static class TowerBossPortrait
    {
        // 层色档（(floor-1) % 8 循环）：-1 = 石像原色；其余为各层妖气目标色相
        static readonly float[] TargetHues = { -1f, 0.02f, 0.09f, 0.33f, 0.50f, 0.62f, 0.76f, 0.87f };
        const float HueBlend = 0.85f;  // 保留少量原图色相差异，骨饰/金纹不完全同色
        const float SatFloor = 0.28f;  // 灰黑石肤抬到层色饱和度，保证各层染色可辨

        /// <summary>USS .boss-portrait-tower 挂载的源图资源名；只接受它，防止读到上一场战斗的立绘。</summary>
        const string SourceTextureName = "ui_monster_tower";

        static Texture2D _source;
        static Texture2D _tinted;
        static int _tintedFloor;

        /// <summary>给立绘元素挂上 floor 层的染色怪图并显示。</summary>
        public static void Apply(VisualElement portrait, int floor)
        {
            if (portrait == null) return;

            // 先挂 USS 源图类并清 inline，第一帧即显示灰黑原图；染色下一帧再覆盖
            portrait.EnableInClassList("boss-portrait-tower", true);
            portrait.style.backgroundImage = new StyleBackground(StyleKeyword.Null);
            portrait.style.display = DisplayStyle.Flex;

            ScheduleTint(portrait, Mathf.Max(1, floor), 8);
        }

        /// <summary>染色要等 USS 类图进入 resolvedStyle（约 1-2 帧），未就绪则逐帧重试。</summary>
        static void ScheduleTint(VisualElement portrait, int floor, int remaining)
        {
            if (portrait == null || remaining <= 0) return;
            portrait.schedule.Execute(() =>
            {
                if (portrait == null || portrait.panel == null) return;
                Texture2D tex = GetTinted(portrait, floor);
                if (tex != null)
                {
                    portrait.style.backgroundImage = new StyleBackground(Background.FromTexture2D(tex));
                    return;
                }
                if (_source == null) ScheduleTint(portrait, floor, remaining - 1); // 源图未就绪，下一帧再试
                // _source 已就绪但染色异常（读像素失败等）时不再重试，保持基础原图
            });
        }

        /// <summary>清掉运行时染色与源图类（切回秘境立绘等场景前调用）。</summary>
        public static void Clear(VisualElement portrait)
        {
            if (portrait == null) return;
            portrait.EnableInClassList("boss-portrait-tower", false);
            portrait.style.backgroundImage = new StyleBackground(StyleKeyword.Null);
            DropCachedSource();
        }

        /// <summary>
        /// 清空静态源图/染色缓存。源图是从 resolvedStyle 读的，若那一刻元素上残留了别的立绘类
        /// （如上一场秘境的 boss-portrait-secret-N），缓存会被污染，此后所有塔层都固定显示同一只怪。
        /// </summary>
        static void DropCachedSource()
        {
            if (_tinted != null) Object.Destroy(_tinted);
            _tinted = null;
            _tintedFloor = 0;
            _source = null;
        }

        static Texture2D GetTinted(VisualElement portrait, int floor)
        {
            if (_tintedFloor == floor && _tinted != null) return _tinted;

            if (_source == null)
            {
                Texture2D candidate;
                try { candidate = portrait.resolvedStyle.backgroundImage.texture; }
                catch { return null; }

                // schedule 回调早于本帧样式重算：刚挂上塔类时 resolvedStyle 可能还是上一场秘境图，
                // 读错并缓存会让整局塔层固定显示同一只秘境怪，所以只接受塔图本身（不合格就继续重试）。
                if (candidate == null || candidate.name != SourceTextureName) return null;
                _source = candidate;
            }

            float targetHue = TargetHues[(floor - 1) % TargetHues.Length];
            if (targetHue < 0f) return _source; // 石像原色层直接用基础图

            try
            {
                var px = _source.GetPixels32();
                var dst = new Texture2D(_source.width, _source.height, TextureFormat.RGBA32, false);
                for (int i = 0; i < px.Length; i++)
                {
                    Color32 c = px[i];
                    Color.RGBToHSV(new Color32(c.r, c.g, c.b, (byte)255), out float h, out float s, out float v);
                    float delta = Mathf.DeltaAngle(h * 360f, targetHue * 360f) / 360f;
                    float nh = Mathf.Repeat(h + delta * HueBlend, 1f);
                    float ns = Mathf.Min(1f, Mathf.Max(s, SatFloor));
                    Color rgb = Color.HSVToRGB(nh, ns, v);
                    px[i] = new Color32(
                        (byte)(rgb.r * 255f),
                        (byte)(rgb.g * 255f),
                        (byte)(rgb.b * 255f),
                        c.a);
                }
                dst.SetPixels32(px);
                dst.Apply(true, true); // 上传 GPU 后放弃 CPU 拷贝

                if (_tinted != null) Object.Destroy(_tinted);
                _tinted = dst;
                _tintedFloor = floor;
                return dst;
            }
            catch
            {
                return null; // 读像素失败（如平台解压限制）时回退基础原图
            }
        }
    }
}
