# Azure: що зробити в порталі (ЛР4) — ресурси й скриншоти

Назви — приклади; регіон — той, що дозволяє ваша підписка Azure for Students (як у ЛР1/ЛР2). Усе в одній групі ресурсів **rg-khtsd-lr4**.
Скриншоти зберігайте в `report/screens/` з іменами зі списку — вони вставляться у звіт автоматично.

## Частина А. Потік: Event Hubs → Stream Analytics (п. 2–4 завдання)
1. **Event Hubs** → Create: namespace `evhns-khtsd-lr4-<ім'я>`, tier Standard, 1 TU. Далі в namespace: **+ Event Hub** `race-events`, 2 partitions.  📷 `azure_eh.png` (хаб у портали, Overview).
2. Namespace → **Shared access policies** → RootManageSharedAccessKey → скопіюйте *Connection string–primary key*. У PowerShell: `$env:EVENTHUB_CONN="Endpoint=sb://..."`.
3. **Stream Analytics job** → Create: `asa-khtsd-lr4`, 1 streaming unit, той самий регіон. Job → **Inputs → Add stream input → Event Hub**: alias **race-input**, ваш namespace/hub, JSON, UTF-8. Натисніть Test (має бути Succeeded).  📷 `azure_asa_input.png`
4. Job → **Query**: вставте запити A1…A5 з `azure/stream_analytics_queries.sql` (по одному).
5. Запустіть відправку подій: `dotnet run -- send --speed 120 --race 7` (≈ 50 с). Під час відправки у вкладці Query біля входу *race-input* оберіть **Sample data from input** (інтервал – останні кілька хвилин), потім **Test query** → таблиця результатів.  📷 `azure_asa_query_A1.png`, `azure_asa_query_A2.png`, `A3`, `A4`, `A5` (шаблон: azure_asa_query*.png).
6. (бажано) Outputs → Add → Blob storage `race-out`, запит `SELECT … INTO [race-out]`, **Start job** → після гонки перегляньте файл у контейнері.  📷 `azure_asa_job.png` (Overview: Running, Input events, Output events). Потім **Stop job**.

## Частина Б. Аналітика озера даних: Synapse serverless SQL pool (п. 4, метод. вказівки посилання 1–2)
1. Створіть **Storage account** (Advanced → *Enable hierarchical namespace*), контейнер `race`. Локально: `dotnet run -- export --k 100 --file results.csv` → завантажте файл у контейнер.  📷 `azure_storage.png`
2. Storage account → **Access control (IAM)** → призначте собі роль **Storage Blob Data Contributor** (потрібно для читання serverless-пулом).
3. Створіть **Azure Synapse workspace** (`syn-khtsd-lr4-<ім'я>`, вказати цей storage і filesystem `race`, задати SQL admin). Відкрийте **Synapse Studio → Develop → New SQL script**, підключення **Built-in**.  📷 `azure_synapse_ws.png`
4. Запустіть `synapse_queries.sql` (S0…S6, замінивши `<storage>`). Кожен запит — 5–10 разів; час береться з вкладки **Messages** (Total execution time). Занесіть значення в `report/azure.json` (шаблон `azure/azure.example.json`).  📷 `azure_synapse_S1.png`, `azure_synapse_S2.png`, … (шаблон: azure_synapse*.png).

## Частина В. Звіт і прибирання
- Скопіюйте `azure/azure.example.json` у `report/azure.json`, заповніть своїми назвами й виміряним часом, запустіть `python build_report.py ../results.json ..`.
- Після скриншотів **зупиніть Stream Analytics job** і **видаліть групу ресурсів rg-khtsd-lr4** (Event Hubs Standard і ASA тарифікуються за час роботи).
- Якщо регіон/квота заблоковані політикою підписки (як у ПЗ2), обирайте інший регіон Європи або Basic-рівень Event Hubs.
