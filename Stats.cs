namespace RaceStream;

public static class Stats
{
    public static double Mean(IReadOnlyList<double> x) => x.Count == 0 ? 0 : x.Average();
    public static double Median(IReadOnlyList<double> x) => Percentile(x, 50);

    /// <summary>Перцентиль з лінійною інтерполяцією (як numpy.percentile за замовчуванням, так само як у ЛР3).</summary>
    public static double Percentile(IReadOnlyList<double> x, double p)
    {
        if (x.Count == 0) return 0;
        var s = x.OrderBy(v => v).ToArray();
        if (s.Length == 1) return s[0];
        double pos = p / 100.0 * (s.Length - 1);
        int lo = (int)Math.Floor(pos), hi = (int)Math.Ceiling(pos);
        return s[lo] + (s[hi] - s[lo]) * (pos - lo);
    }

    public static double StdDev(IReadOnlyList<double> x)
    {
        if (x.Count < 2) return 0;
        double m = x.Average();
        return Math.Sqrt(x.Sum(v => (v - m) * (v - m)) / (x.Count - 1));
    }
}

public sealed record Series(double[] Values, double Mean, double Median, double P99, double StdDev)
{
    public static Series From(double[] v) => new(v, Stats.Mean(v), Stats.Median(v), Stats.Percentile(v, 99), Stats.StdDev(v));
}

public sealed record LatStats(int Count, double Mean, double Median, double P99, double Max)
{
    public static LatStats From(IReadOnlyList<double> msValues) => msValues.Count == 0
        ? new LatStats(0, 0, 0, 0, 0)
        : new LatStats(msValues.Count, Stats.Mean(msValues), Stats.Median(msValues), Stats.Percentile(msValues, 99), msValues.Max());
}
