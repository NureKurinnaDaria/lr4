namespace RaceStream;

/// <summary>Партиція даних однієї гонки (аналог логічного розділу race_id з ЛР1): рядки згруповані за контрольними точками.</summary>
public sealed class RaceData
{
    public int RaceId;
    public int Season;
    public ResultRow[][] ByCp = Array.Empty<ResultRow[]>();   // індекс = номер КТ - 1
}

/// <summary>Партиціонований сховок історичних даних у пам'яті. Запити паралелізуються за партиціями (гонками).</summary>
public sealed class Store
{
    public RaceData[] Races = Array.Empty<RaceData>();
    public int CpCount;
    public int MaxAthlete;
    public int[] CountryOf = Array.Empty<int>();
    public Dictionary<int, string> CountryCode = new();
    public long Rows;

    /// <param name="k">кількість копій набору (для експерименту з масштабуванням); копії фізично дублюються в пам'яті</param>
    public static Store Build(Dataset d, int k)
    {
        int cps = d.CpCount, maxA = d.MaxAthlete;
        var byRace = new SortedDictionary<int, List<ResultRow>[]>();
        foreach (var r in d.Results)
        {
            if (!byRace.TryGetValue(r.RaceId, out var arr)) byRace[r.RaceId] = arr = new List<ResultRow>[cps];
            (arr[r.CheckpointNo - 1] ??= new List<ResultRow>()).Add(r);
        }
        int stride = byRace.Keys.Max() + 1;
        var races = new List<RaceData>(byRace.Count * k);
        for (int c = 0; c < k; c++)
            foreach (var (raceId, lists) in byRace.OrderBy(kv => d.RaceSeason.GetValueOrDefault(kv.Key)).ThenBy(kv => kv.Key))
            {
                var by = new ResultRow[cps][];
                for (int i = 0; i < cps; i++) by[i] = lists[i]?.ToArray() ?? Array.Empty<ResultRow>();
                races.Add(new RaceData { RaceId = raceId + c * stride, Season = d.RaceSeason.GetValueOrDefault(raceId), ByCp = by });
            }
        var countryOf = new int[maxA + 1];
        foreach (var a in d.Athletes.Values) countryOf[a.AthleteId] = a.CountryId;
        return new Store
        {
            Races = races.ToArray(), CpCount = cps, MaxAthlete = maxA, CountryOf = countryOf,
            CountryCode = d.CountryCodes, Rows = (long)d.Results.Length * k
        };
    }
}
