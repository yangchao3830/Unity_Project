using System;

namespace Game.Framework.Numbers
{
    /// <summary>
    /// BigNumber 的可序列化形式。
    /// JsonUtility 不支持自定义序列化，所以存档里把尾数和指数拆成两个字段存，
    /// 避免把 1e50 这样的数值塞进 double 丢精度（1e15 以上 double 已经存不下整数位）。
    /// </summary>
    [Serializable]
    public struct BigNumberSave
    {
        public double mantissa;
        public int exponent;

        public BigNumber ToBigNumber()
            => mantissa == 0.0 ? BigNumber.Zero : new BigNumber(mantissa, exponent);

        public static BigNumberSave From(BigNumber value)
            => new BigNumberSave { mantissa = value.Mantissa, exponent = value.Exponent };
    }
}
