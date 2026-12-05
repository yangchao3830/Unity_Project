using UnityEditor;
using UnityEngine;

namespace Game.Tools.UITools
{
    /// <summary>
    /// 用 UI Builder 打开各个界面文件（等价于在 Project 里双击 UXML）。
    ///
    /// 为什么要这个菜单：界面文件分散在 Screens / Panels / Components 下，
    /// 每次翻目录找文件很烦；这里集中成一组入口，改版式只改 UXML/USS，不动代码。
    /// </summary>
    public static class UIEditingMenu
    {
        const string Root = "Assets/_Project/UI/";

        [MenuItem("Tools/UI/在 UI Builder 打开/主界面", priority = 100)]
        public static void OpenMainScreen() => Open(Root + "Screens/MainScreen.uxml");

        [MenuItem("Tools/UI/在 UI Builder 打开/Boss 战界面", priority = 101)]
        public static void OpenBattleScreen() => Open(Root + "Screens/BattleScreen.uxml");

        [MenuItem("Tools/UI/在 UI Builder 打开/通用面板", priority = 102)]
        public static void OpenUpgradePanel() => Open(Root + "Panels/UpgradePanel.uxml");

        [MenuItem("Tools/UI/在 UI Builder 打开/升级卡片（列表行）", priority = 103)]
        public static void OpenUpgradeRow() => Open(Root + "Components/UpgradeRow.uxml");

        [MenuItem("Tools/UI/在 UI Builder 打开/弹窗", priority = 104)]
        public static void OpenDialog() => Open(Root + "Components/DialogPanel.uxml");

        [MenuItem("Tools/UI/在 UI Builder 打开/飞升台", priority = 105)]
        public static void OpenAscension() => Open(Root + "Panels/AscensionPanel.uxml");

        [MenuItem("Tools/UI/在 UI Builder 打开/占位面板", priority = 106)]
        public static void OpenPlaceholder() => Open(Root + "Panels/PlaceholderPanel.uxml");

        [MenuItem("Tools/UI/在 UI Builder 打开/页签面板（任务/图鉴）", priority = 107)]
        public static void OpenTabbedPanel() => Open(Root + "Panels/TabbedPanel.uxml");

        [MenuItem("Tools/UI/打开设计系统样式表 (USS)", priority = 120)]
        public static void OpenStyleSheet() => Open(Root + "Styles/DesignSystem.uss");

        static void Open(string path)
        {
            var asset = AssetDatabase.LoadMainAssetAtPath(path);
            if (asset == null)
            {
                Debug.LogError($"[UI] 找不到界面文件：{path}");
                return;
            }

            AssetDatabase.OpenAsset(asset);
        }
    }
}
