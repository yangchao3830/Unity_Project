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

        [Header("音效表（优先使用；缺项时回退到下方单项引用）")]
        [SerializeField] SfxCatalog catalog;

        [Header("音频引用")]
        [SerializeField] AudioClip bgmClip;
        [SerializeField] AudioClip battleBgmClip;
        [SerializeField] AudioClip clickClip;
        [SerializeField] AudioClip breakthroughClip;
        [SerializeField] AudioClip attackClip;
        [SerializeField] AudioClip monsterHurtClip;
        [SerializeField] AudioClip playerHurtClip;
        [SerializeField] AudioClip tapGainClip;

        [Header("音量")]
        [SerializeField, Range(0f, 1f)] float bgmVolume = 0.5f;
        [SerializeField, Range(0f, 1f)] float battleBgmVolume = 0.45f;
        [SerializeField, Range(0f, 1f)] float clickVolume = 0.8f;
        [SerializeField, Range(0f, 1f)] float breakthroughVolume = 0.9f;
        [SerializeField, Range(0f, 1f)] float attackVolume = 0.7f;
        [SerializeField, Range(0f, 1f)] float monsterHurtVolume = 0.6f;
        [SerializeField, Range(0f, 1f)] float playerHurtVolume = 0.9f;
        [SerializeField, Range(0f, 1f)] float tapGainVolume = 0.7f;

        AudioSource _bgm;
        AudioSource _sfx;
        AudioSource _sfxBusiness;

        // 当前 BGM（洞府 / 秘境镇妖塔）与其音量：切歌只换 clip，开关仍然只控制 mute。
        AudioClip _currentBgmClip;
        float _currentBgmVolume;

        void Awake()
        {
            Instance = this;

            // RequireComponent 生成的那路放 BGM（循环、2D 全局），另一路放一次性音效
            _bgm = GetComponent<AudioSource>();
            _bgm.playOnAwake = false;
            _bgm.loop = true;
            _bgm.spatialBlend = 0f;
            _currentBgmClip = bgmClip;
            _currentBgmVolume = bgmVolume;
            _bgm.volume = _currentBgmVolume;
            _bgm.clip = _currentBgmClip;

            _sfx = gameObject.AddComponent<AudioSource>();
            _sfx.playOnAwake = false;
            _sfx.spatialBlend = 0f;

            // 结果反馈音单开一路：起播时掐掉同一次点击刚起的点击音，
            // 否则「哒 + 近 1 秒长尾」会叠成一片（功法升级按钮就是这种叠法）。
            _sfxBusiness = gameObject.AddComponent<AudioSource>();
            _sfxBusiness.playOnAwake = false;
            _sfxBusiness.spatialBlend = 0f;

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
                _bgm.volume = _currentBgmVolume;
                if (_bgmEnabled && !_bgm.isPlaying && _bgm.clip != null) _bgm.Play();
            }
            if (_sfx != null) _sfx.mute = !_sfxEnabled;
            if (_sfxBusiness != null) _sfxBusiness.mute = !_sfxEnabled;
        }

        /// <summary>进入秘境 / 镇妖塔战斗时切战斗 BGM；未配置则保持当前曲目。</summary>
        public void PlayBattleBgm() => SetBgm(battleBgmClip, battleBgmVolume);

        /// <summary>战斗结束回到洞府时切回主 BGM。</summary>
        public void PlayMainBgm() => SetBgm(bgmClip, bgmVolume);

        void SetBgm(AudioClip clip, float volume)
        {
            if (clip == null || _bgm == null) return;

            bool sameClip = _currentBgmClip == clip;
            _currentBgmClip = clip;
            _currentBgmVolume = volume;
            _bgm.volume = volume;
            if (sameClip && _bgm.isPlaying) return;

            _bgm.clip = clip;
            if (_bgmEnabled) _bgm.Play();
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

        /// <summary>
        /// 统一音效入口：优先查 SfxCatalog，缺项时回退到上面的单项引用。
        /// 两者都没配就静默跳过，所以面板可以先接 ID、后补音频。
        /// </summary>
        public void Play(SfxId id, float volumeScale = 1f)
        {
            if (!_sfxEnabled || id == SfxId.None) return;

            // 结果反馈音与点击音同一帧起播时，点击音只播了零点几毫秒，收掉听不出来；
            // 留着则会和反馈音的长尾叠在一起变糊。
            bool business = IsBusinessSfx(id);
            if (business) _sfx.Stop();

            if (catalog != null && catalog.TryGet(id, out AudioClip clip, out float volume))
            {
                (business ? _sfxBusiness : _sfx).PlayOneShot(clip, volume * volumeScale);
                return;
            }

            switch (id)
            {
                case SfxId.UiClick: PlayClick(volumeScale); break;
                case SfxId.TapGain: PlayTapGain(volumeScale); break;
                case SfxId.Breakthrough: PlayBreakthrough(); break;
                case SfxId.Attack: PlayAttack(); break;
                case SfxId.MonsterHurt: PlayMonsterHurt(); break;
                case SfxId.PlayerHurt: PlayPlayerHurt(); break;
            }
        }

        /// <summary>
        /// 结果反馈音：一次操作的结果（升级成功 / 突破 / 购买 / 领取失败等）。
        /// 这类音自带完整听感，不需要再叠一层点击底噪。
        /// </summary>
        static bool IsBusinessSfx(SfxId id)
        {
            switch (id)
            {
                case SfxId.Breakthrough:
                case SfxId.BreakthroughSmall:
                case SfxId.BreakthroughFail:
                case SfxId.Upgrade:
                case SfxId.CodexUnlock:
                case SfxId.BattleVictory:
                case SfxId.BattleDefeat:
                case SfxId.Buy:
                case SfxId.Sell:
                case SfxId.Refresh:
                case SfxId.GachaCommon:
                case SfxId.GachaRare:
                case SfxId.ArtifactEquip:
                case SfxId.FuseSuccess:
                case SfxId.FuseFail:
                case SfxId.PillUse:
                case SfxId.QuestClaim:
                case SfxId.ActionFail:
                    return true;
                default:
                    return false;
            }
        }

        /// <summary>静态便捷入口：无实例（如编辑期）时静默跳过。</summary>
        public static void Click(float volumeScale = 1f) => Instance?.PlayClick(volumeScale);

        public static void Breakthrough() => Instance?.PlayBreakthrough();

        public static void Attack() => Instance?.PlayAttack();

        public static void MonsterHurt() => Instance?.PlayMonsterHurt();

        public static void PlayerHurt() => Instance?.PlayPlayerHurt();

        public static void TapGain(float volumeScale = 1f) => Instance?.PlayTapGain(volumeScale);

        /// <summary>统一音效入口的静态版：无实例（编辑期 / 场景未加载）时静默跳过。</summary>
        public static void PlaySfx(SfxId id, float volumeScale = 1f) => Instance?.Play(id, volumeScale);

        public static void BattleBgm() => Instance?.PlayBattleBgm();

        public static void MainBgm() => Instance?.PlayMainBgm();
    }
}
