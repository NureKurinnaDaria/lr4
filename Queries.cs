using System.Globalization;

namespace RaceStream;

public sealed record QueryDef(string Id, string Title, string Description, Func<Store, int, List<string>> Run);

/// <summary>
/// Шість аналітичних запитів до потоку/історії результатів. Кожен запит має параметр dop (degree of parallelism):
/// dop = 1 – послідовне виконання, dop &gt; 1 – паралельна обробка партицій (гонок) через Parallel.For.
/// Результат детермінований, тому послідовна й паралельна версії порівнюються рядок за рядком.
/// </summary>
public static class Queries
{
    static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    public static readonly QueryDef[] All =
    {
        new("Q1", "Топ-8 кожної гонки на фініші", "сортування фінішної КТ кожної гонки за elapsed_time, перші 8 (потокова таблиця лідерів)", Q1),
        new("Q2", "Призові місця за країнами й сезонами", "агрегація золото/срібло/бронза та середній час призерів за групами «країна × сезон»", Q2),
        new("Q3", "Спліти: час на відрізках між КТ", "середній і найкращий час на кожному відрізку дистанції та автор найкращого спліту", Q3),
        new("Q4", "Динаміка позицій: ривок і провал", "найбільший ривок вгору та провал униз між КТ1 і фінішем у кожній гонці", Q4),
        new("Q5", "Форма спортсмена: ковзне вікно з 3 гонок", "ковзне середнє фінішного місця за 3 послідовні гонки (найкраще вікно та поточна форма)", Q5),
        new("Q6", "Аномалії сегментів (z-оцінка ≥ 2,5)", "відрізки, час на яких статистично відхиляється від поля (збій датчика, падіння, технічна проблема)", Q6),
    };

    // ---------- допоміжні засоби паралелізму ----------
    static void ParFor(int dop, int n, Action<int> body)
    {
        if (dop <= 1) { for (int i = 0; i < n; i++) body(i); return; }
        Parallel.For(0, n, new ParallelOptions { MaxDegreeOfParallelism = dop }, body);
    }

    // Локальна агрегація в кожному потоці + злиття в кінці (аналог Combiner з ЛР3)
    static void ParAgg<TL>(int dop, int n, Func<TL> init, Action<int, TL> body, Action<TL> merge)
    {
        if (dop <= 1)
        {
            var l = init();
            for (int i = 0; i < n; i++) body(i, l);
            merge(l);
            return;
        }
        var gate = new object();
        Parallel.For(0, n, new ParallelOptions { MaxDegreeOfParallelism = dop }, init,
            (i, _, l) => { body(i, l); return l; },
            l => { lock (gate) merge(l); });
    }

    static List<string> Flatten(string[]?[] parts) => parts.Where(p => p != null).SelectMany(p => p!).ToList();
    static string F2(decimal v) => v.ToString("F2", Inv);

    static decimal[,] SegTimes(RaceData r, int cps, int maxA, bool[] has)
    {
        var t = new decimal[maxA + 1, cps];
        for (int c = 0; c < cps; c++)
            foreach (var x in r.ByCp[c])
            {
                t[x.AthleteId, c] = x.ElapsedTime;
                if (c == cps - 1) has[x.AthleteId] = true;
            }
        return t;
    }

    // ---------- Q1 ----------
    static List<string> Q1(Store s, int dop)
    {
        var res = new string[s.Races.Length][];
        int fin = s.CpCount - 1;
        ParFor(dop, s.Races.Length, i =>
        {
            var r = s.Races[i];
            res[i] = r.ByCp[fin].OrderBy(x => x.ElapsedTime).ThenBy(x => x.AthleteId).Take(8)
                .Select((x, idx) => $"{r.RaceId}|{idx + 1}|{x.AthleteId}|{F2(x.ElapsedTime)}").ToArray();
        });
        return Flatten(res);
    }

    // ---------- Q2 ----------
    record struct Pod(int Gold, int Silver, int Bronze, decimal Sum);

    static List<string> Q2(Store s, int dop)
    {
        var total = new Dictionary<(int country, int season), Pod>();
        int fin = s.CpCount - 1;
        ParAgg(dop, s.Races.Length, () => new Dictionary<(int, int), Pod>(),
            (i, l) =>
            {
                var r = s.Races[i];
                foreach (var x in r.ByCp[fin])
                {
                    if (x.Rank > 3) continue;
                    var key = (s.CountryOf[x.AthleteId], r.Season);
                    l.TryGetValue(key, out var v);
                    l[key] = new Pod(v.Gold + (x.Rank == 1 ? 1 : 0), v.Silver + (x.Rank == 2 ? 1 : 0), v.Bronze + (x.Rank == 3 ? 1 : 0), v.Sum + x.ElapsedTime);
                }
            },
            l =>
            {
                foreach (var (k, v) in l)
                {
                    total.TryGetValue(k, out var t);
                    total[k] = new Pod(t.Gold + v.Gold, t.Silver + v.Silver, t.Bronze + v.Bronze, t.Sum + v.Sum);
                }
            });
        return total
            .Select(kv => (Code: s.CountryCode.GetValueOrDefault(kv.Key.country, kv.Key.country.ToString()), kv.Key.season, P: kv.Value))
            .OrderBy(x => x.season).ThenByDescending(x => x.P.Gold + x.P.Silver + x.P.Bronze).ThenBy(x => x.Code, StringComparer.Ordinal)
            .Select(x =>
            {
                int n = x.P.Gold + x.P.Silver + x.P.Bronze;
                return $"{x.Code}|{x.season}|{x.P.Gold}|{x.P.Silver}|{x.P.Bronze}|{n}|{F3(Math.Round(x.P.Sum / n, 3, MidpointRounding.AwayFromZero))}";
            }).ToList();
    }
    static string F3(decimal v) => v.ToString("F3", Inv);

    // ---------- Q3 ----------
    static List<string> Q3(Store s, int dop)
    {
        var res = new string[s.Races.Length][];
        int cps = s.CpCount, maxA = s.MaxAthlete;
        ParFor(dop, s.Races.Length, i =>
        {
            var r = s.Races[i];
            var has = new bool[maxA + 1];
            var t = SegTimes(r, cps, maxA, has);
            var lines = new string[cps];
            for (int j = 0; j < cps; j++)
            {
                decimal sum = 0, best = decimal.MaxValue; int bestA = 0, cnt = 0;
                for (int a = 1; a <= maxA; a++)
                {
                    if (!has[a]) continue;
                    decimal st = t[a, j] - (j > 0 ? t[a, j - 1] : 0m);
                    sum += st; cnt++;
                    if (st < best) { best = st; bestA = a; }
                }
                lines[j] = cnt == 0 ? $"{r.RaceId}|{j + 1}|-|-|-"
                    : $"{r.RaceId}|{j + 1}|{F2(Math.Round(sum / cnt, 2, MidpointRounding.AwayFromZero))}|{F2(best)}|{bestA}";
            }
            res[i] = lines;
        });
        return Flatten(res);
    }

    // ---------- Q4 ----------
    static List<string> Q4(Store s, int dop)
    {
        var res = new string[s.Races.Length][];
        int cps = s.CpCount, maxA = s.MaxAthlete;
        ParFor(dop, s.Races.Length, i =>
        {
            var r = s.Races[i];
            var r1 = new int[maxA + 1]; var rf = new int[maxA + 1];
            foreach (var x in r.ByCp[0]) r1[x.AthleteId] = x.Rank;
            foreach (var x in r.ByCp[cps - 1]) rf[x.AthleteId] = x.Rank;
            int best = int.MinValue, bestA = 0, worst = int.MaxValue, worstA = 0;
            for (int a = 1; a <= maxA; a++)
            {
                if (r1[a] == 0 || rf[a] == 0) continue;
                int d = r1[a] - rf[a];
                if (d > best) { best = d; bestA = a; }
                if (d < worst) { worst = d; worstA = a; }
            }
            if (bestA == 0) { res[i] = Array.Empty<string>(); return; }
            res[i] = new[]
            {
                $"{r.RaceId}|climb|{bestA}|{r1[bestA]}>{rf[bestA]}|{best}",
                $"{r.RaceId}|drop|{worstA}|{r1[worstA]}>{rf[worstA]}|{worst}"
            };
        });
        return Flatten(res);
    }

    // ---------- Q5 ----------
    static List<string> Q5(Store s, int dop)
    {
        int n = s.Races.Length, cps = s.CpCount, maxA = s.MaxAthlete;
        var rankOf = new short[n][];
        ParFor(dop, n, i =>
        {
            var arr = new short[maxA + 1];
            foreach (var x in s.Races[i].ByCp[cps - 1]) arr[x.AthleteId] = (short)x.Rank;
            rankOf[i] = arr;
        });
        var res = new string?[maxA + 1];
        ParFor(dop, maxA + 1, a =>
        {
            if (a == 0) return;
            var ranks = new List<int>(n); var ids = new List<int>(n);
            int bestSum = int.MaxValue, bestRace = 0;
            for (int i = 0; i < n; i++)
            {
                int rk = rankOf[i][a];
                if (rk == 0) continue;
                ranks.Add(rk); ids.Add(s.Races[i].RaceId);
                int c = ranks.Count;
                if (c >= 3)
                {
                    int sum = ranks[c - 1] + ranks[c - 2] + ranks[c - 3];
                    if (sum < bestSum) { bestSum = sum; bestRace = s.Races[i].RaceId; }
                }
            }
            if (ranks.Count < 3) return;
            int last = ranks[^1] + ranks[^2] + ranks[^3];
            res[a] = $"{a}|best3={F2(Math.Round(bestSum / 3m, 2, MidpointRounding.AwayFromZero))}@{bestRace}|last3={F2(Math.Round(last / 3m, 2, MidpointRounding.AwayFromZero))}|races={ranks.Count}";
        });
        return res.Where(x => x != null).Select(x => x!).ToList();
    }

    // ---------- Q6 ----------
    sealed class Q6Local
    {
        public Dictionary<int, int> BySeason = new();
        public List<(double Z, int Race, int Athlete, int Seg)> Top = new();
    }

    static List<string> Q6(Store s, int dop)
    {
        int cps = s.CpCount, maxA = s.MaxAthlete;
        var global = new Q6Local();
        ParAgg(dop, s.Races.Length, () => new Q6Local(),
            (i, l) =>
            {
                var r = s.Races[i];
                var has = new bool[maxA + 1];
                var t = SegTimes(r, cps, maxA, has);
                var st = new double[maxA + 1];
                for (int j = 0; j < cps; j++)
                {
                    int cnt = 0; double sum = 0;
                    for (int a = 1; a <= maxA; a++)
                    {
                        if (!has[a]) continue;
                        st[a] = (double)(t[a, j] - (j > 0 ? t[a, j - 1] : 0m));
                        sum += st[a]; cnt++;
                    }
                    if (cnt < 3) continue;
                    double mean = sum / cnt, v = 0;
                    for (int a = 1; a <= maxA; a++) if (has[a]) v += (st[a] - mean) * (st[a] - mean);
                    double sd = Math.Sqrt(v / cnt);
                    if (sd < 1e-9) continue;
                    for (int a = 1; a <= maxA; a++)
                    {
                        if (!has[a]) continue;
                        double z = (st[a] - mean) / sd;
                        if (Math.Abs(z) < 2.5) continue;
                        l.BySeason[r.Season] = l.BySeason.GetValueOrDefault(r.Season) + 1;
                        l.Top.Add((Math.Abs(z), r.RaceId, a, j + 1));
                    }
                }
            },
            l =>
            {
                foreach (var (k, v) in l.BySeason) global.BySeason[k] = global.BySeason.GetValueOrDefault(k) + v;
                global.Top.AddRange(l.Top);
            });
        var lines = global.BySeason.OrderBy(kv => kv.Key).Select(kv => $"SEASON|{kv.Key}|{kv.Value}").ToList();
        lines.AddRange(global.Top.OrderByDescending(x => x.Z).ThenBy(x => x.Race).ThenBy(x => x.Athlete).ThenBy(x => x.Seg).Take(10)
            .Select(x => $"TOP|{x.Z.ToString("F2", Inv)}|{x.Race}|{x.Athlete}|{x.Seg}"));
        return lines;
    }

    public static ulong Hash(List<string> lines)
    {
        ulong h = 14695981039346656037UL;
        foreach (var l in lines)
        {
            foreach (char c in l) { h ^= c; h *= 1099511628211UL; }
            h ^= '\n'; h *= 1099511628211UL;
        }
        return h;
    }
}
