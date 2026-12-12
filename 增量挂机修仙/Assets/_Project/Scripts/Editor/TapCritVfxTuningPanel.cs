using System.IO;
using Game.UI;
using UnityEditor;
using UnityEngine;

namespace Game.Editor
{
    /// <summary>
    /// 点击暴击特效三档调参面板（unity-tweak 第 2 层）。
    /// 简单档：按「点击手感 / 暴击表现 / 震屏 / 飘字」分组的纯人话滑条；
    /// 专业档：全部语义量展开；超专业档：火花飞散倍率/缓动/池上限等内参接管（默认关）。
    /// 单一应用路径：所有改动（滑条/预设/恢复出厂）都走 ApplyEditing() → 场景组件 Apply(档案)。
    /// </summary>
    public sealed class TapCritVfxTuningPanel : EditorWindow
    {
        const string AssetPath = "Assets/_Project/Tuning/TapCritVfxTuning.asset";
        const string PrefsTier = "TapCritVfxTuningPanel.Tier";

        TapCritVfxTuning _editing;
        TapCritVfxTuning _asset;
        int _tier;
        string _hint = "";

        [MenuItem("Tools/调参/点击暴击特效")]
        public static void Open()
        {
            var w = GetWindow<TapCritVfxTuningPanel>("点击暴击特效");
            w.minSize = new Vector2(380f, 460f);
        }

        void OnEnable()
        {
            _tier = EditorPrefs.GetInt(PrefsTier, 0);
            _asset = AssetDatabase.LoadAssetAtPath<TapCritVfxTuning>(AssetPath);
            if (_editing == null)
                _editing = _asset != null ? _asset : CreateInstance<TapCritVfxTuning>();
        }

        void OnGUI()
        {
            DrawTierBar();
            GUILayout.Space(4);

            // 开关独立一行（预设不承载关闭语义）
            bool enabled = EditorGUILayout.Toggle(
                new GUIContent("暴击爆发总开关", "关＝暴击只剩飘字与文字提示；普通点击涟漪由下面的「点击涟漪」单独控制"),
                _editing.critEnabled);
            if (enabled != _editing.critEnabled) { _editing.critEnabled = enabled; ApplyEditing(); }

            switch (_tier)
            {
                case 0: DrawSimple(); break;
                case 1: DrawPro(); break;
                default: DrawExpert(); break;
            }

            GUILayout.Space(8);
            DrawActions();

            if (!string.IsNullOrEmpty(_hint))
            {
                GUILayout.Space(4);
                EditorGUILayout.HelpBox(_hint, MessageType.Info);
            }

            if (_asset == null)
                EditorGUILayout.HelpBox("当前编辑的是临时参数（未落盘）。点「保存到档案」持久化并绑定到场景。", MessageType.Warning);
            EditorGUILayout.HelpBox(
                PlayerSettings.productName + " · 生效规则：运行中拖动即时上屏（不承诺持久）；点「保存到档案」后重启工程仍生效。",
                MessageType.None);
        }

        void DrawTierBar()
        {
            EditorGUILayout.BeginHorizontal();
            GUILayout.FlexibleSpace();
            string[] names = { "简单", "专业", "超专业" };
            for (int i = 0; i < names.Length; i++)
            {
                bool on = GUILayout.Toggle(_tier == i, names[i], "Button", GUILayout.Width(76f));
                if (on && _tier != i) { _tier = i; EditorPrefs.SetInt(PrefsTier, i); }
            }
            GUILayout.FlexibleSpace();
            EditorGUILayout.EndHorizontal();
        }

        // ---------------- 简单档：按用户问题分组 ----------------

        void DrawSimple()
        {
            GUILayout.Label("点击手感（普通点击）", EditorStyles.boldLabel);
            bool tap = EditorGUILayout.Toggle(new GUIContent("点击涟漪启用", "普通点击在手指位置出小涟漪"), _editing.tapEnabled);
            if (tap != _editing.tapEnabled) { _editing.tapEnabled = tap; ApplyEditing(); }
            Slider("涟漪大小", ref _editing.tapRadius, 20f, 240f, "涟漪扩散到的半径（像素）");
            Slider("涟漪时长", ref _editing.tapSeconds, 0.15f, 1.2f, "从出现到消散多久（秒）");
            Slider("涟漪亮度", ref _editing.tapBrightness, 0f, 2f, "越亮越显眼");
            IntSlider("点击小光点", ref _editing.tapSparkCount, 0, 12, "普通点击溅出的小光点数量");
            ColorField("涟漪颜色", ref _editing.tapColor);
            GUILayout.Space(6);

            GUILayout.Label("暴击表现（与普通点击拉开差距）", EditorStyles.boldLabel);
            Slider("爆发半径", ref _editing.critRadius, 80f, 520f, "人物中心冲击环扩散到的半径（像素）");
            Slider("爆发时长", ref _editing.critSeconds, 0.2f, 1.5f, "冲击环持续时间（秒）");
            Slider("光环粗细", ref _editing.critRingWidth, 2f, 30f, "冲击环粗细：越粗越有份量");
            Slider("爆发亮度", ref _editing.critBrightness, 0f, 2f, "冲击环与光晕的亮度倍率");
            IntSlider("火花数量", ref _editing.critSparkCount, 0, 40, "向四周飞散的火花数量");
            Slider("火花大小", ref _editing.critSparkSize, 4f, 48f, "单颗火花尺寸（像素）");
            ColorField("暴击金色", ref _editing.critColor);
            ColorField("灵石蓝色", ref _editing.stoneCritColor);
            GUILayout.Space(6);

            GUILayout.Label("震屏（只有暴击会震）", EditorStyles.boldLabel);
            bool shake = EditorGUILayout.Toggle(new GUIContent("震屏启用", "普通点击永不震屏，保证两者区别"), _editing.shakeEnabled);
            if (shake != _editing.shakeEnabled) { _editing.shakeEnabled = shake; ApplyEditing(); }
            Slider("震动幅度", ref _editing.shakeStrength, 0f, 40f, "最大位移（像素），0＝不晃");
            Slider("震动时长", ref _editing.shakeSeconds, 0.05f, 0.6f, "持续多久（秒）");
            GUILayout.Space(6);

            GUILayout.Label("飘字（点击收益的 +修为 / +灵石 大数字）", EditorStyles.boldLabel);
            bool label = EditorGUILayout.Toggle(new GUIContent("飘字动效启用", "关＝文字照常显示，但不弹、不浮、不淡出"), _editing.labelEnabled);
            if (label != _editing.labelEnabled) { _editing.labelEnabled = label; ApplyEditing(); }
            Slider("数值字号", ref _editing.labelFontSize, 32f, 84f, "1080 宽参考下的像素字号：越大越醒目");
            Slider("单位比例", ref _editing.labelUnitScale, 0.3f, 0.7f, "单位字号 = 数值字号 × 该比例");
            Slider("上浮距离", ref _editing.labelRisePx, 0f, 40f, "每次点击从下方顶入后向上浮多少像素");
            Slider("入场回弹", ref _editing.labelEnterSeconds, 0.05f, 0.4f, "从 0.82 放大到峰值的时长（秒）");
            Slider("普通弹幅", ref _editing.labelEnterScale, 1f, 2.5f, "普通点击的放大峰值");
            Slider("驻留时长", ref _editing.labelHoldSeconds, 0.3f, 2f, "飘字停留多久（秒），到点淡出隐藏");
            Slider("淡出时长", ref _editing.labelFadeSeconds, 0.05f, 0.6f, "末段渐隐时长（秒）");
            bool pop = EditorGUILayout.Toggle(new GUIContent("暴击放大", "暴击时用更大的峰值再弹一次"), _editing.labelPopEnabled);
            if (pop != _editing.labelPopEnabled) { _editing.labelPopEnabled = pop; ApplyEditing(); }
            Slider("暴击倍率", ref _editing.labelPopScale, 1f, 2.5f, "暴击时飘字放大到的倍率");
        }

        // ---------------- 专业档：全部语义量 ----------------

        void DrawPro()
        {
            GUILayout.Label("普通点击涟漪", EditorStyles.boldLabel);
            bool tap = EditorGUILayout.Toggle("启用", _editing.tapEnabled);
            if (tap != _editing.tapEnabled) { _editing.tapEnabled = tap; ApplyEditing(); }
            Slider("半径", ref _editing.tapRadius, 20f, 240f, null);
            Slider("时长", ref _editing.tapSeconds, 0.15f, 1.2f, null);
            Slider("粗细", ref _editing.tapWidth, 1f, 12f, null);
            Slider("亮度", ref _editing.tapBrightness, 0f, 2f, null);
            IntSlider("小光点数量", ref _editing.tapSparkCount, 0, 12, null);
            ColorField("颜色", ref _editing.tapColor);
            GUILayout.Space(6);

            GUILayout.Label("暴击爆发", EditorStyles.boldLabel);
            bool crit = EditorGUILayout.Toggle("启用", _editing.critEnabled);
            if (crit != _editing.critEnabled) { _editing.critEnabled = crit; ApplyEditing(); }
            Slider("半径", ref _editing.critRadius, 80f, 520f, null);
            Slider("时长", ref _editing.critSeconds, 0.2f, 1.5f, null);
            Slider("环粗细", ref _editing.critRingWidth, 2f, 30f, null);
            Slider("亮度", ref _editing.critBrightness, 0f, 2f, null);
            ColorField("主色（金）", ref _editing.critColor);
            ColorField("灵石色（蓝）", ref _editing.stoneCritColor);
            Slider("光晕大小倍率", ref _editing.critGlowScale, 0f, 2.5f, "0＝不要中心光晕");
            Slider("光晕时长", ref _editing.critGlowSeconds, 0.1f, 1.2f, null);
            IntSlider("火花数量", ref _editing.critSparkCount, 0, 40, null);
            Slider("火花大小", ref _editing.critSparkSize, 4f, 48f, null);
            Slider("火花时长", ref _editing.critSparkSeconds, 0.15f, 1.2f, null);
            GUILayout.Space(6);

            GUILayout.Label("震屏", EditorStyles.boldLabel);
            bool shake = EditorGUILayout.Toggle("启用", _editing.shakeEnabled);
            if (shake != _editing.shakeEnabled) { _editing.shakeEnabled = shake; ApplyEditing(); }
            Slider("幅度", ref _editing.shakeStrength, 0f, 40f, null);
            Slider("时长", ref _editing.shakeSeconds, 0.05f, 0.6f, null);
            Slider("频率", ref _editing.shakeFrequency, 5f, 60f, null);
            GUILayout.Space(6);

            GUILayout.Label("飘字（点击收益）", EditorStyles.boldLabel);
            bool label = EditorGUILayout.Toggle("飘字动效启用", _editing.labelEnabled);
            if (label != _editing.labelEnabled) { _editing.labelEnabled = label; ApplyEditing(); }
            Slider("数值字号", ref _editing.labelFontSize, 32f, 84f, null);
            Slider("单位比例", ref _editing.labelUnitScale, 0.3f, 0.7f, null);
            Slider("上浮距离", ref _editing.labelRisePx, 0f, 40f, null);
            Slider("入场回弹", ref _editing.labelEnterSeconds, 0.05f, 0.4f, null);
            Slider("普通弹幅", ref _editing.labelEnterScale, 1f, 2.5f, null);
            Slider("驻留时长", ref _editing.labelHoldSeconds, 0.3f, 2f, null);
            Slider("淡出时长", ref _editing.labelFadeSeconds, 0.05f, 0.6f, null);
            bool pop = EditorGUILayout.Toggle("暴击放大", _editing.labelPopEnabled);
            if (pop != _editing.labelPopEnabled) { _editing.labelPopEnabled = pop; ApplyEditing(); }
            Slider("暴击倍率", ref _editing.labelPopScale, 1f, 2.5f, null);
            Slider("暴击回弹时长", ref _editing.labelPopSeconds, 0.05f, 0.5f, null);
            Slider("涟漪最小间隔", ref _editing.minInterval, 0.02f, 0.4f, "连点过快时普通涟漪的节流间隔");
        }

        // ---------------- 超专业档：内参接管 ----------------

        void DrawExpert()
        {
            DrawPro();

            GUILayout.Space(8);
            bool expert = EditorGUILayout.Toggle(
                new GUIContent("专家接管内参", "勾选后下方原始内参生效，火花飞散距离/缓动/池上限改由内参决定"), _editing.expertOverride);
            if (expert != _editing.expertOverride) { _editing.expertOverride = expert; ApplyEditing(); }

            using (new EditorGUI.DisabledScope(!_editing.expertOverride))
            {
                if (!_editing.expertOverride)
                    EditorGUILayout.HelpBox("内参未接管：火花飞散距离、缓动、池上限由语义量推导。", MessageType.None);
                Slider("火花飞散倍率", ref _editing.rawSparkReach, 0.2f, 1.6f, "飞散距离 = 爆发半径 × 该倍率");
                Slider("圆环缓动指数", ref _editing.rawRingEase, 0.8f, 5f, "越大越先快后慢");
                Slider("火花缓动指数", ref _editing.rawSparkEase, 0.6f, 4f, null);
                RawInt("圆环池上限", ref _editing.rawPoolRings);
                RawInt("光晕池上限", ref _editing.rawPoolGlows);
                RawInt("火花池上限", ref _editing.rawPoolSparks);
            }

            if (_editing.expertOverride)
                EditorGUILayout.HelpBox("风险提示：池上限过小会导致连点时特效被丢弃；缓动指数修改后语义档的时长观感会改变。", MessageType.Warning);
        }

        // ---------------- 操作区 ----------------

        void DrawActions()
        {
            GUILayout.Label("风格预设", EditorStyles.boldLabel);
            EditorGUILayout.BeginHorizontal();
            if (GUILayout.Button("默认·克制")) SetPreset("默认·克制");
            if (GUILayout.Button("金光澎湃")) SetPreset("金光澎湃");
            if (GUILayout.Button("极简涟漪")) SetPreset("极简涟漪");
            EditorGUILayout.EndHorizontal();
            GUILayout.Space(6);

            EditorGUILayout.BeginHorizontal();
            if (GUILayout.Button("保存到档案"))
            {
                SaveAsset();
                _hint = "已保存到 " + AssetPath + "，并已绑定到场景组件；重启工程仍生效。";
            }
            if (GUILayout.Button("恢复出厂定档"))
            {
                var def = CreateInstance<TapCritVfxTuning>();
                TapCritVfxTuning.CopyStatics(def, _editing);
                DestroyImmediate(def);
                ApplyEditing();
                _hint = "已恢复交付定档（含重新打开各开关）。";
            }
            EditorGUILayout.EndHorizontal();
        }

        void SetPreset(string name)
        {
            TapCritVfxTuning.ApplyPreset(_editing, name);
            ApplyEditing();
            _hint = "已应用预设「" + name + "」" + (_asset == null ? "（临时参数，保存到档案后持久）" : "");
        }

        // ---------------- 单一应用路径 ----------------

        void ApplyEditing()
        {
            foreach (var vfx in FindObjectsByType<TapCritVfx>(FindObjectsInactive.Include, FindObjectsSortMode.None))
                vfx.Apply(_editing);
            Repaint();
        }

        void SaveAsset()
        {
            if (_asset == null)
            {
                var dir = Path.GetDirectoryName(AssetPath);
                if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir)) Directory.CreateDirectory(dir);
                AssetDatabase.CreateAsset(_editing, AssetPath);
                _asset = _editing;
                BindToSceneComponents();
            }
            EditorUtility.SetDirty(_asset);
            AssetDatabase.SaveAssets();
        }

        void BindToSceneComponents()
        {
            bool dirty = false;
            foreach (var vfx in FindObjectsByType<TapCritVfx>(FindObjectsInactive.Include, FindObjectsSortMode.None))
            {
                var so = new SerializedObject(vfx);
                var prop = so.FindProperty("tuning");
                if (prop != null && prop.objectReferenceValue != _asset)
                {
                    prop.objectReferenceValue = _asset;
                    so.ApplyModifiedProperties();
                    dirty = true;
                }
            }
            if (dirty) UnityEditor.SceneManagement.EditorSceneManager.MarkAllScenesDirty();
        }

        // ---------------- 控件助手（改动即轻量应用） ----------------

        void Slider(string label, ref float v, float min, float max, string tip)
        {
            float nv = EditorGUILayout.Slider(new GUIContent(label, tip), v, min, max);
            if (!Mathf.Approximately(nv, v)) { v = nv; ApplyEditing(); }
        }

        void IntSlider(string label, ref int v, int min, int max, string tip)
        {
            int nv = EditorGUILayout.IntSlider(new GUIContent(label, tip), v, min, max);
            if (nv != v) { v = nv; ApplyEditing(); }
        }

        void ColorField(string label, ref Color c)
        {
            var nc = EditorGUILayout.ColorField(label, c);
            if (nc != c) { c = nc; ApplyEditing(); }
        }

        void RawInt(string label, ref int v)
        {
            int nv = EditorGUILayout.IntField(label, v);
            if (nv != v) { v = nv; ApplyEditing(); }
        }
    }
}
