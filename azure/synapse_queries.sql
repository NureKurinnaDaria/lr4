-- Azure Synapse Analytics, вбудований безсерверний пул SQL (Built-in). Файл results.csv створено командою:
--   dotnet run -- export --k 100 --file results.csv     і завантажено в контейнер race облікового запису ADLS Gen2.
-- Замініть <storage> на ім'я облікового запису. Кожен запит запускайте окремо; час – у вкладці Messages.

-- S0. Перевірка доступу до даних
SELECT TOP 10 *
FROM OPENROWSET(BULK 'https://<storage>.dfs.core.windows.net/race/results.csv', FORMAT = 'CSV', PARSER_VERSION = '2.0', HEADER_ROW = TRUE)
WITH (AthleteId INT, FullName VARCHAR(50), Country VARCHAR(10), RaceId INT, Season INT, CheckpointNo INT, ElapsedTime DECIMAL(10,2), [Rank] INT) AS r;

-- S1. Топ-8 кожної гонки на фініші
WITH results AS (
  SELECT * FROM OPENROWSET(BULK 'https://<storage>.dfs.core.windows.net/race/results.csv', FORMAT = 'CSV', PARSER_VERSION = '2.0', HEADER_ROW = TRUE)
  WITH (AthleteId INT, FullName VARCHAR(50), Country VARCHAR(10), RaceId INT, Season INT, CheckpointNo INT, ElapsedTime DECIMAL(10,2), [Rank] INT) AS r),
ranked AS (
  SELECT RaceId, AthleteId, ElapsedTime, ROW_NUMBER() OVER (PARTITION BY RaceId ORDER BY ElapsedTime, AthleteId) AS Pos
  FROM results WHERE CheckpointNo = 5)
SELECT RaceId, Pos, AthleteId, ElapsedTime FROM ranked WHERE Pos <= 8 ORDER BY RaceId, Pos;

-- S2. Призові місця за країнами й сезонами
WITH results AS (
  SELECT * FROM OPENROWSET(BULK 'https://<storage>.dfs.core.windows.net/race/results.csv', FORMAT = 'CSV', PARSER_VERSION = '2.0', HEADER_ROW = TRUE)
  WITH (AthleteId INT, FullName VARCHAR(50), Country VARCHAR(10), RaceId INT, Season INT, CheckpointNo INT, ElapsedTime DECIMAL(10,2), [Rank] INT) AS r)
SELECT Country, Season,
       SUM(CASE WHEN [Rank] = 1 THEN 1 ELSE 0 END) AS Gold, SUM(CASE WHEN [Rank] = 2 THEN 1 ELSE 0 END) AS Silver,
       SUM(CASE WHEN [Rank] = 3 THEN 1 ELSE 0 END) AS Bronze, COUNT(*) AS Podiums, ROUND(AVG(ElapsedTime), 3) AS AvgTime
FROM results WHERE CheckpointNo = 5 AND [Rank] <= 3
GROUP BY Country, Season ORDER BY Season, Podiums DESC, Country;

-- S3. Спліти: середній і найкращий час на відрізках між КТ
WITH results AS (
  SELECT * FROM OPENROWSET(BULK 'https://<storage>.dfs.core.windows.net/race/results.csv', FORMAT = 'CSV', PARSER_VERSION = '2.0', HEADER_ROW = TRUE)
  WITH (AthleteId INT, FullName VARCHAR(50), Country VARCHAR(10), RaceId INT, Season INT, CheckpointNo INT, ElapsedTime DECIMAL(10,2), [Rank] INT) AS r),
seg AS (
  SELECT RaceId, AthleteId, CheckpointNo,
         ElapsedTime - LAG(ElapsedTime, 1, 0) OVER (PARTITION BY RaceId, AthleteId ORDER BY CheckpointNo) AS SegTime
  FROM results)
SELECT RaceId, CheckpointNo, AVG(SegTime) AS AvgSeg, MIN(SegTime) AS BestSeg FROM seg GROUP BY RaceId, CheckpointNo ORDER BY RaceId, CheckpointNo;

-- S4. Ривок і провал: різниця місця на КТ1 і на фініші, найкращі 10
WITH results AS (
  SELECT * FROM OPENROWSET(BULK 'https://<storage>.dfs.core.windows.net/race/results.csv', FORMAT = 'CSV', PARSER_VERSION = '2.0', HEADER_ROW = TRUE)
  WITH (AthleteId INT, FullName VARCHAR(50), Country VARCHAR(10), RaceId INT, Season INT, CheckpointNo INT, ElapsedTime DECIMAL(10,2), [Rank] INT) AS r),
d AS (
  SELECT RaceId, AthleteId,
         MAX(CASE WHEN CheckpointNo = 1 THEN [Rank] END) - MAX(CASE WHEN CheckpointNo = 5 THEN [Rank] END) AS Gain
  FROM results GROUP BY RaceId, AthleteId)
SELECT TOP 10 RaceId, AthleteId, Gain FROM d ORDER BY Gain DESC, RaceId, AthleteId;

-- S5. Форма спортсмена: ковзне середнє фінішного місця за 3 гонки
WITH results AS (
  SELECT * FROM OPENROWSET(BULK 'https://<storage>.dfs.core.windows.net/race/results.csv', FORMAT = 'CSV', PARSER_VERSION = '2.0', HEADER_ROW = TRUE)
  WITH (AthleteId INT, FullName VARCHAR(50), Country VARCHAR(10), RaceId INT, Season INT, CheckpointNo INT, ElapsedTime DECIMAL(10,2), [Rank] INT) AS r),
f AS (
  SELECT AthleteId, RaceId, AVG(CAST([Rank] AS FLOAT)) OVER (PARTITION BY AthleteId ORDER BY RaceId ROWS BETWEEN 2 PRECEDING AND CURRENT ROW) AS Form3
  FROM results WHERE CheckpointNo = 5)
SELECT AthleteId, MIN(Form3) AS BestForm3, COUNT(*) AS Races FROM f GROUP BY AthleteId ORDER BY BestForm3;

-- S6. Аномалії сегментів (z-оцінка >= 2,5)
WITH results AS (
  SELECT * FROM OPENROWSET(BULK 'https://<storage>.dfs.core.windows.net/race/results.csv', FORMAT = 'CSV', PARSER_VERSION = '2.0', HEADER_ROW = TRUE)
  WITH (AthleteId INT, FullName VARCHAR(50), Country VARCHAR(10), RaceId INT, Season INT, CheckpointNo INT, ElapsedTime DECIMAL(10,2), [Rank] INT) AS r),
seg AS (
  SELECT RaceId, Season, AthleteId, CheckpointNo,
         CAST(ElapsedTime - LAG(ElapsedTime, 1, 0) OVER (PARTITION BY RaceId, AthleteId ORDER BY CheckpointNo) AS FLOAT) AS SegTime
  FROM results),
z AS (
  SELECT *, (SegTime - AVG(SegTime) OVER (PARTITION BY RaceId, CheckpointNo)) / NULLIF(STDEVP(SegTime) OVER (PARTITION BY RaceId, CheckpointNo), 0) AS Z
  FROM seg)
SELECT Season, COUNT(*) AS Anomalies FROM z WHERE ABS(Z) >= 2.5 GROUP BY Season ORDER BY Season;
