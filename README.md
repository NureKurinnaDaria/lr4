# RaceStream

Лабораторна робота №4 з дисципліни «Хмарні технології сховищ даних»: аналітична обробка потоку даних у хмарі.
Предметна галузь: гонка з роздільним стартом (велоспорт, time trial). Виконала: Курінна Дар'я Сергіївна, ПЗПІ-23-9.

## Що реалізовано

- **Локальний конвеєр потокової обробки (.NET 9, C#):** партиційовані черги `System.Threading.Channels`, паралельні обробники, кеш стану гонки з незмінними знімками таблиці лідерів, вихідна черга сповіщень.
- **Шість аналітичних запитів (Q1–Q6)** з послідовним і паралельним виконанням за партиціями (10 вимірювань, масштабування до 5 млн записів) і перевіркою збігу результатів.
- **Емуляція гонки з роздільним стартом** у прискореному часі та навантажувальний тест конвеєра.
- **Хмара Azure:** Event Hubs, Stream Analytics (запити A1–A5), Storage (ADLS Gen2) і Synapse serverless SQL pool (запити S0–S6).

## Структура

| Шлях                        | Вміст                                                                            |
| --------------------------- | -------------------------------------------------------------------------------- |
| `*.cs`, `RaceStream.csproj` | Код застосунку (конвеєр, кеш, запити, емуляція, відправка в Event Hubs)          |
| `azure/`                    | Запити Stream Analytics і Synapse, покроковий опис роботи в порталі              |
| `report/`                   | Скрипти збірки звіту, дані `azure.json`, скріншоти й виводи консолі (`screens/`) |
| `results.json`              | Результати вимірювань, на яких побудовано звіт                                   |

## Запуск

Потрібні .NET 9 SDK і БД з ЛР2/ЛР3 у Docker (контейнер `racedb-pg`, порт 5434).
Рядок підключення: змінна `RACEDB_CONN` або параметр `--conn "Host=localhost;Port=5434;Database=racedb;Username=postgres;Password=..."`.
Без PostgreSQL додайте `--synthetic`.

    dotnet run -- info                          # кількість записів і середовище
    dotnet run -- show                          # результати запитів Q1–Q6
    dotnet run -- verify                        # збіг послідовної й паралельної реалізацій
    dotnet run -- bench                         # вимірювання часу, масштабування k = 1, 100, 1000
    dotnet run -- race --verbose --speed 300    # емуляція гонки
    dotnet run -- load                          # навантажувальний тест
    dotnet run -- all                           # усе разом, результат у results.json

## Azure

Регіон Sweden Central, група ресурсів `rg-khtsd-lr4`:

- Event Hubs: `evhns-khtsd-lr4-daria`, концентратор `race-events` (2 партиції, Standard)
- Stream Analytics: `asa-khtsd-lr4`, вхід `race-input`, вихід `race-out`
- Storage (ADLS Gen2): `stkhtsdlr4daria`, контейнери `race` і `race-out`
- Synapse: `syn-khtsd-lr4-daria`, вбудований безсерверний пул

Відправка подій гонки в Event Hubs (потрібна змінна `EVENTHUB_CONN`):

    dotnet run -- send --speed 120 --race 7

Файл для Synapse (≈ 20 МБ, у репозиторій не входить):

    dotnet run -- export --k 100 --file results.csv

Запити: `azure/stream_analytics_queries.sql` (A1–A5), `azure/synapse_queries.sql` (S0–S6). Виміряний час Synapse: `report/azure.json`. Скріншоти: `report/screens/azure_*.png`.

## Відеозахист

Посилання на відеозахист: https://drive.google.com/file/d/1BeikTLu5vpKFEu-G2N3ZJRIqPHS7yCB-/view?usp=sharing
