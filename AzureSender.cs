using System.Diagnostics;
using System.Text.Json;
using Azure.Messaging.EventHubs;
using Azure.Messaging.EventHubs.Producer;

namespace RaceStream;

/// <summary>
/// Емулятор датчиків КТ для хмари: відтворює гонку з БД і надсилає події проходження КТ в Azure Event Hubs
/// у «прискореному» часі. Ключ партиції = гонка-спортсмен (порядок подій одного спортсмена зберігається).
/// Рядок підключення: змінна EVENTHUB_CONN або --eh-conn (рядок простору імен; ім'я хаба: --hub, за замовчуванням race-events).
/// </summary>
public static class AzureSender
{
    public static async Task Run(Dataset d, Args a)
    {
        string? conn = a.Get("eh-conn", Environment.GetEnvironmentVariable("EVENTHUB_CONN") ?? "");
        if (string.IsNullOrWhiteSpace(conn)) throw new InvalidOperationException("Задайте EVENTHUB_CONN або --eh-conn");
        string hub = a.Get("hub", Environment.GetEnvironmentVariable("EVENTHUB_NAME") ?? "race-events");
        int raceId = a.Int("race", 7);
        if (!d.Results.Any(r => r.RaceId == raceId)) raceId = d.Results.Min(r => r.RaceId);
        double speed = a.Dbl("speed", 120);
        int interval = a.Int("interval", 60);

        var rows = d.Results.Where(r => r.RaceId == raceId).ToArray();
        var rnd = new Random(raceId * 31 + 7);
        var order = rows.Select(r => r.AthleteId).Distinct().OrderBy(_ => rnd.Next()).ToArray();
        var start = new Dictionary<int, double>();
        for (int i = 0; i < order.Length; i++) start[order[i]] = i * (double)interval;
        var plan = rows.Select(r => (T: start[r.AthleteId] + (double)r.ElapsedTime, R: r)).OrderBy(x => x.T).ThenBy(x => x.R.AthleteId).ToArray();

        await using var producer = conn.Contains("EntityPath=") ? new EventHubProducerClient(conn) : new EventHubProducerClient(conn, hub);
        Console.WriteLine($"Надсилання {plan.Length} подій гонки {raceId} в Event Hubs ({hub}); час гонки {plan[^1].T:F0} с, прискорення ×{speed} → ≈ {plan[^1].T / speed:F0} с");
        var sw = Stopwatch.StartNew(); int sent = 0;
        foreach (var (t, r) in plan)
        {
            double target = t / speed * 1000.0;
            while (target - sw.Elapsed.TotalMilliseconds > 1) await Task.Delay(1);
            var ath = d.Athletes[r.AthleteId];
            var payload = new
            {
                RaceId = r.RaceId, Season = d.RaceSeason.GetValueOrDefault(r.RaceId), AthleteId = r.AthleteId, AthleteName = ath.FullName,
                Country = d.CountryCodes[ath.CountryId], CheckpointNo = r.CheckpointNo, ElapsedTime = r.ElapsedTime, DbRank = r.Rank,
                EventTime = DateTime.UtcNow.ToString("o")          // час надсилання: використовується в TIMESTAMP BY
            };
            var ev = new EventData(BinaryData.FromString(JsonSerializer.Serialize(payload)));
            await producer.SendAsync(new[] { ev }, new SendEventOptions { PartitionKey = $"{r.RaceId}-{r.AthleteId}" });
            sent++;
            if (sent % 25 == 0 || sent == plan.Length) Console.WriteLine($"  надіслано {sent}/{plan.Length}");
        }
        Console.WriteLine($"Готово за {sw.Elapsed.TotalSeconds:F1} с.");
    }
}
