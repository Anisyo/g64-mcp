-- g64 db_build test: small energy DB (meters + 15-min readings + daily rollup), screen SPs per widget
IF OBJECT_ID('dbo.meter') IS NULL
CREATE TABLE dbo.meter (
    meter_id   INT IDENTITY PRIMARY KEY,
    meter_name NVARCHAR(50) NOT NULL UNIQUE,
    area       NVARCHAR(50) NOT NULL,
    active     BIT NOT NULL DEFAULT 1
);
GO
IF OBJECT_ID('dbo.energy_daily') IS NULL
CREATE TABLE dbo.energy_daily (
    meter_id INT NOT NULL REFERENCES dbo.meter(meter_id),
    day      DATE NOT NULL,
    kWh      FLOAT NOT NULL,
    peak_kW  FLOAT NOT NULL,
    CONSTRAINT PK_energy_daily PRIMARY KEY (meter_id, day)
);
GO
IF NOT EXISTS (SELECT 1 FROM dbo.meter)
BEGIN
    INSERT dbo.meter (meter_name, area) VALUES (N'MDB-01', N'Utility'), (N'MDB-02', N'Utility'), (N'PRESS-01', N'Production'), (N'ASSY-01', N'Production');
    DECLARE @d DATE = DATEADD(DAY, -60, CAST(GETDATE() AS DATE));
    WHILE @d <= CAST(GETDATE() AS DATE)
    BEGIN
        INSERT dbo.energy_daily (meter_id, day, kWh, peak_kW)
        SELECT meter_id, @d,
               ROUND((CASE meter_id WHEN 1 THEN 4200 WHEN 2 THEN 3100 WHEN 3 THEN 1800 ELSE 950 END) * (0.85 + 0.3 * RAND(CHECKSUM(NEWID()))), 1),
               ROUND((CASE meter_id WHEN 1 THEN 420 WHEN 2 THEN 310 WHEN 3 THEN 190 ELSE 95 END) * (0.9 + 0.2 * RAND(CHECKSUM(NEWID()))), 1)
        FROM dbo.meter;
        SET @d = DATEADD(DAY, 1, @d);
    END
END
GO
-- page SP: exactly 1 row (KPI card)
CREATE OR ALTER PROCEDURE dbo.sp_page_demo_kpi @year INT = NULL, @month INT = NULL
AS
BEGIN
    SET NOCOUNT ON;
    DECLARE @y INT = ISNULL(@year, YEAR(GETDATE())), @m INT = ISNULL(@month, MONTH(GETDATE()));
    DECLARE @from DATE = DATEFROMPARTS(@y, @m, 1);
    SELECT CAST(FORMAT(@from, 'MMM yyyy') AS NVARCHAR(20)) AS Period,
           CAST(ISNULL(SUM(e.kWh), 0) AS FLOAT)            AS Total_kWh,
           CAST(ISNULL(MAX(e.peak_kW), 0) AS FLOAT)        AS Peak_kW,
           CAST(ISNULL(SUM(e.kWh), 0) * 4.2 AS FLOAT)      AS Cost_THB,
           CAST(COUNT(DISTINCT e.meter_id) AS INT)         AS Meters
    FROM dbo.energy_daily e
    WHERE e.day >= @from AND e.day < DATEADD(MONTH, 1, @from);
END
GO
-- list SP: one row per meter
CREATE OR ALTER PROCEDURE dbo.sp_list_demo_meter @year INT = NULL, @month INT = NULL
AS
BEGIN
    SET NOCOUNT ON;
    DECLARE @y INT = ISNULL(@year, YEAR(GETDATE())), @m INT = ISNULL(@month, MONTH(GETDATE()));
    DECLARE @from DATE = DATEFROMPARTS(@y, @m, 1);
    SELECT m.meter_id AS Meter_ID, m.meter_name AS Meter, m.area AS Area,
           CAST(ISNULL(SUM(e.kWh), 0) AS FLOAT) AS kWh,
           CAST(ISNULL(MAX(e.peak_kW), 0) AS FLOAT) AS Peak_kW,
           CAST(ISNULL(SUM(e.kWh), 0) * 100.0 / NULLIF(SUM(SUM(e.kWh)) OVER (), 0) AS FLOAT) AS Pct
    FROM dbo.meter m
    LEFT JOIN dbo.energy_daily e ON e.meter_id = m.meter_id AND e.day >= @from AND e.day < DATEADD(MONTH, 1, @from)
    WHERE m.active = 1
    GROUP BY m.meter_id, m.meter_name, m.area
    ORDER BY kWh DESC;
END
GO
-- trend SP: daily kWh of the month
CREATE OR ALTER PROCEDURE dbo.sp_trend_demo_daily @year INT = NULL, @month INT = NULL
AS
BEGIN
    SET NOCOUNT ON;
    DECLARE @y INT = ISNULL(@year, YEAR(GETDATE())), @m INT = ISNULL(@month, MONTH(GETDATE()));
    DECLARE @from DATE = DATEFROMPARTS(@y, @m, 1);
    SELECT CAST(FORMAT(e.day, 'dd') AS NVARCHAR(5)) AS Day,
           CAST(SUM(CASE WHEN m.area = N'Utility' THEN e.kWh ELSE 0 END) AS FLOAT) AS Utility_kWh,
           CAST(SUM(CASE WHEN m.area = N'Production' THEN e.kWh ELSE 0 END) AS FLOAT) AS Production_kWh
    FROM dbo.energy_daily e JOIN dbo.meter m ON m.meter_id = e.meter_id
    WHERE e.day >= @from AND e.day < DATEADD(MONTH, 1, @from)
    GROUP BY e.day
    ORDER BY e.day;
END
GO
-- setting SP (data manipulator)
CREATE OR ALTER PROCEDURE dbo.sp_cfg_demo_meter @action NVARCHAR(10), @meter_id INT = NULL, @meter_name NVARCHAR(50) = NULL, @area NVARCHAR(50) = NULL
AS
BEGIN
    SET NOCOUNT ON;
    IF @action = N'add' INSERT dbo.meter (meter_name, area) VALUES (@meter_name, @area);
    ELSE IF @action = N'update' UPDATE dbo.meter SET meter_name = ISNULL(@meter_name, meter_name), area = ISNULL(@area, area) WHERE meter_id = @meter_id;
    ELSE IF @action = N'disable' UPDATE dbo.meter SET active = 0 WHERE meter_id = @meter_id;
END
GO
