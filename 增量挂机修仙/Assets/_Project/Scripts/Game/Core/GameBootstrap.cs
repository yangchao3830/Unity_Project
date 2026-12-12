using System;
using Game.Data;
using Game.Framework.Save;
using UnityEngine;
using FwTime = Game.Framework.Time;

namespace Game.Core
{
    /// <summary>
    /// 场景入口：加载配置 → 读档 → 补离线收益 → 每帧驱动 Tick → 定时自动存档。
    ///
    /// 这里只做"接线"，所有规则都在 GameSession 里（可以在单测里直接验证）。
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class GameBootstrap : MonoBehaviour
    {
        [Header("配置")]
        [Tooltip("配置清单资产：Assets/_Project/Data/Json/ConfigManifest.asset")]
        [SerializeField] ConfigManifest manifest;

        [Header("存档")]
        [SerializeField] string saveKey = "xiuxian_save";
        [Tooltip("自动存档间隔（秒）。移动端建议 30 秒以上，别太频繁。")]
        [SerializeField] float autoSaveIntervalSeconds = 30f;

        /// <summary>存档结构版本，改存档字段时 +1 并补迁移函数。</summary>
        const int SaveVersion = 1;

        public GameSession Session { get; private set; }
        public GameConfigs Configs { get; private set; }

        /// <summary>本次启动的离线结算结果（UI 弹窗用）。</summary>
        public FwTime.OfflineResult LastOfflineResult { get; private set; }

        public bool IsReady => Session != null;

        SaveManager<GameSaveData> _saveManager;
        FwTime.ITimeSource _timeSource;
        float _autoSaveTimer;
        float _refreshTimer;

        void Awake()
        {
            if (manifest == null)
            {
                Debug.LogError("[Boot] 没有指定 ConfigManifest，请把 Assets/_Project/Data/Json/ConfigManifest.asset 拖到 GameBootstrap 上");
                enabled = false;
                return;
            }

            _timeSource = new FwTime.SystemTimeSource();
            Configs = GameConfigs.Load(manifest);

            _saveManager = new SaveManager<GameSaveData>(
                new PlayerPrefsSaveStorage(),
                saveKey,
                SaveVersion,
                () => new GameSaveData());

            GameSaveData save = null;
            if (_saveManager.HasSave)
            {
                if (!_saveManager.TryLoad(out save, out string error))
                {
                    // 存档坏了不要卡死启动：记录后按新档继续，后续可以接「存档损坏」引导界面
                    Debug.LogError($"[Boot] 读档失败，按新档启动：{error}");
                    save = null;
                }
            }

            bool isNewGame = !_saveManager.HasSave || save == null;
            Session = GameSession.Create(Configs, save);

            // 首次进入游戏发一套凡品起步资源；读档不重复发放，飞升由 GameSession.Ascend 负责再发。
            if (isNewGame) Session.GrantStarterKit();

            // 恢复秘境挑战次数（挑战次数按真实时间回复）
            Session.RefreshSecretAttempts();

            long lastSaved = _saveManager.LastSavedUnixSeconds;
            if (lastSaved > 0 && save != null)
            {
                LastOfflineResult = Session.ApplyOffline(lastSaved, _timeSource.UnixSeconds);
            }

            Debug.Log($"[Boot] 启动完成：{Session.Realms.DisplayName}，离线 {LastOfflineResult.EffectiveSeconds:F0} 秒，收益 {Session.Currencies.Get(CurrencyIds.Cultivation)}");
        }

        void Update()
        {
            if (Session == null) return;

            Session.Ticker.Update(UnityEngine.Time.unscaledDeltaTime);

            // 每 60 秒恢复一次秘境挑战次数，处理"长时间在线"的情况
            _refreshTimer += UnityEngine.Time.unscaledDeltaTime;
            if (_refreshTimer >= 60f)
            {
                _refreshTimer = 0f;
                Session.RefreshSecretAttempts();
            }

            _autoSaveTimer += UnityEngine.Time.unscaledDeltaTime;
            if (_autoSaveTimer >= autoSaveIntervalSeconds)
            {
                _autoSaveTimer = 0f;
                Save();
            }
        }

        /// <summary>立即存档（切后台、退出、手动保存都走这里）。</summary>
        public void Save()
        {
            if (Session == null || _saveManager == null) return;
            _saveManager.Save(Session.ExportSave(), _timeSource.UnixSeconds);
        }

        /// <summary>
        /// 清空存档并重载当前场景（设置面板的「清空存档」）。
        /// 只删主档与备份，然后重新加载场景让 GameSession 以默认档重建；
        /// 调用方必须先做二次确认，这里不做任何交互。
        /// </summary>
        public void WipeSaveAndRestart()
        {
            _saveManager?.Delete();

            UnityEngine.SceneManagement.Scene scene = UnityEngine.SceneManagement.SceneManager.GetActiveScene();
            int index = scene.buildIndex;
            if (index >= 0) UnityEngine.SceneManagement.SceneManager.LoadScene(index);
            else UnityEngine.SceneManagement.SceneManager.LoadScene(scene.name);
        }

        // WebGL/移动端切后台时浏览器会挂起页面，必须在 pause 时落盘
        void OnApplicationPause(bool pause)
        {
            if (pause) Save();
        }

        void OnApplicationQuit() => Save();
    }
}
