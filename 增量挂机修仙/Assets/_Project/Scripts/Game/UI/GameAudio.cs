using UnityEngine;

namespace Game.UI
{
    /// <summary>
    /// 主界面音频：BGM 循环 + UI 音效（按钮点击 / 境界突破）+ 战斗音效（攻击 / 怪物受击 / 玩家受伤 / 打坐获取）。
    /// 挂在 GameRoot（MainScreenController 同对象）上，音频引用在 Inspector 配置；
    /// 运行时通过静态方法触发，音频未配置时静默跳过。
    /// </summary>
    [RequireComponent(typeof(AudioSource))]
    public sealed class GameAudio : MonoBehaviour
    {
        public static GameAudio Instance { get; private set; }

        // 设置页的两个开关独立于 AudioSource 存在，音频实例尚未创建时也能先记住状态。
        static bool _bgmEnabled = true;
        static bool _sfxEnabled = true;

        public static bool BgmEnabled => _bgmEnabled;
        public static bool SfxEnabled => _sfxEnabled;

        [Header("音频引用")]
        [SerializeField] AudioClip bgmClip;
        [SerializeField] AudioClip clickClip;
        [SerializeField] AudioClip breakthroughClip;
        [SerializeField] AudioClip attackClip;
        [SerializeField] AudioClip monsterHurtClip;
        [SerializeField] AudioClip playerHurtClip;
        [SerializeField] AudioClip tapGainClip;

        [Header("音量")]
        [SerializeField, Range(0f, 1f)] float bgmVolume = 0.5f;
        [SerializeField, Range(0f, 1f)] float clickVolume = 0.8f;
        [SerializeField, Range(0f, 1f)] float breakthroughVolume = 0.9f;
        [SerializeField, Range(0f, 1f)] float attackVolume = 0.7f;
        [SerializeField, Range(0f, 1f)] float monsterHurtVolume = 0.6f;
        [SerializeField, Range(0f, 1f)] float playerHurtVolume = 0.9f;
        [SerializeField, Range(0f, 1f)] float tapGainVolume = 0.7f;

        AudioSource _bgm;
        AudioSource _sfx;

        void Awake()
        {
            Instance = this;

            // RequireComponent 生成的那路放 BGM（循环、2D 全局），另一路放一次性音效
            _bgm = GetComponent<AudioSource>();
            _bgm.playOnAwake = false;
            _bgm.loop = true;
            _bgm.spatialBlend = 0f;
            _bgm.volume = bgmVolume;
            _bgm.clip = bgmClip;

            _sfx = gameObject.AddComponent<AudioSource>();
            _sfx.playOnAwake = false;
            _sfx.spatialBlend = 0f;

            ApplyAudioSettings();
        }

        void OnDestroy()
        {
            if (Instance == this) Instance = null;
        }

        /// <summary>背景音乐开关：关闭只静音循环 BGM，音效照常播放。</summary>
        public static void SetBgmEnabled(bool on)
        {
            _bgmEnabled = on;
            Instance?.ApplyAudioSettings();
        }

        /// <summary>音效开关：关闭只静音一次性音效，背景音乐照常播放。</summary>
        public static void SetSfxEnabled(bool on)
        {
            _sfxEnabled = on;
            Instance?.ApplyAudioSettings();
        }

        void ApplyAudioSettings()
        {
            if (_bgm != null)
            {
                _bgm.mute = !_bgmEnabled;
                if (_bgmEnabled && !_bgm.isPlaying && _bgm.clip != null) _bgm.Play();
            }
            if (_sfx != null) _sfx.mute = !_sfxEnabled;
        }

        public void PlayClick(float volumeScale = 1f)
        {
            if (_sfxEnabled && clickClip != null) _sfx.PlayOneShot(clickClip, clickVolume * volumeScale);
        }

        public void PlayBreakthrough()
        {
            if (_sfxEnabled && breakthroughClip != null) _sfx.PlayOneShot(breakthroughClip, breakthroughVolume);
        }

        public void PlayAttack()
        {
            if (_sfxEnabled && attackClip != null) _sfx.PlayOneShot(attackClip, attackVolume);
        }

        public void PlayMonsterHurt()
        {
            if (_sfxEnabled && monsterHurtClip != null) _sfx.PlayOneShot(monsterHurtClip, monsterHurtVolume);
        }

        public void PlayPlayerHurt()
        {
            if (_sfxEnabled && playerHurtClip != null) _sfx.PlayOneShot(playerHurtClip, playerHurtVolume);
        }

        public void PlayTapGain(float volumeScale = 1f)
        {
            if (_sfxEnabled && tapGainClip != null) _sfx.PlayOneShot(tapGainClip, tapGainVolume * volumeScale);
        }

        /// <summary>静态便捷入口：无实例（如编辑期）时静默跳过。</summary>
        public static void Click(float volumeScale = 1f) => Instance?.PlayClick(volumeScale);

        public static void Breakthrough() => Instance?.PlayBreakthrough();

        public static void Attack() => Instance?.PlayAttack();

        public static void MonsterHurt() => Instance?.PlayMonsterHurt();

        public static void PlayerHurt() => Instance?.PlayPlayerHurt();

        public static void TapGain(float volumeScale = 1f) => Instance?.PlayTapGain(volumeScale);
    }
}
