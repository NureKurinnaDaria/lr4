# RaceStream — ЛР4 ХТСД «Аналітична обробка потоку даних у хмарі»

## 1. Запуск (папка RaceStream)

Потрібні .NET 9 SDK і контейнер racedb-pg з БД ЛР2/ЛР3 (порт 5434).
Рядок підключення: змінна RACEDB_CONN або `--conn "Host=localhost;Port=5434;Database=racedb;Username=postgres;Password=..."`
(або змініть DefaultConn у PgSource.cs; пароль — як у Program.cs вашої ЛР3).

    dotnet run -- info
    dotnet run -- show
    dotnet run -- verify
    dotnet run -- bench                          # п.4: 10 вимірювань + масштабування k=1,100,1000
    dotnet run -- race --verbose --speed 300     # п.5: емуляція гонки (скриншот стрічки)
    dotnet run -- load                           # навантажувальний тест
    dotnet run -- all                            # усе разом -> results.json (потрібен для звіту)

Без PostgreSQL: додайте `--synthetic`.

## 2. Azure (портал)

Покроковий чек-лист і назви скриншотів — azure/AZURE_STEPS.md. Коротко:
dotnet run -- send --speed 120 --race 7 # події гонки -> Event Hubs (потрібен EVENTHUB_CONN)
dotnet run -- export --k 100 --file results.csv # файл для Data Lake / Synapse
Запити: azure/stream_analytics_queries.sql (Stream Analytics), azure/synapse_queries.sql (serverless SQL pool).
Виміряний час Synapse занесіть у report/azure.json (шаблон azure/azure.example.json).

## Вивід консолі замість скриншотів

Додайте `--tee report/screens/<ім'я>.txt` (і `--out tmp.json`, щоб не перезаписати results.json) — вивід збережеться у файл і вставиться у звіт, якщо немає png:
dotnet run -- show --tee report/screens/show.txt
dotnet run -- verify --tee report/screens/verify.txt
dotnet run -- bench --scales 1,100 --out tmp.json --tee report/screens/bench.txt
dotnet run -- race --verbose --speed 300 --out tmp.json --tee report/screens/race.txt
dotnet run -- load --out tmp.json --tee report/screens/load.txt

## 3. Звіт

    cd report
    pip install python-docx matplotlib
    python build_report.py ../results.json ..

Скриншоти консолі кладіть у report/screens/ (info.png, show.png, verify.png, bench1.png, bench2.png, race.png, load.png) —
вставляться автоматично; без них у звіті жовті плейсхолдери. Результат: report/ХТСД*ЛР4*Курінна*Д*С_ПЗПІ-23-9.docx

## 4. Ресурси Azure (регіон Sweden Central, група rg-khtsd-lr4)

- Event Hubs: простір імен evhns-khtsd-lr4-daria, концентратор race-events (2 партиції, Standard)
- Stream Analytics: завдання asa-khtsd-lr4, вхід race-input, вихід race-out (запити A1–A5 у azure/stream_analytics_queries.sql)
- Storage (ADLS Gen2): stkhtsdlr4daria, контейнери race (results.csv) і race-out
- Synapse: робоча область syn-khtsd-lr4-daria, вбудований безсерверний пул (запити S0–S6 у azure/synapse_queries.sql)
- Скриншоти Azure: report/screens/azure\_\*.png; виміряний час Synapse: report/azure.json
- Файл results.csv (≈ 20 МБ) у репозиторій не входить: створіть його командою `dotnet run -- export --k 100 --file results.csv`.
