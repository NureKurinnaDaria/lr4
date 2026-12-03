using System.Collections.Concurrent;
using System.Diagnostics;
using System.Threading.Channels;

namespace RaceStream;

/// <summary>
/// Конвеєр потокової обробки: датчики → [N партиційованих bounded-черг] → N обробників (оновлення кешу LiveRace) →
/// [вихідна черга] → публікатор (сповіщення, лічильники). Партиція визначається ключем (гонка, спортсмен), як у Event Hubs,
/// тому події одного спортсмена обробляються строго по порядку. Обмежена ємність черг дає зворотний тиск (backpressure).
/// </summary>
public sealed class StreamPipeline
{
    readonly Channel<CheckpointEvent>[] _in;
    readonly Channel<Processed> _out;
    Task[] _workers = Array.Empty<Task>();
    Task _publisher = Task.CompletedTask;
    public readonly ConcurrentDictionary<int, LiveRace> Races = new();
    readonly List<long>[] _queue, _proc, _total;
    readonly List<long> _e2e = new();
    readonly int _cps, _maxA, _n;
    readonly Action<Processed>? _sink;
    public long LeaderAlerts, PodiumAlerts, BigJumpAlerts, ProcessedCount;

    public StreamPipeline(int workers, int capacity, int cps, int maxAthlete, Action<Processed>? sink = null)
    {
        _n = Math.Max(1, workers); _cps = cps; _maxA = maxAthlete; _sink = sink;
        _in = Enumerable.Range(0, _n).Select(_ => Channel.CreateBounded<CheckpointEvent>(
            new BoundedChannelOptions(capacity) { FullMode = BoundedChannelFullMode.Wait, SingleReader = true, SingleWriter = true })).ToArray();
        _out = Channel.CreateUnbounded<Processed>(new UnboundedChannelOptions { SingleReader = true });
        _queue = Enumerable.Range(0, _n).Select(_ => new List<long>()).ToArray();
        _proc = Enumerable.Range(0, _n).Select(_ => new List<long>()).ToArray();
        _total = Enumerable.Range(0, _n).Select(_ => new List<long>()).ToArray();
    }

    public int Workers => _n;

    public void Start()
    {
        _workers = Enumerable.Range(0, _n).Select(w => Task.Run(() => Worker(w))).ToArray();
        _publisher = Task.Run(Publisher);
    }

    public int Partition(in CheckpointEvent e) => (int)(unchecked((uint)(e.RaceId * 73856093 ^ e.AthleteId * 19349663)) % (uint)_n);

    // Єдиний виробник на партицію (SingleWriter) – викликати з одного потоку/задачі
    public ValueTask PublishAsync(in CheckpointEvent e) => _in[Partition(e)].Writer.WriteAsync(e);

    async Task Worker(int w)
    {
        await foreach (var e in _in[w].Reader.ReadAllAsync())
        {
            long t0 = Stopwatch.GetTimestamp();
            var race = Races.GetOrAdd(e.RaceId, id => new LiveRace(id, _cps, _maxA));
            var ap = race.Apply(e);
            long t1 = Stopwatch.GetTimestamp();
            if (ap.Duplicate) continue;
            _queue[w].Add(t0 - e.EnqueueTs); _proc[w].Add(t1 - t0); _total[w].Add(t1 - e.EnqueueTs);
            await _out.Writer.WriteAsync(new Processed(e, ap, t1));
        }
    }

    async Task Publisher()
    {
        await foreach (var p in _out.Reader.ReadAllAsync())
        {
            _e2e.Add(Stopwatch.GetTimestamp() - p.E.EnqueueTs);
            ProcessedCount++;
            if (p.A.Rank == 1) LeaderAlerts++;
            if (p.E.Cp == _cps && p.A.Rank <= 3) PodiumAlerts++;
            if (p.A.Delta >= 5) BigJumpAlerts++;
            _sink?.Invoke(p);
        }
    }

    public async Task CompleteAsync()
    {
        foreach (var c in _in) c.Writer.Complete();
        await Task.WhenAll(_workers);
        _out.Writer.Complete();
        await _publisher;
    }

    static double Ms(long ticks) => ticks * 1000.0 / Stopwatch.Frequency;
    static List<double> ToMs(IEnumerable<List<long>> src) => src.SelectMany(x => x).Select(Ms).ToList();

    public LatStats QueueDelay() => LatStats.From(ToMs(_queue));
    public LatStats ProcessingTime() => LatStats.From(ToMs(_proc));
    public LatStats TotalLatency() => LatStats.From(ToMs(_total));
    public LatStats EndToEnd() => LatStats.From(_e2e.Select(Ms).ToList());
}
