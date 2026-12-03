using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace RaceStream;

public sealed class Args
{
    readonly Dictionary<string, string> _kv = new();
    public string Cmd = "help";
    public Args(string[] a)
    {
        if (a.Length > 0 && !a[0].StartsWith("--")) Cmd = a[0];
        for (int i = 0; i < a.Length; i++)
            if (a[i].StartsWith("--"))
            {
                string k = a[i][2..];
                _kv[k] = i + 1 < a.Length && !a[i + 1].StartsWith("--") ? a[++i] : "true";
            }
    }
    public bool Flag(string k) => _kv.ContainsKey(k);
    public string Get(string k, string d) => _kv.TryGetValue(k, out var v) ? v : d;
    public int Int(string k, int d) => _kv.TryGetValue(k, out var v) ? int.Parse(v) : d;
    public double Dbl(string k, double d) => _kv.TryGetValue(k, out var v) ? double.Parse(v, System.Globalization.CultureInfo.InvariantCulture) : d;
    public int[] IntList(string k, int[] d) => _kv.TryGetValue(k, out var v) ? v.Split(',').Select(int.Parse).ToArray() : d;
}

/// <summary>Дублює вивід консолі у файл UTF-8 (параметр --tee файл.txt) – для вставки у звіт замість скриншота.</summary>
public sealed class TeeWriter : TextWriter
{
    readonly TextWriter _a; readonly StreamWriter _b;
    public TeeWriter(TextWriter a, string path)
    {
        _a = a; Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        _b = new StreamWriter(path, false, new System.Text.UTF8Encoding(true)) { AutoFlush = true };
    }
    public override System.Text.Encoding Encoding => _a.Encoding;
    public override void Write(char v) { _a.Write(v); _b.Write(v); }
    public override void Write(string? s) { _a.Write(s); _b.Write(s); }
    public override void WriteLine(string? s) { _a.WriteLine(s); _b.WriteLine(s); }
    public override void Flush() { _a.Flush(); _b.Flush(); }
}

public sealed class QueryBench { public string Id { get; set; } = ""; public string Title { get; set; } = ""; public int OutRows { get; set; } public Series Seq { get; set; } = null!; public Series Par { get; set; } = null!; }
public sealed class ModeBench { public string Name { get; set; } = ""; public Series Time { get; set; } = null!; }
public sealed class ScaleBench { public int K { get; set; } public long Rows { get; set; } public int Races { get; set; } public double BuildMs { get; set; } public int Runs { get; set; } public List<QueryBench> Queries { get; set; } = new(); public List<ModeBench> Modes { get; set; } = new(); }

public static class Program
{
    static readonly JsonSerializerOptions Json = new() { WriteIndented = true, PropertyNamingPolicy = JsonNamingPolicy.CamelCase };

    public static async Task<int> Main(string[] argv)
    {
        Console.OutputEncoding = System.Text.Encoding.UTF8;
        var a = new Args(argv);
        if (a.Flag("tee")) Console.SetOut(new TeeWriter(Console.Out, a.Get("tee", "console.txt")));
        if (a.Cmd == "help") { Help(); return 0; }
        var ds = DataSources.Load(a);
        int workers = a.Int("workers", Environment.ProcessorCount);
        string outFile = a.Get("out", "results.json");

        switch (a.Cmd)
        {
            case "info": Info(ds, workers, outFile); break;
            case "show": Show(ds, workers); break;
            case "verify": Verify(ds, workers); break;
            case "bench": Bench(ds, a, workers, outFile); break;
            case "race": await Race(ds, a, workers, outFile); break;
            case "load": await Load(ds, a, outFile); break;
            case "export": Export(ds, a); break;
#if !NOPG
            case "send": await AzureSender.Run(ds, a); break;
#endif
            case "all":
                Info(ds, workers, outFile); Verify(ds, workers); Bench(ds, a, workers, outFile);
                await Race(ds, a, workers, outFile); await Load(ds, a, outFile);
                break;
            default: Help(); return 1;
        }
        return 0;
    }

    static void Help() => Console.WriteLine(
@"RaceStream – аналітична обробка потоку даних (ЛР4, ХТСД)
Команди:  info | show | verify | bench | race | load | all | export | send
Azure:    export --k 100 --file results.csv   (CSV для Synapse)   send --speed 120 --race 7  (події в Event Hubs; EVENTHUB_CONN)
Параметри: --synthetic  (синтетичні дані замість PostgreSQL)   --conn ""Host=...""   --schema big10
           --workers N  --runs 10  --runs-big 5  --scales 1,100,1000
           --race 7  --speed 600  --interval 60  --dup 0.05  --readers 4  --verbose
           --loadk 100  --wlist 1,2,4,8,12  --out results.json");

    // ---------- export CSV для Azure Synapse ----------
    static void Export(Dataset ds, Args a)
    {
        int k = a.Int("k", 1); string file = a.Get("file", "results.csv");
        int stride = ds.Results.Max(r => r.RaceId) + 1;
        var inv = System.Globalization.CultureInfo.InvariantCulture;
        using var w = new StreamWriter(file, false, new System.Text.UTF8Encoding(false));
        w.WriteLine("AthleteId,FullName,Country,RaceId,Season,CheckpointNo,ElapsedTime,Rank");
        for (int c = 0; c < k; c++)
            foreach (var r in ds.Results)
            {
                var ath = ds.Athletes[r.AthleteId];
                w.WriteLine(string.Join(",", r.AthleteId, ath.FullName, ds.CountryCodes[ath.CountryId], r.RaceId + c * stride,
                    ds.RaceSeason.GetValueOrDefault(r.RaceId), r.CheckpointNo, r.ElapsedTime.ToString("F2", inv), r.Rank));
            }
        Console.WriteLine($"Записано {ds.Results.Length * (long)k} рядків у {Path.GetFullPath(file)} ({new FileInfo(file).Length / 1024} кБ)");
    }

    // ---------- results.json ----------
    static void Save(string file, string key, object value)
    {
        JsonObject root = new();
        if (File.Exists(file)) { try { root = JsonNode.Parse(File.ReadAllText(file))!.AsObject(); } catch { } }
        root[key] = JsonSerializer.SerializeToNode(value, Json);
        File.WriteAllText(file, root.ToJsonString(Json));
    }

    static object EnvInfo(int workers) => new
    {
        logicalCores = Environment.ProcessorCount, workers,
        os = RuntimeInformation.OSDescription, framework = RuntimeInformation.FrameworkDescription,
        machine = Environment.MachineName.Length > 0 ? "local" : "local"
    };

    // ---------- info ----------
    static void Info(Dataset ds, int workers, string outFile)
    {
        int races = ds.Results.Select(r => r.RaceId).Distinct().Count();
        int seasons = ds.RaceSeason.Values.Distinct().Count();
        Console.WriteLine($"Джерело: {ds.Source}");
        Console.WriteLine($"Results {ds.Results.Length} | Athletes {ds.Athletes.Count} | Races {races} | Checkpoints/гонку {ds.CpCount} | Сезонів {seasons}");
        Console.WriteLine($"Процесор: {Environment.ProcessorCount} логічних ядер; workers = {workers}; {RuntimeInformation.OSDescription}; {RuntimeInformation.FrameworkDescription}");
        Save(outFile, "env", EnvInfo(workers));
        Save(outFile, "dataset", new
        {
            source = ds.Source, results = ds.Results.Length, athletes = ds.Athletes.Count, races, seasons,
            checkpoints = ds.CpCount, loadMs = ds.LoadMs, countries = ds.CountryCodes.Count
        });
    }

    // ---------- show ----------
    static void Show(Dataset ds, int workers)
    {
        var store = Store.Build(ds, 1);
        foreach (var q in Queries.All)
        {
            var rows = q.Run(store, workers);
            Console.WriteLine($"\n=== {q.Id}: {q.Title} (рядків: {rows.Count}) ===");
            foreach (var l in rows.Take(12)) Console.WriteLine("  " + l);
            if (rows.Count > 12) Console.WriteLine("  ...");
        }
    }

    // ---------- verify ----------
    static void Verify(Dataset ds, int workers)
    {
        var store = Store.Build(ds, 1);
        bool all = true;
        var list = new List<object>();
        foreach (var q in Queries.All)
        {
            var s1 = q.Run(store, 1);
            var s2 = q.Run(store, 2);
            var sw = q.Run(store, workers);
            bool eq = s1.SequenceEqual(s2) && s1.SequenceEqual(sw);
            all &= eq;
            Console.WriteLine($"{q.Id}: рядків {s1.Count}; послідовно = паралельно(2) = паралельно({workers}): {(eq ? "збігається" : "НЕ ЗБІГАЄТЬСЯ")}; хеш {Queries.Hash(s1):x16}");
            list.Add(new { id = q.Id, rows = s1.Count, hash = Queries.Hash(s1).ToString("x16"), equal = eq });
        }
        Console.WriteLine(all ? "Усі реалізації дають однакові результати." : "УВАГА: знайдено розбіжності!");
        Save("results.json", "verify", new { queries = list, allEqual = all, workers });
    }

    // ---------- bench ----------
    static Series Measure(Action act, int warm, int runs)
    {
        for (int i = 0; i < warm; i++) act();
        GC.Collect(); GC.WaitForPendingFinalizers();
        var v = new double[runs];
        for (int i = 0; i < runs; i++) { var sw = Stopwatch.StartNew(); act(); v[i] = sw.Elapsed.TotalMilliseconds; }
        return Series.From(v);
    }

    static void Bench(Dataset ds, Args a, int workers, string outFile)
    {
        int runs = a.Int("runs", 10), runsBig = a.Int("runs-big", 5);
        var scales = a.IntList("scales", new[] { 1, 100, 1000 });
        var results = new List<ScaleBench>();
        foreach (int k in scales)
        {
            int r = k == 1 ? runs : runsBig;
            var sw = Stopwatch.StartNew();
            var store = Store.Build(ds, k);
            double build = sw.Elapsed.TotalMilliseconds;
            Console.WriteLine($"\n################ k = {k}: {store.Rows} записів, {store.Races.Length} партицій (підготовка {build:F1} мс), вимірювань: {r} ################");
            var sb = new ScaleBench { K = k, Rows = store.Rows, Races = store.Races.Length, BuildMs = build, Runs = r };
            foreach (var q in Queries.All)
            {
                int outRows = q.Run(store, 1).Count;
                var seq = Measure(() => q.Run(store, 1), 1, r);
                var par = Measure(() => q.Run(store, workers), 1, r);
                sb.Queries.Add(new QueryBench { Id = q.Id, Title = q.Title, OutRows = outRows, Seq = seq, Par = par });
                if (k == 1)
                {
                    Console.WriteLine($"\n{q.Id} {q.Title}");
                    Console.WriteLine("  Послідовно:        " + string.Join(" | ", seq.Values.Select(x => x.ToString("F3"))));
                    Console.WriteLine($"                     середнє {seq.Mean:F3} мс | медіана {seq.Median:F3} мс | p99 {seq.P99:F3} мс");
                    Console.WriteLine($"  Паралельно ({workers,2}):   " + string.Join(" | ", par.Values.Select(x => x.ToString("F3"))));
                    Console.WriteLine($"                     середнє {par.Mean:F3} мс | медіана {par.Median:F3} мс | p99 {par.P99:F3} мс");
                }
                else Console.WriteLine($"{q.Id}: послідовно {seq.Mean:F2} мс, паралельно {par.Mean:F2} мс (прискорення ×{seq.Mean / par.Mean:F2})");
            }
            var modes = new (string, Action)[]
            {
                ("Послідовно: запити один за одним, 1 потік", () => { foreach (var q in Queries.All) q.Run(store, 1); }),
                ("Запити паралельно: 6 запитів одночасно, у кожному 1 потік", () => Parallel.ForEach(Queries.All, new ParallelOptions { MaxDegreeOfParallelism = Queries.All.Length }, q => q.Run(store, 1))),
                ($"Дані паралельно: запити по черзі, у кожному {workers} потоків", () => { foreach (var q in Queries.All) q.Run(store, workers); }),
                ($"Комбіновано: 6 запитів одночасно, у кожному {workers} потоків", () => Parallel.ForEach(Queries.All, new ParallelOptions { MaxDegreeOfParallelism = Queries.All.Length }, q => q.Run(store, workers))),
            };
            Console.WriteLine($"\nРежими виконання всіх 6 запитів (k = {k}):");
            foreach (var (name, act) in modes)
            {
                var s = Measure(act, 1, r);
                sb.Modes.Add(new ModeBench { Name = name, Time = s });
                Console.WriteLine($"  {name,-66} середнє {s.Mean,9:F3} мс | медіана {s.Median,9:F3} мс | p99 {s.P99,9:F3} мс");
            }
            results.Add(sb);
        }
        Save(outFile, "bench", results);
        Console.WriteLine($"\nРезультати збережено у {Path.GetFullPath(outFile)}");
    }

    // ---------- race ----------
    static async Task Race(Dataset ds, Args a, int workers, string outFile)
    {
        int raceId = a.Int("race", 7);
        if (!ds.Results.Any(r => r.RaceId == raceId)) raceId = ds.Results.Min(r => r.RaceId);
        double speed = a.Dbl("speed", 600);
        int interval = a.Int("interval", 60), readers = a.Int("readers", 4);
        bool verbose = a.Flag("verbose");
        var runs = new List<RaceRunResult>();
        foreach (double dup in new[] { 0.0, a.Dbl("dup", 0.05) })
        {
            Console.WriteLine($"\n===== Емуляція гонки {raceId}: старт кожні {interval} с, прискорення ×{speed}, обробників {workers}, читачів {readers}, дублікатів {dup:P0} =====");
            var res = await Emulation.RunRace(ds, raceId, speed, workers, interval, dup, readers, verbose);
            runs.Add(res);
            Console.WriteLine($"Подій: {res.Events} (спортсменів {res.Athletes}); час гонки {res.SimulatedSeconds:F0} с → {res.WallSeconds:F1} с реального часу");
            Console.WriteLine($"Піковий потік: {res.PeakRatePerSimSecond:F2} под./с у часі гонки ({res.PeakRatePerWallSecond:F0} под./с у прискореному)");
            Console.WriteLine($"Затримка черги:   середнє {res.QueueDelay.Mean:F4} | медіана {res.QueueDelay.Median:F4} | p99 {res.QueueDelay.P99:F4} мс");
            Console.WriteLine($"Обробка події:    середнє {res.Processing.Mean:F4} | медіана {res.Processing.Median:F4} | p99 {res.Processing.P99:F4} мс");
            Console.WriteLine($"Подія → таблиця:  середнє {res.Total.Mean:F4} | медіана {res.Total.Median:F4} | p99 {res.Total.P99:F4} | max {res.Total.Max:F4} мс  (вимога p99 ≤ {Emulation.ReqProcessingP99Ms} мс)");
            Console.WriteLine($"Подія → публікація: середнє {res.EndToEnd.Mean:F4} | медіана {res.EndToEnd.Median:F4} | p99 {res.EndToEnd.P99:F4} мс");
            Console.WriteLine($"Читання таблиці ({res.Readers} читачів, {res.Reads} запитів): середнє {res.Read.Mean:F4} | медіана {res.Read.Median:F4} | p99 {res.Read.P99:F4} мс  (вимога p99 ≤ {Emulation.ReqReadP99Ms} мс)");
            Console.WriteLine($"Дублікатів подано {res.DuplicatesInjected}, відкинуто {res.DuplicatesDropped}; розбіжностей з місцями БД: {res.Mismatches} з {res.Compared}");
            Console.WriteLine($"Сповіщення: нових лідерів {res.LeaderAlerts}, подіумів {res.PodiumAlerts}, ривків ≥5 позицій {res.BigJumpAlerts}");
            Console.WriteLine("Підсумковий топ-8:"); foreach (var l in res.FinalTop8) Console.WriteLine("  " + l);
        }
        Save(outFile, "race", runs);
    }

    // ---------- load ----------
    static async Task Load(Dataset ds, Args a, string outFile)
    {
        int k = a.Int("loadk", 100), reps = a.Int("reps", 3);
        var wlist = a.IntList("wlist", new[] { 1, 2, 4, 8, 12 }.Concat(new[] { Environment.ProcessorCount }).Distinct().OrderBy(x => x).ToArray());
        var events = Emulation.BuildBurst(ds, k);
        Console.WriteLine($"\n===== Навантажувальний тест: {events.Length} подій ({k} копій набору, випадковий порядок), burst без пауз, {reps} вимірювань =====");
        var res = new List<LoadRunResult>();
        foreach (int w in wlist)
        {
            var r = await Emulation.RunLoad(ds, events, w, reps);
            res.Add(r);
            Console.WriteLine($"  обробників {w,2}: {r.ThroughputMedian,12:N0} подій/с (медіана), {r.ElapsedMsMedian,9:F1} мс на {r.Events} подій; обробка p99 {r.Processing.P99:F4} мс");
        }
        Save(outFile, "load", new { events = events.Length, k, results = res });
    }
}

public static class DataSources
{
    public static Dataset Load(Args a)
    {
#if NOPG
        return Synthetic.Create();
#else
        if (a.Flag("synthetic")) return Synthetic.Create();
        string conn = a.Get("conn", Environment.GetEnvironmentVariable("RACEDB_CONN") ?? PgSource.DefaultConn);
        return PgSource.Load(conn, a.Flag("schema") ? a.Get("schema", "") : null);
#endif
    }
}
