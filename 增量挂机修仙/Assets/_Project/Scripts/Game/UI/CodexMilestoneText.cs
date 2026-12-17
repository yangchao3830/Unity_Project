using Game.Core;
using Game.Framework.Numbers;

namespace Game.UI
{
    /// <summary>
    /// 修炼图鉴集齐通关弹窗的文案常量表：长句集中放这里，改文案不动业务代码。
    /// </summary>
    public static class CodexMilestoneText
    {
        public const string Title = "十方图鉴 · 全卷通阅";
        public const string PrimaryButton = "继续修行";

        // 占位符顺序：{0} 累计修为、{1} 累计灵石、{2} 飞升次数
        const string Body =
            "十卷修行图鉴尽数收录，天地玄机已被你翻遍。\n" +
            "从炼气第一缕吐纳，到今日飞升往复——多谢道友一路同行。\n\n" +
            "累计修为　{0}\n" +
            "累计灵石　{1}\n" +
            "累计飞升　{2} 次\n\n" +
            "此卷已终，前路仍长；愿下一段旅途，仍有星河可渡。";

        public static string BuildBody(CodexMilestoneReport report)
            => string.Format(
                Body,
                NumberFormatter.Format(report.TotalCultivation, 1),
                NumberFormatter.Format(report.SpiritStone, 0),
                report.AscensionCount);
    }
}
