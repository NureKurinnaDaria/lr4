namespace RaceStream;

/// <summary>
/// Кеш стану однієї гонки в пам'яті. Для кожної КТ підтримується впорядкований список (elapsed_time, athlete),
/// вставка нового результату – бінарний пошук O(log n). Після кожної події публікується незмінний знімок (snapshot):
/// читачі беруть його без блокувань (Volatile.Read), а запис серіалізується lock-ом лише в межах однієї КТ.
/// Оскільки місце визначається за часом події (event time), а не за порядком надходження, обробка стійка до
/// переставлення подій; повторна подія (дублікат при at-least-once доставці) ігнорується – обробка ідемпотентна.
/// </summary>
public sealed class LiveRace
{
    public readonly int RaceId;
    readonly int _cps;
    readonly object[] _gate;
    readonly List<(decimal E, int A)>[] _sorted;
    readonly HashSet<int>[] _seen;
    readonly Standing[][] _snap;
    readonly int[] _prevRank;
    long _duplicates;

    sealed class Cmp : IComparer<(decimal E, int A)>
    {
        public static readonly Cmp I = new();
        public int Compare((decimal E, int A) x, (decimal E, int A) y)
        {
            int c = x.E.CompareTo(y.E);
            return c != 0 ? c : x.A.CompareTo(y.A);
        }
    }

    public LiveRace(int raceId, int cps, int maxAthlete)
    {
        RaceId = raceId; _cps = cps;
        _gate = Enumerable.Range(0, cps).Select(_ => new object()).ToArray();
        _sorted = Enumerable.Range(0, cps).Select(_ => new List<(decimal, int)>(64)).ToArray();
        _seen = Enumerable.Range(0, cps).Select(_ => new HashSet<int>()).ToArray();
        _snap = Enumerable.Range(0, cps).Select(_ => Array.Empty<Standing>()).ToArray();
        _prevRank = new int[maxAthlete + 1];
    }

    public long Duplicates => Interlocked.Read(ref _duplicates);

    public Applied Apply(in CheckpointEvent e)
    {
        int c = e.Cp - 1;
        lock (_gate[c])
        {
            if (!_seen[c].Add(e.AthleteId))
            {
                Interlocked.Increment(ref _duplicates);
                return new Applied(true, 0, 0, 0, _sorted[c].Count);
            }
            var list = _sorted[c];
            var key = (e.Elapsed, e.AthleteId);
            int idx = list.BinarySearch(key, Cmp.I);
            if (idx < 0) idx = ~idx;
            list.Insert(idx, key);

            decimal leader = list[0].E;
            var arr = new Standing[list.Count];
            for (int i = 0; i < arr.Length; i++) arr[i] = new Standing(list[i].A, list[i].E, i + 1, list[i].E - leader);
            Volatile.Write(ref _snap[c], arr);

            // події одного спортсмена приходять у порядку КТ (партиціювання за ключем), тому _prevRank безпечний без lock
            int prev = _prevRank[e.AthleteId];
            _prevRank[e.AthleteId] = idx + 1;
            return new Applied(false, idx + 1, e.Elapsed - leader, prev == 0 ? 0 : prev - (idx + 1), list.Count);
        }
    }

    /// <summary>Поточна таблиця лідерів на КТ (незмінний знімок, читання без блокувань).</summary>
    public Standing[] Board(int cp) => Volatile.Read(ref _snap[cp - 1]);
}
