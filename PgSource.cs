using Npgsql;

namespace RaceStream;

/// <summary>Зчитування історичних результатів з PostgreSQL (БД ЛР2/ЛР3): вони стають «потоком» подій для емуляції.</summary>
public static class PgSource
{
    // Змініть під свою БД або задайте змінну середовища RACEDB_CONN чи параметр --conn
    public const string DefaultConn = "Host=localhost;Port=5434;Database=racedb;Username=postgres;Password=postgres";

    public static Dataset Load(string conn, string? schema)
    {
        var sw = System.Diagnostics.Stopwatch.StartNew();
        using var c = new NpgsqlConnection(conn);
        c.Open();
        if (!string.IsNullOrWhiteSpace(schema))
        {
            if (!System.Text.RegularExpressions.Regex.IsMatch(schema, "^[a-z0-9_]+$")) throw new ArgumentException("Некоректна схема");
            using var s = new NpgsqlCommand($"SET search_path TO {schema}, public", c); s.ExecuteNonQuery();
        }
        var results = new List<ResultRow>(8192);
        using (var cmd = new NpgsqlCommand("SELECT \"AthleteId\", \"RaceId\", \"CheckpointNo\", \"Rank\", \"ElapsedTime\" FROM \"Results\"", c))
        using (var rd = cmd.ExecuteReader())
            while (rd.Read()) results.Add(new ResultRow(rd.GetInt32(0), rd.GetInt32(1), rd.GetInt32(2), rd.GetInt32(3), rd.GetDecimal(4)));

        var athletes = new Dictionary<int, AthleteRow>();
        using (var cmd = new NpgsqlCommand("SELECT \"AthleteId\", \"FullName\", \"CountryId\" FROM \"Athletes\"", c))
        using (var rd = cmd.ExecuteReader())
            while (rd.Read()) athletes[rd.GetInt32(0)] = new AthleteRow(rd.GetInt32(0), rd.GetString(1), rd.GetInt32(2));

        var countries = new Dictionary<int, string>();
        using (var cmd = new NpgsqlCommand("SELECT \"CountryId\", \"Code\" FROM \"Countries\"", c))
        using (var rd = cmd.ExecuteReader())
            while (rd.Read()) countries[rd.GetInt32(0)] = rd.GetString(1);

        var seasons = new Dictionary<int, int>();
        using (var cmd = new NpgsqlCommand("SELECT \"RaceId\", \"Season\" FROM \"Races\"", c))
        using (var rd = cmd.ExecuteReader())
            while (rd.Read()) seasons[rd.GetInt32(0)] = rd.GetInt32(1);

        sw.Stop();
        return new Dataset
        {
            Results = results.ToArray(), Athletes = athletes, CountryCodes = countries, RaceSeason = seasons,
            Source = "PostgreSQL (БД ЛР2/ЛР3)", LoadMs = sw.Elapsed.TotalMilliseconds,
            CpCount = results.Max(r => r.CheckpointNo), MaxAthlete = athletes.Keys.Max()
        };
    }
}
