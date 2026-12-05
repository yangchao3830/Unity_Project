using UnityEngine;
using UnityEngine.UIElements;

namespace Game.UI
{
    /// <summary>
    /// 面板滚动区滚动锁：
    /// 内容不足一屏时，滚动范围会被算成负数（content - viewport），
    /// 触摸拖拽就能把整个列表往下拽出边界、露出面板背景（2026-11-30 用户反馈的"随意下拉"）。
    /// 所以内容容器始终兜底一屏最小高度，把可滚动范围压成 0；
    /// 同时隐藏滚动条轨道（此时没有可滚内容，显示轨道只会让人误以为能滚）。
    /// 内容超屏时这个下限不再起作用，恢复 Auto 正常滚动。
    /// 各列表面板在 Refresh（约 0.1s 一次）里调用；布局未定时不判定，下一拍收敛。
    /// </summary>
    public static class PanelListFitter
    {
        public static void Update(ScrollView list)
        {
            if (list == null) return;

            float viewport = list.contentViewport != null ? list.contentViewport.layout.height : 0f;
            if (viewport <= 1f) return;

            // 只写变化值，避免 Refresh 每 0.1s 都把布局标脏
            Length floor = list.contentContainer.style.minHeight.value;
            if (floor.unit != LengthUnit.Pixel || Mathf.Abs(floor.value - viewport) > 0.5f)
                list.contentContainer.style.minHeight = viewport;

            // 兜底后 content 只会在内容真正超屏时大于 viewport，用它判定即可
            float content = list.contentContainer.layout.height;
            bool fits = content <= viewport + 1f;

            var scroller = fits ? ScrollerVisibility.Hidden : ScrollerVisibility.Auto;
            if (list.verticalScrollerVisibility != scroller)
                list.verticalScrollerVisibility = scroller;

            // 首次收敛前可能残留越界偏移，顺手归零
            if (fits && list.scrollOffset != Vector2.zero)
                list.scrollOffset = Vector2.zero;
        }
    }
}
