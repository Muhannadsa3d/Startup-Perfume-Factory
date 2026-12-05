/* 16: adds dbo.ExchangeRates, the table that keeps every fetched exchange rate with the day it belongs to, so a month keeps the rate it was computed with.
   One new table only: no existing table, row or amount is touched. Safe to run twice. HOSTING DATABASE */
SET NOCOUNT ON;
SET XACT_ABORT ON;
/* GUARD: runs before anything else (nothing below runs, nothing is changed if it stops). Script has no GO on purpose, so the stop covers the whole script. HOSTING DATABASE */
IF DB_NAME() IN (N'master', N'model', N'msdb', N'tempdb')
    THROW 50000, N'STOPPED, nothing changed: this is a system database. Select YOUR Oudia database at the host.', 1;
IF DB_NAME() IN (N'PerfumeFactoryDb', N'PerfumeFactoryDb_TEST', N'PerfumeFactoryDb_Test')
    THROW 50000, N'STOPPED, nothing changed: this copy is for the hosting database. Use 16_exchange_rates.sql for PerfumeFactoryDb.', 1;
IF OBJECT_ID(N'dbo.Expenses', N'U') IS NULL
    THROW 50000, N'STOPPED, nothing changed: expected Oudia tables are missing in this database.', 1;
PRINT N'Running on database: ' + DB_NAME();
IF OBJECT_ID(N'dbo.ExchangeRates', N'U') IS NULL
    EXEC(N'CREATE TABLE dbo.ExchangeRates (
        BaseCode  NVARCHAR(3)   NOT NULL,
        QuoteCode NVARCHAR(3)   NOT NULL,
        RateDate  DATE          NOT NULL,
        Rate      DECIMAL(18,8) NOT NULL,
        Source    NVARCHAR(60)  NOT NULL,
        FetchedAt DATETIME2(0)  NOT NULL CONSTRAINT DF_ExchangeRates_FetchedAt DEFAULT SYSUTCDATETIME(),
        CONSTRAINT PK_ExchangeRates PRIMARY KEY (BaseCode, QuoteCode, RateDate)
    )');
EXEC(N'SELECT COUNT(*) AS ExchangeRateRows FROM dbo.ExchangeRates');
PRINT N'16 done (dbo.ExchangeRates present; no existing data changed).';
