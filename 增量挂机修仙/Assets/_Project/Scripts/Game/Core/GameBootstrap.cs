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
        float _dailyTimer;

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

            Session = GameSession.Create(Configs, save);

            // 跨天/跨周重置（进入游戏时先对齐日期与周键）
            Session.RefreshDaily(System.DateTime.UtcNow.ToString("yyyy-MM-dd"));
            Session.RefreshWeekly(CurrentWeekKey());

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

            // 每 60 秒对齐一次日期/周键，处理"跨零点/跨周仍在玩"的情况
            _dailyTimer += UnityEngine.Time.unscaledDeltaTime;
            if (_dailyTimer >= 60f)
            {
                _dailyTimer = 0f;
                Session.RefreshDaily(System.DateTime.UtcNow.ToString("yyyy-MM-dd"));
                Session.RefreshWeekly(CurrentWeekKey());
            }

            _autoSaveTimer += UnityEngine.Time.unscaledDeltaTime;
            if (_autoSaveTimer >= autoSaveIntervalSeconds)
            {
                _autoSaveTimer = 0f;
                Save();
            }
        }

        /// <summary>
        /// ISO 周键（如 2026-W49）：取本周周四所在年份，避免跨年周键与年初第 1 周重复。
        /// 周界与日常一致用 UTC（防改系统时间、跨设备一致），北京时间每周一 08:00 重置。
        /// </summary>
        static string CurrentWeekKey()
        {
            System.DateTime today = System.DateTime.UtcNow.Date;
            int sinceMonday = ((int)today.DayOfWeek + 6) % 7; // 周一=0
            System.DateTime thursday = today.AddDays(3 - sinceMonday);

            var calendar = System.Globalization.CultureInfo.InvariantCulture.Calendar;
            int week = calendar.GetWeekOfYear(thursday,
                System.Globalization.CalendarWeekRule.FirstFourDayWeek, System.DayOfWeek.Monday);

            return thursday.Year.ToString("0000") + "-W" + week.ToString("00");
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
