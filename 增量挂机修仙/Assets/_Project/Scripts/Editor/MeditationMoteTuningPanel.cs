using System.IO;
using Game.UI;
using UnityEditor;
using UnityEngine;

namespace Game.Editor
{
    /// <summary>
    /// 打坐金尘粒子三档调参面板（unity-tweak 第 2 层）。
    /// 简单档：人话滑条分组；专业档：两层语义量全展开；超专业档：内参接管（默认关）。
    /// 单一应用路径：所有改动（滑条/预设/恢复出厂）都调 ApplyEditing() → 场景组件 Apply(档案)。
    /// </summary>
    public sealed class MeditationMoteTuningPanel : EditorWindow
    {
        const string AssetPath = "Assets/_Project/Tuning/MeditationMoteTuning.asset";
        const string TierAssetPath = "Assets/_Project/Tuning/MeditationMoteRealmTiers.asset";
        const string PrefsTier = "MeditationMoteTuningPanel.Tier";

        MeditationMoteTuning _editing;   // 当前编辑目标（档案；无档案时为临时实例）
        MeditationMoteTuning _asset;     // 已落盘档案（可为空）
        int _tier;                       // 0 简单 1 专业 2 超专业
        string _hint = "";

        [MenuItem("Tools/调参/打坐金尘粒子")]
        public static void Open()
        {
            var w = GetWindow<MeditationMoteTuningPanel>("打坐金尘粒子");
            w.minSize = new Vector2(380f, 420f);
        }

        void OnEnable()
        {
            _tier = EditorPrefs.GetInt(PrefsTier, 0);
            _asset = AssetDatabase.LoadAssetAtPath<MeditationMoteTuning>(AssetPath);
            if (_editing == null)
                _editing = _asset != null ? _asset : CreateInstance<MeditationMoteTuning>();
        }

        void OnGUI()
        {
            DrawTierBar();
            GUILayout.Space(4);
            DrawRealmMode();

            // 开关独立一行（预设不承载关闭语义）
            bool enabled = EditorGUILayout.Toggle(new GUIContent("特效总开关", "关＝不再生成且立即清空现有粒子"), _editing.enabled);
            if (enabled != _editing.enabled) { _editing.enabled = enabled; ApplyEditing(); }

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

        // ---------------- 境界速率分档 ----------------

        void DrawRealmMode()
        {
            var vfxs = FindObjectsByType<Game.UI.MeditationMoteVfx>(FindObjectsInactive.Include, FindObjectsSortMode.None);
            if (vfxs.Length == 0) return;
            var so = new SerializedObject(vfxs);
            var mode = so.FindProperty("realmRateMode");
            if (mode == null) return;
            EditorGUI.BeginChangeCheck();
            EditorGUILayout.PropertyField(mode, new GUIContent("按境界分档（覆盖密度滑条）"));
            if (EditorGUI.EndChangeCheck())
            {
                so.ApplyModifiedProperties();
                foreach (var v in vfxs) v.Apply(_editing);
            }
            if (!mode.boolValue) return;

            EditorGUILayout.HelpBox("速率/寿命由 8 大境界档位决定；下方密度与寿命滑条在境界模式下不生效。", MessageType.None);
            if (GUILayout.Button("创建并绑定境界档位档案"))
            {
                var asset = AssetDatabase.LoadAssetAtPath<Game.UI.MeditationMoteRealmTiers>(TierAssetPath);
                if (asset == null)
                {
                    asset = CreateInstance<Game.UI.MeditationMoteRealmTiers>();
                    asset.ResetToDefaults();
                    AssetDatabase.CreateAsset(asset, TierAssetPath);
                    AssetDatabase.SaveAssets();
                }
                bool dirty = false;
                foreach (var v in vfxs)
                {
                    var vso = new SerializedObject(v);
                    var prop = vso.FindProperty("realmTiers");
                    if (prop != null && prop.objectReferenceValue != asset)
                    {
                        prop.objectReferenceValue = asset;
                        vso.ApplyModifiedProperties();
                        dirty = true;
                    }
                }
                if (dirty) UnityEditor.SceneManagement.EditorSceneManager.MarkAllScenesDirty();
                _hint = "已创建并绑定 " + TierAssetPath;
            }
        }

        // ---------------- 简单档：按用户问题分组，人话滑条 ----------------

        void DrawSimple()
        {
            GUILayout.Label("修为金尘（黄色）", EditorStyles.boldLabel);
            Slider("金尘密度", ref _editing.density, 0f, 3f, "0 不生成，越大越密");
            Slider("金尘大小", ref _editing.size, 0.3f, 3f, "光尘颗粒尺寸");
            Slider("金尘亮度", ref _editing.brightness, 0.2f, 2f, "透明度峰值");
            Slider("星尘密度", ref _editing.sparklesDensity, 0f, 3f, "金色细碎微光的数量");
            GUILayout.Space(6);

            GUILayout.Label("灵石蓝尘（蓝色）", EditorStyles.boldLabel);
            bool stone = EditorGUILayout.Toggle(new GUIContent("灵石尘启用", "蓝色粒子代表灵石增长"), _editing.stoneEnabled);
            if (stone != _editing.stoneEnabled) { _editing.stoneEnabled = stone; ApplyEditing(); }
            Slider("灵石尘密度", ref _editing.stoneDensity, 0f, 3f, "0 不生成，越大越密");
            Slider("灵石尘大小", ref _editing.stoneSize, 0.3f, 3f, "蓝色光尘尺寸");
            ColorField("灵石尘颜色", ref _editing.stoneColor);
            GUILayout.Space(6);

            GUILayout.Label("飘动轨迹", EditorStyles.boldLabel);
            Slider("飘行时长", ref _editing.lifetime, 0.4f, 2.5f, "越大飘得越慢");
            Slider("消失高度", ref _editing.vanishAboveHead, 0f, 300f, "在头顶上方多高消散（像素）");
            Slider("向头顶汇聚", ref _editing.converge, 0f, 1f, "0 原地直上，1 全部飘向头顶");
            Slider("左右摆动", ref _editing.sway, 0f, 1f, "灵气摇曳感");
            GUILayout.Space(6);

            GUILayout.Label("颜色微调", EditorStyles.boldLabel);
            ColorField("金尘颜色", ref _editing.color);
            ColorField("星尘颜色", ref _editing.sparklesColor);
        }

        // ---------------- 专业档：三层语义量全展开 ----------------

        void DrawPro()
        {
            GUILayout.Label("金尘主体层（修为）", EditorStyles.boldLabel);
            Slider("密度", ref _editing.density, 0f, 3f, null);
            Slider("尺寸", ref _editing.size, 0.3f, 3f, null);
            Slider("亮度", ref _editing.brightness, 0.2f, 2f, null);
            Slider("寿命", ref _editing.lifetime, 0.4f, 2.5f, null);
            ColorField("颜色", ref _editing.color);
            GUILayout.Space(6);

            GUILayout.Label("星尘细节层", EditorStyles.boldLabel);
            bool se = EditorGUILayout.Toggle("启用", _editing.sparklesEnabled);
            if (se != _editing.sparklesEnabled) { _editing.sparklesEnabled = se; ApplyEditing(); }
            Slider("密度", ref _editing.sparklesDensity, 0f, 3f, null);
            Slider("尺寸", ref _editing.sparklesSize, 0.3f, 3f, null);
            Slider("亮度", ref _editing.sparklesBrightness, 0.2f, 2f, null);
            Slider("寿命", ref _editing.sparklesLifetime, 0.4f, 2.5f, null);
            ColorField("颜色", ref _editing.sparklesColor);
            GUILayout.Space(6);

            GUILayout.Label("灵石蓝尘层（灵石）", EditorStyles.boldLabel);
            bool stone = EditorGUILayout.Toggle("启用", _editing.stoneEnabled);
            if (stone != _editing.stoneEnabled) { _editing.stoneEnabled = stone; ApplyEditing(); }
            Slider("密度", ref _editing.stoneDensity, 0f, 3f, null);
            Slider("尺寸", ref _editing.stoneSize, 0.3f, 3f, null);
            Slider("亮度", ref _editing.stoneBrightness, 0.2f, 2f, null);
            Slider("寿命", ref _editing.stoneLifetime, 0.4f, 2.5f, null);
            ColorField("颜色", ref _editing.stoneColor);
            GUILayout.Space(6);

            GUILayout.Label("轨迹形状", EditorStyles.boldLabel);
            Slider("消失高度", ref _editing.vanishAboveHead, 0f, 300f, null);
            Slider("汇聚", ref _editing.converge, 0f, 1f, null);
            Slider("摆动", ref _editing.sway, 0f, 1f, null);
        }

        // ---------------- 超专业档：内参接管 ----------------

        void DrawExpert()
        {
            DrawPro();

            GUILayout.Space(8);
            bool expert = EditorGUILayout.Toggle(
                new GUIContent("专家接管内参", "勾选后下方原始内参生效，语义轨迹字段失效"), _editing.expertOverride);
            if (expert != _editing.expertOverride) { _editing.expertOverride = expert; ApplyEditing(); }

            using (new EditorGUI.DisabledScope(!_editing.expertOverride))
            {
                if (!_editing.expertOverride)
                    EditorGUILayout.HelpBox("内参未接管：生成区/淡入淡出/摆动由语义量推导。", MessageType.None);
                GUILayout.Label("生成区（设计像素 1080×1920）", EditorStyles.boldLabel);
                RawField("左带 x 最小", ref _editing.rawSpawnLeftMin);
                RawField("左带 x 最大", ref _editing.rawSpawnLeftMax);
                RawField("右带 x 最小", ref _editing.rawSpawnRightMin);
                RawField("右带 x 最大", ref _editing.rawSpawnRightMax);
                RawField("生成 y 下缘", ref _editing.rawSpawnYMin);
                RawField("生成 y 上缘", ref _editing.rawSpawnYMax);
                RawField("头顶 y", ref _editing.rawHeadTopY);
                GUILayout.Space(4);
                GUILayout.Label("淡入淡出与摆动", EditorStyles.boldLabel);
                Slider("淡入占比", ref _editing.rawFadeIn, 0f, 0.5f, null);
                Slider("淡出占比", ref _editing.rawFadeOut, 0.05f, 0.6f, null);
                Slider("摆动周数", ref _editing.rawWobbleCycles, 0.2f, 6f, null);
                EditorGUILayout.IntSlider(new GUIContent("同屏上限"), _editing.rawMaxAlive, 1, 64);
            }

            if (_editing.expertOverride)
                EditorGUILayout.HelpBox("风险提示：内参互相牵连（如生成区越过人物轮廓会造成粒子穿人）。语义轨迹字段已失效。", MessageType.Warning);
        }

        // ---------------- 操作区：预设 / 保存 / 出厂还原 ----------------

        void DrawActions()
        {
            GUILayout.Label("风格预设", EditorStyles.boldLabel);
            EditorGUILayout.BeginHorizontal();
            if (GUILayout.Button("默认·淡雅")) SetPreset("默认·淡雅");
            if (GUILayout.Button("浓郁灵气")) SetPreset("浓郁灵气");
            if (GUILayout.Button("稀疏清冷")) SetPreset("稀疏清冷");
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
                var def = CreateInstance<MeditationMoteTuning>();
                MeditationMoteTuning.CopyStatics(def, _editing);
                DestroyImmediate(def);
                ApplyEditing();
                _hint = "已恢复交付定档（含重新打开两层开关）。";
            }
            EditorGUILayout.EndHorizontal();
        }

        void SetPreset(string name)
        {
            MeditationMoteTuning.ApplyPreset(_editing, name); // 预设显式打开两层开关
            ApplyEditing();
            _hint = "已应用预设「" + name + "」" + (_asset == null ? "（临时参数，保存到档案后持久）" : "");
        }

        // ---------------- 单一应用路径 ----------------

        /// <summary>轻量应用：只更新场景组件快照（即时上屏），不落盘、不重建 UI。</summary>
        void ApplyEditing()
        {
            foreach (var vfx in FindObjectsByType<Game.UI.MeditationMoteVfx>(FindObjectsInactive.Include, FindObjectsSortMode.None))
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

        /// <summary>把档案引用写进场景里所有金尘组件（首次保存时绑定）。</summary>
        void BindToSceneComponents()
        {
            bool dirty = false;
            foreach (var vfx in FindObjectsByType<Game.UI.MeditationMoteVfx>(FindObjectsInactive.Include, FindObjectsSortMode.None))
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

        void ColorField(string label, ref Color c)
        {
            var nc = EditorGUILayout.ColorField(label, c);
            if (nc != c) { c = nc; ApplyEditing(); }
        }

        void RawField(string label, ref float v)
        {
            float nv = EditorGUILayout.FloatField(label, v);
            if (!Mathf.Approximately(nv, v)) { v = nv; ApplyEditing(); }
        }
    }
}
