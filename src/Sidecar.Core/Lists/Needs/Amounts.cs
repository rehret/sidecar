namespace Sidecar.Core.Lists.Needs;

/// <summary>How the amounts several goals want of one item add up.</summary>
internal static class Amounts
{
    /// <summary>Consumed amounts add up; for a kept item, the largest is enough.</summary>
    public static int Combine(IEnumerable<int> amounts, bool consumed) => consumed ? SumCapped(amounts) : amounts.Max();

    /// <summary>Adds the amounts, capping the result at int.MaxValue instead of overflowing.</summary>
    public static int SumCapped(IEnumerable<int> amounts) => (int)Math.Min(int.MaxValue, amounts.Sum(n => (long)n));
}