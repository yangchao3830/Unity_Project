using UnityEngine;

namespace Game.UI
{
    /// <summary>
    /// 打坐粒子按大境界分档的唯一事实源（8 档：炼气→大乘）。
    /// 速率 = 每秒生成粒子数；寿命倍率把期望同屏数压在池预算（24）内，
    /// 因此提高境界改变的是“换手速度”而不是“同屏数量”。
    /// 星尘是纯装饰层，速率按 sparkleRatio 从金尘推导，不承载资源语义。
    /// </summary>
    [CreateAssetMenu(fileName = "MeditationMoteRealmTiers", menuName = "Game/Meditation Mote Realm Tiers")]
    public sealed class MeditationMoteRealmTiers : ScriptableObject
    {
        public const int TierCount = 8;

        [System.Serializable]
        public struct Tier
        {
            public string name;
            [Min(0f)] public float goldPerSecond;
            [Min(0f)] public float stonePerSecond;
            [Range(0.4f, 2.5f)] public float lifetimeScale;
        }

        // 交付定档：2026-12-10 用户确认的 8 档速率 + 把同屏压到 24 以内的寿命倍率
        static readonly Tier[] Defaults =
        {
            new Tier { name = "炼气", goldPerSecond = 1f, stonePerSecond = 1f, lifetimeScale = 1f },
            new Tier { name = "筑基", goldPerSecond = 1.5f, stonePerSecond = 1.2f, lifetimeScale = 1f },
            new Tier { name = "结丹", goldPerSecond = 2f, stonePerSecond = 1.5f, lifetimeScale = 1f },
            new Tier { name = "元婴", goldPerSecond = 2.5f, stonePerSecond = 1.7f, lifetimeScale = 0.97f },
            new Tier { name = "化神", goldPerSecond = 3.5f, stonePerSecond = 2f, lifetimeScale = 0.73f },
            new Tier { name = "炼虚", goldPerSecond = 4f, stonePerSecond = 2.5f, lifetimeScale = 0.62f },
            new Tier { name = "合体", goldPerSecond = 5f, stonePerSecond = 2.7f, lifetimeScale = 0.52f },
            new Tier { name = "大乘", goldPerSecond = 5.5f, stonePerSecond = 3f, lifetimeScale = 0.47f },
        };

        [Tooltip("星尘速率 = 金尘速率 × 该比例（装饰层，不绑定资源）")]
        [Range(0f, 1f)] public float sparkleRatio = 0.43f;

        [SerializeField] Tier[] tiers = new Tier[TierCount];

        /// <summary>按大境界序号（1 起）取档；越界夹紧，档案缺失/未初始化时用代码默认档。</summary>
        public Tier Get(int realmOrder)
        {
            int index = Mathf.Clamp(realmOrder, 1, TierCount) - 1;
            var src = tiers != null && tiers.Length == TierCount && tiers[0].goldPerSecond > 0f
                ? tiers : Defaults;
            return src[index];
        }

        /// <summary>把默认档写进可序列化数组（Editor 创建档案时调用）。</summary>
        public void ResetToDefaults()
        {
            tiers = new Tier[TierCount];
            System.Array.Copy(Defaults, tiers, TierCount);
            sparkleRatio = 0.43f;
        }
    }
}
