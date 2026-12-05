/* 17: adds dbo.Items.Currency (3 letters, NULL allowed). An item with no currency is shown in the profit currency the user has chosen in the app, so nothing is stamped with a currency he did not pick. No amount changes, no row is deleted or rewritten, safe to run twice.
   HOSTING DATABASE */
SET NOCOUNT ON;
SET XACT_ABORT ON;
/* GUARD: runs before anything else (nothing below runs, nothing is changed if it stops). Script has no GO on purpose, so the stop covers the whole script. HOSTING DATABASE */
IF DB_NAME() IN (N'master', N'model', N'msdb', N'tempdb')
    THROW 50000, N'STOPPED, nothing changed: this is a system database. Select YOUR Oudia database at the host.', 1;
IF DB_NAME() IN (N'PerfumeFactoryDb', N'PerfumeFactoryDb_TEST', N'PerfumeFactoryDb_Test')
    THROW 50000, N'STOPPED, nothing changed: this copy is for the hosting database. Use 17_items_currency.sql for PerfumeFactoryDb.', 1;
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
