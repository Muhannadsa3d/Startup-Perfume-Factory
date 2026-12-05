/* 17: adds dbo.Items.Currency (3 letters, NULL allowed). An item with no currency is shown in the profit currency the user has chosen in the app, so nothing is stamped with a currency he did not pick. No amount changes, no row is deleted or rewritten, safe to run twice.
   REAL DATABASE */
SET NOCOUNT ON;
SET XACT_ABORT ON;
/* GUARD: runs before anything else (nothing below runs, nothing is changed if it stops). Script has no GO on purpose, so the stop covers the whole script. REAL DATABASE */
IF DB_NAME() <> N'PerfumeFactoryDb'
    THROW 50000, N'STOPPED, nothing changed: the selected database is not PerfumeFactoryDb. Open a NEW query window from that database (right click it > New Query) and run again.', 1;
IF OBJECT_ID(N'dbo.Items', N'U') IS NULL
    THROW 50000, N'STOPPED, nothing changed: dbo.Items is missing in this database.', 1;
IF OBJECT_ID(N'dbo.InvoiceLines', N'U') IS NULL
    THROW 50000, N'STOPPED, nothing changed: expected Oudia tables are missing in this database.', 1;
PRINT N'Running on database: ' + DB_NAME();
-- dynamic SQL: the column does not exist yet when SQL Server compiles this batch
IF COL_LENGTH(N'dbo.Items', N'Currency') IS NULL
    EXEC(N'ALTER TABLE dbo.Items ADD Currency NVARCHAR(3) NULL');
EXEC(N'SELECT COUNT(*) AS Items, COUNT(Currency) AS ItemsWithTheirOwnCurrency FROM dbo.Items');
PRINT N'17 done (dbo.Items.Currency present; items left without a currency show the currency chosen in the app).';
