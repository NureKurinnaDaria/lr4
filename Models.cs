namespace RaceStream;

// Рядок таблиці Results (лише потрібні стовпці; та сама схема БД з ЛР2/ЛР3)
public readonly record struct ResultRow(int AthleteId, int RaceId, int CheckpointNo, int Rank, decimal ElapsedTime);
public sealed record AthleteRow(int AthleteId, string FullName, int CountryId);

public sealed class Dataset
{
    public ResultRow[] Results { get; init; } = Array.Empty<ResultRow>();
    public Dictionary<int, AthleteRow> Athletes { get; init; } = new();
    public Dictionary<int, string> CountryCodes { get; init; } = new();
    public Dictionary<int, int> RaceSeason { get; init; } = new();
    public string Source { get; init; } = "";
    public double LoadMs { get; set; }
    public int CpCount { get; init; }
    public int MaxAthlete { get; init; }
}

// ----- Події потоку -----
// Подія «спортсмен пройшов контрольну точку» від датчика КТ
public readonly record struct CheckpointEvent(
    long Seq, int RaceId, int AthleteId, int Cp, decimal Elapsed, int DbRank,
    double Clock, long EnqueueTs, bool IsDuplicate);

public readonly record struct Standing(int AthleteId, decimal Elapsed, int Rank, decimal Gap);
public readonly record struct Applied(bool Duplicate, int Rank, decimal Gap, int Delta, int Size);
public readonly record struct Processed(CheckpointEvent E, Applied A, long DoneTs);
