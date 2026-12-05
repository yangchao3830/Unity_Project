using UnityEngine;
using UnityEngine.UIElements;

namespace Game.UI
{
    /// <summary>
    /// 场景舞台适配：背景/光环/金尘/人物四层包在 #meditation-stage（1080x1920 设计坐标）里，
    /// 面板实际设计尺寸偏离 16:9 时按 cover 公式整体等比缩放并居中——
    /// 层间相对位置永不脱节，横向不右移、纵向铺满不露底（与背景图 scale-and-crop 行为一致）。
    /// 修复真机窄长屏（如 19.5:9）整体右偏与底部露黑问题。
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class MeditationStageFitter : MonoBehaviour
    {
        const float DesignWidth = 1080f;
        const float DesignHeight = 1920f;

        [SerializeField] string stageElementName = "meditation-stage";

        VisualElement _root;
        VisualElement _stage;
        float _appliedScale = -1f;

        void OnEnable()
        {
            var document = GetComponent<UIDocument>();
            if (document == null) document = GetComponentInParent<UIDocument>();
            _root = document != null ? document.rootVisualElement : null;
            if (_root == null) return;
            _root.RegisterCallback<GeometryChangedEvent>(OnGeometryChanged);
            Apply(_root.resolvedStyle.width, _root.resolvedStyle.height);
        }

        void OnDisable()
        {
            if (_root != null)
                _root.UnregisterCallback<GeometryChangedEvent>(OnGeometryChanged);
        }

        void OnGeometryChanged(GeometryChangedEvent evt)
        {
            Apply(evt.newRect.width, evt.newRect.height);
        }

        void Apply(float width, float height)
        {
            if (_root == null || !(width > 0f) || !(height > 0f)) return;
            if (_stage == null) _stage = _root.Q(stageElementName);
            if (_stage == null) return;

            float scale = Mathf.Max(width / DesignWidth, height / DesignHeight);
            if (Mathf.Approximately(scale, _appliedScale)) return;
            _appliedScale = scale;
            _stage.transform.scale = new Vector3(scale, scale, 1f);
        }
    }
}
