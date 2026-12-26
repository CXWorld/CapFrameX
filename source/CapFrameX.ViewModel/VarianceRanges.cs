using CapFrameX.Contracts.Localization;

namespace CapFrameX.ViewModel
{
    /// <summary>
    /// Names of the five groups of <c>IStatisticProvider.GetVariancePercentages</c>.
    /// </summary>
    internal static class VarianceRanges
    {
        public static string[] Names =>
        [
            CxLang.Format("VarianceRange_Below0", 2),
            CxLang.Format("VarianceRange_Between01", 2, 4),
            CxLang.Format("VarianceRange_Between01", 4, 8),
            CxLang.Format("VarianceRange_Between01", 8, 12),
            CxLang.Format("VarianceRange_Above0", 12)
        ];
    }
}
