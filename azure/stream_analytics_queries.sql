-- Azure Stream Analytics. Вхід (Input alias): race-input  (Event Hubs, JSON, UTF-8)
-- Поля події: RaceId, Season, AthleteId, AthleteName, Country, CheckpointNo, ElapsedTime, DbRank, EventTime
-- Кожен запит перевіряйте окремо на вкладці Query -> Test query (запит A1 вставляти без інших).

-- A1. Лідер і кількість пройдених КТ у ковзному (hopping) вікні 30 с із кроком 10 с
SELECT RaceId, CheckpointNo, COUNT(*) AS Passed, MIN(ElapsedTime) AS LeaderTime, System.Timestamp() AS WindowEnd
FROM [race-input] TIMESTAMP BY EventTime
GROUP BY RaceId, CheckpointNo, HoppingWindow(second, 30, 10)

-- A2. Призові місця за країнами й сезонами (фініш = КТ 5), tumbling-вікно 5 хв
SELECT Country, Season, COUNT(*) AS Podiums,
       SUM(CASE WHEN DbRank = 1 THEN 1 ELSE 0 END) AS Gold,
       SUM(CASE WHEN DbRank = 2 THEN 1 ELSE 0 END) AS Silver,
       SUM(CASE WHEN DbRank = 3 THEN 1 ELSE 0 END) AS Bronze,
       AVG(ElapsedTime) AS AvgTime, System.Timestamp() AS WindowEnd
FROM [race-input] TIMESTAMP BY EventTime
WHERE CheckpointNo = 5 AND DbRank <= 3
GROUP BY Country, Season, TumblingWindow(minute, 5)

-- A3. Спліти: час на відрізку = ElapsedTime - ElapsedTime на попередній КТ цього ж спортсмена
SELECT RaceId, AthleteId, AthleteName, CheckpointNo, ElapsedTime,
       ElapsedTime - COALESCE(LAG(ElapsedTime) OVER (PARTITION BY RaceId, AthleteId LIMIT DURATION(hour, 2)), 0) AS SegmentTime
FROM [race-input] TIMESTAMP BY EventTime

-- A4. Ривки: спортсмен піднявся на 5 і більше позицій відносно попередньої КТ
WITH Steps AS (
    SELECT RaceId, AthleteId, AthleteName, CheckpointNo, DbRank,
           LAG(DbRank) OVER (PARTITION BY RaceId, AthleteId LIMIT DURATION(hour, 2)) AS PrevRank,
           EventTime
    FROM [race-input] TIMESTAMP BY EventTime
)
SELECT RaceId, AthleteId, AthleteName, CheckpointNo, PrevRank, DbRank, PrevRank - DbRank AS Gain
FROM Steps
WHERE PrevRank - DbRank >= 5

-- A5. Інтенсивність вхідного потоку: кількість подій за 10 с
SELECT COUNT(*) AS Events, System.Timestamp() AS WindowEnd
FROM [race-input] TIMESTAMP BY EventTime
GROUP BY TumblingWindow(second, 10)
