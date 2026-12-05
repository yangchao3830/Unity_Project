namespace Game.Data
{
    /// <summary>Boss 类型。对应配置表里的 kind 列（填数字或枚举名都行）。</summary>
    public enum BossKind
    {
        /// <summary>未配置。</summary>
        None = 0,

        /// <summary>境界突破 Boss：打赢才进下一境界。</summary>
        Breakthrough = 1,

        /// <summary>秘境 Boss：给材料/临时加成。</summary>
        SecretRealm = 2,

        /// <summary>镇妖塔层主。</summary>
        Tower = 3
    }
}
