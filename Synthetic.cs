namespace RaceStream;

/// <summary>Синтетичні дані тієї ж структури, що й БД ЛР2 (для запуску без PostgreSQL: --synthetic).</summary>
public static class Synthetic
{
    static double Gauss(Random r) => Math.Sqrt(-2 * Math.Log(1 - r.NextDouble())) * Math.Cos(2 * Math.PI * r.NextDouble());

    public static Dataset Create(int seed = 2026, int athletes = 50, int races = 20, int cps = 5)
    {
        var rnd = new Random(seed);
        string[] codes = { "UKR", "POL", "GER", "CZE", "NED", "ESP", "ITA", "FRA" };
        var cc = new Dictionary<int, string>();
        for (int i = 0; i < codes.Length; i++) cc[i + 1] = codes[i];
        var ath = new Dictionary<int, AthleteRow>();
        var strength = new double[athletes + 1];
        for (int a = 1; a <= athletes; a++)
        {
            ath[a] = new AthleteRow(a, $"Athlete {a:00}", (a - 1) % codes.Length + 1);
            strength[a] = Gauss(rnd) * 40;
        }
        double[] frac = { 0.18, 0.20, 0.22, 0.20, 0.20 };
        var rows = new List<ResultRow>();
        var season = new Dictionary<int, int>();
        for (int r = 1; r <= races; r++)
        {
            season[r] = 2023 + (r - 1) / (races / 4);
            var cum = new decimal[athletes + 1, cps];
            for (int a = 1; a <= athletes; a++)
            {
                double t = 0;
                for (int c = 0; c < cps; c++)
                {
                    double seg = 3100 * frac[c % frac.Length] + strength[a] * frac[c % frac.Length] + Gauss(rnd) * 6;
                    if (rnd.NextDouble() < 0.01) seg += 45;           // рідкісні аномальні відрізки
                    t += seg;
                    cum[a, c] = Math.Round((decimal)t, 2);
                }
            }
            for (int c = 0; c < cps; c++)
            {
                var order = Enumerable.Range(1, athletes).OrderBy(a => cum[a, c]).ThenBy(a => a).ToArray();
                for (int i = 0; i < order.Length; i++)
                    rows.Add(new ResultRow(order[i], r, c + 1, i + 1, cum[order[i], c]));
            }
        }
        return new Dataset
        {
            Results = rows.ToArray(), Athletes = ath, CountryCodes = cc, RaceSeason = season,
            Source = "синтетичні дані (--synthetic)", CpCount = cps, MaxAthlete = athletes
        };
    }
}
