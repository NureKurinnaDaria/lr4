using System.Diagnostics;

namespace RaceStream;

public sealed class RaceRunResult
{
    public int RaceId { get; set; }
    public int Workers { get; set; }
    public int Readers { get; set; }
    public double Speed { get; set; }
    public int StartIntervalSec { get; set; }
    public int Events { get; set; }
    public int Athletes { get; set; }
    public double SimulatedSeconds { get; set; }
    public double WallSeconds { get; set; }
    public double PeakRatePerSimSecond { get; set; }
    public double PeakRatePerWallSecond { get; set; }
    public int DuplicatesInjected { get; set; }
    public long DuplicatesDropped { get; set; }
    public int Mismatches { get; set; }
    public int Compared { get; set; }
    public long LeaderAlerts { get; set; }
    public long PodiumAlerts { get; set; }
    public long BigJumpAlerts { get; set; }
    public LatStats QueueDelay { get; set; } = new(0, 0, 0, 0, 0);
    public LatStats Processing { get; set; } = new(0, 0, 0, 0, 0);
    public LatStats Total { get; set; } = new(0, 0, 0, 0, 0);
    public LatStats EndToEnd { get; set; } = new(0, 0, 0, 0, 0);
    public LatStats Read { get; set; } = new(0, 0, 0, 0, 0);
    public long Reads { get; set; }
    public List<string> FinalTop8 { get; set; } = new();
    public List<string> Timeline { get; set; } = new();
}

public sealed class LoadRunResult
{
    public int Workers { get; set; }
    public int Events { get; set; }
    public double[] ThroughputRuns { get; set; } = Array.Empty<double>();
    public double ThroughputMedian { get; set; }
    public double ElapsedMsMedian { get; set; }
    public LatStats Processing { get; set; } = new(0, 0, 0, 0, 0);
    public LatStats Total { get; set; } = new(0, 0, 0, 0, 0);
}

public static class Emulation
{
    public const double ReqProcessingP99Ms = 100;   // подія → оновлена таблиця лідерів (p99)
    public const double ReqReadP99Ms = 300;         // читання таблиці (p99) – обмеження з ЛР1
    public const double ReqMedianMs = 100;

    public static string Fmt(decimal t)
    {
        int m = (int)(t / 60); decimal s = t - m * 60;
        return $"{m}:{s:00.00}".Replace(',', '.');
    }
    static string Clock(double sec) => $"{(int)(sec / 3600):00}:{(int)(sec % 3600 / 60):00}:{(int)(sec % 60):00}";

    /// <summary>Емуляція гонки з роздільним стартом: спортсмени стартують з інтервалом, події КТ надходять у «прискореному» часі.</summary>
    public static async Task<RaceRunResult> RunRace(Dataset d, int raceId, double speed, int workers, int startIntervalSec,
        double dupProb, int readers, bool verbose)
    {
        var rows = d.Results.Where(r => r.RaceId == raceId).ToArray();
        if (rows.Length == 0) throw new InvalidOperationException($"У БД немає гонки {raceId}");
        int cps = d.CpCount;
        var rnd = new Random(raceId * 31 + 7);
        var athletes = rows.Select(r => r.AthleteId).Distinct().OrderBy(_ => rnd.Next()).ToArray();   // жеребкування стартових номерів
        var startOffset = new Dictionary<int, double>();
        for (int i = 0; i < athletes.Length; i++) startOffset[athletes[i]] = i * (double)startIntervalSec;

        var plan = rows.Select(r => (T: startOffset[r.AthleteId] + (double)r.ElapsedTime, R: r))
            .OrderBy(x => x.T).ThenBy(x => x.R.AthleteId).ToArray();
        double simSeconds = plan[^1].T;

        // піковий потік подій у «реальному» часі гонки (вікно 10 с)
        double peak = 0;
        for (int i = 0, j = 0; i < plan.Length; i++)
        {
            while (plan[i].T - plan[j].T > 10) j++;
            peak = Math.Max(peak, (i - j + 1) / 10.0);
        }

        var timeline = new List<string>();
        var sink = (Processed p) =>
        {
            var a = d.Athletes.GetValueOrDefault(p.E.AthleteId);
            string name = a?.FullName ?? $"#{p.E.AthleteId}";
            string code = a != null ? d.CountryCodes.GetValueOrDefault(a.CountryId, "") : "";
            string arrow = p.A.Delta > 0 ? $" ▲{p.A.Delta}" : p.A.Delta < 0 ? $" ▼{-p.A.Delta}" : "";
            string line = $"[{Clock(p.E.Clock)}] КТ{p.E.Cp} | {name} ({code}) | {Fmt(p.E.Elapsed)} | місце {p.A.Rank}{arrow} | +{p.A.Gap:0.00} с";
            if (p.E.Cp == cps && p.A.Rank <= 3) timeline.Add(line + "  ПОДІУМ");
            else if (p.A.Rank == 1 && p.E.Cp < cps) timeline.Add(line + "  лідер КТ");
            if (verbose) Console.WriteLine(line);
        };

        var pipe = new StreamPipeline(workers, 1024, cps, d.MaxAthlete, sink);
        pipe.Start();

        using var cts = new CancellationTokenSource();
        var readLat = new List<double>[Math.Max(readers, 0)];
        var readTasks = new List<Task>();
        for (int k = 0; k < readers; k++)
        {
            var mine = readLat[k] = new List<double>();
            readTasks.Add(Task.Run(async () =>
            {
                var r = new Random(k + 1);
                var top = new Standing[8];
                while (!cts.IsCancellationRequested)
                {
                    long t0 = Stopwatch.GetTimestamp();
                    if (pipe.Races.TryGetValue(raceId, out var lr))
                    {
                        var b = lr.Board(r.Next(1, cps + 1));
                        Array.Copy(b, top, Math.Min(8, b.Length));
                    }
                    mine.Add((Stopwatch.GetTimestamp() - t0) * 1000.0 / Stopwatch.Frequency);
                    await Task.Delay(5);
                }
            }));
        }

        var sw = Stopwatch.StartNew();
        long seq = 0; int injected = 0;
        var dupRnd = new Random(99);
        foreach (var (t, r) in plan)
        {
            double targetMs = t / speed * 1000.0;
            while (true)
            {
                double left = targetMs - sw.Elapsed.TotalMilliseconds;
                if (left <= 0) break;
                if (left > 2) await Task.Delay(1); else Thread.Yield();
            }
            var ev = new CheckpointEvent(seq++, r.RaceId, r.AthleteId, r.CheckpointNo, r.ElapsedTime, r.Rank, t, Stopwatch.GetTimestamp(), false);
            await pipe.PublishAsync(ev);
            if (dupProb > 0 && dupRnd.NextDouble() < dupProb)
            {
                injected++;
                await pipe.PublishAsync(ev with { IsDuplicate = true, EnqueueTs = Stopwatch.GetTimestamp() });
            }
        }
        await pipe.CompleteAsync();
        sw.Stop();
        cts.Cancel();
        await Task.WhenAll(readTasks);

        // перевірка коректності: підсумкові місця в кеші == місця з БД
        var lrFinal = pipe.Races[raceId];
        int mism = 0, cmp = 0;
        var finalRank = new Dictionary<(int, int), int>();
        for (int c = 1; c <= cps; c++) foreach (var s in lrFinal.Board(c)) finalRank[(c, s.AthleteId)] = s.Rank;
        foreach (var r in rows) { cmp++; if (!finalRank.TryGetValue((r.CheckpointNo, r.AthleteId), out var fr) || fr != r.Rank) mism++; }

        var allRead = readLat.Where(x => x != null).SelectMany(x => x).ToList();
        var top8 = lrFinal.Board(cps).Take(8).Select(s =>
        {
            var a = d.Athletes.GetValueOrDefault(s.AthleteId);
            return $"{s.Rank}. {a?.FullName ?? "#" + s.AthleteId} ({(a != null ? d.CountryCodes.GetValueOrDefault(a.CountryId, "") : "")}) {Fmt(s.Elapsed)} (+{s.Gap:0.00} с)";
        }).ToList();

        return new RaceRunResult
        {
            RaceId = raceId, Workers = workers, Readers = readers, Speed = speed, StartIntervalSec = startIntervalSec,
            Events = rows.Length, Athletes = athletes.Length, SimulatedSeconds = simSeconds, WallSeconds = sw.Elapsed.TotalSeconds,
            PeakRatePerSimSecond = peak, PeakRatePerWallSecond = peak * speed,
            DuplicatesInjected = injected, DuplicatesDropped = lrFinal.Duplicates, Mismatches = mism, Compared = cmp,
            LeaderAlerts = pipe.LeaderAlerts, PodiumAlerts = pipe.PodiumAlerts, BigJumpAlerts = pipe.BigJumpAlerts,
            QueueDelay = pipe.QueueDelay(), Processing = pipe.ProcessingTime(), Total = pipe.TotalLatency(), EndToEnd = pipe.EndToEnd(),
            Read = LatStats.From(allRead), Reads = allRead.Count, FinalTop8 = top8, Timeline = timeline
        };
    }

    /// <summary>Підготовка масиву подій для навантажувального тесту: k копій набору, випадковий порядок надходження.</summary>
    public static CheckpointEvent[] BuildBurst(Dataset d, int k)
    {
        int stride = d.Results.Max(r => r.RaceId) + 1;
        var list = new CheckpointEvent[d.Results.Length * k];
        int n = 0;
        for (int c = 0; c < k; c++)
            foreach (var r in d.Results)
                list[n] = new CheckpointEvent(n++, r.RaceId + c * stride, r.AthleteId, r.CheckpointNo, r.ElapsedTime, r.Rank, 0, 0, false);
        var rnd = new Random(1);
        for (int i = list.Length - 1; i > 0; i--) { int j = rnd.Next(i + 1); (list[i], list[j]) = (list[j], list[i]); }
        return list;
    }

    /// <summary>Пропускна здатність конвеєра: усі події подаються без пауз (burst), вимірюється подій/с для різної кількості обробників.</summary>
    public static async Task<LoadRunResult> RunLoad(Dataset d, CheckpointEvent[] events, int workers, int reps)
    {
        var thr = new List<double>(); var ela = new List<double>();
        LatStats proc = new(0, 0, 0, 0, 0), tot = new(0, 0, 0, 0, 0);
        for (int rep = 0; rep < reps + 1; rep++)       // перший запуск – прогрів
        {
            GC.Collect();
            var pipe = new StreamPipeline(workers, 4096, d.CpCount, d.MaxAthlete);
            pipe.Start();
            var sw = Stopwatch.StartNew();
            foreach (var e in events) await pipe.PublishAsync(e with { EnqueueTs = Stopwatch.GetTimestamp() });
            await pipe.CompleteAsync();
            sw.Stop();
            if (rep == 0) continue;
            thr.Add(events.Length / sw.Elapsed.TotalSeconds); ela.Add(sw.Elapsed.TotalMilliseconds);
            proc = pipe.ProcessingTime(); tot = pipe.TotalLatency();
        }
        return new LoadRunResult
        {
            Workers = workers, Events = events.Length, ThroughputRuns = thr.ToArray(),
            ThroughputMedian = Stats.Median(thr), ElapsedMsMedian = Stats.Median(ela), Processing = proc, Total = tot
        };
    }
}
