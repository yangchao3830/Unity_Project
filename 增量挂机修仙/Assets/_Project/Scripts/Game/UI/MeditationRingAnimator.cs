using UnityEngine;
using UnityEngine.UIElements;

namespace Game.UI
{
    /// <summary>
    /// 打坐光环动画（贴地法阵版）：
    /// 外层容器 #meditation-vfx 做纵向压扁（scaleY＝台面椭圆短轴/长轴，贴地倾斜），
    /// 内层 #meditation-ring-spin（圆形符文环贴图）在压扁空间内持续自转——
    /// 先转圆、后压扁，合成结果才是"绕地面法线旋转的椭圆法阵"。
    /// 旋转 + 透明度呼吸均为纯 UI Toolkit transform/opacity 赋值，无视频无 RT。
    /// 层级：app-bg（洞窟）→ 本光环 → meditation-figure（人物立绘，最顶）→ app-scrim。
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class MeditationRingAnimator : MonoBehaviour
    {
        [SerializeField] string targetElementName = "meditation-vfx";
        [Tooltip("内层自转元素名（圆形贴图，在外层压扁空间内旋转）")]
        [SerializeField] string spinElementName = "meditation-ring-spin";
        [Tooltip("贴地倾斜度：纵向压扁比例（背景台面椭圆短轴/长轴）")]
        [SerializeField] float groundSquash = 0.174f;
        [Tooltip("旋转速度（度/秒）")]
        [SerializeField] float rotateSpeed = 12f;
        [Tooltip("呼吸周期（秒）")]
        [SerializeField] float pulseSeconds = 3.2f;
        [Tooltip("呼吸最低透明度")]
        [SerializeField] float minOpacity = 0.78f;

        VisualElement _container;
        VisualElement _spin;
        float _t;
        bool _scaleApplied;

        void LateUpdate()
        {
            if (_container == null || _spin == null)
            {
                var document = GetComponent<UIDocument>();
                if (document == null) document = GetComponentInParent<UIDocument>();
                var root = document != null ? document.rootVisualElement : null;
                if (root == null) return;
                _container = root.Q(targetElementName);
                _spin = root.Q(spinElementName);
                if (_container == null || _spin == null) return;
                _scaleApplied = false;
            }

            if (!_scaleApplied)
            {
                _container.transform.scale = new Vector3(1f, groundSquash, 1f);
                _scaleApplied = true;
            }

            _t += Time.deltaTime;
            _spin.transform.rotation = Quaternion.Euler(0f, 0f, (_t * rotateSpeed) % 360f);
            _spin.style.opacity = minOpacity + (1f - minOpacity) * Mathf.Clamp01(0.5f + 0.5f * Mathf.Sin(_t * (2f * Mathf.PI / Mathf.Max(0.1f, pulseSeconds))));
        }
    }
}
