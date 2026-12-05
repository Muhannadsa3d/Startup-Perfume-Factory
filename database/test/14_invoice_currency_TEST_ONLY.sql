/* 14: adds the invoice currency: one new column dbo.Invoices.Currency (3 letters, default AED). Every existing invoice becomes AED. No row is deleted or changed otherwise.
   Safe to run twice. TEST COPY ONLY */
SET NOCOUNT ON;
SET XACT_ABORT ON;
/* GUARD: runs before anything else (nothing below runs, nothing is changed if it stops). Script has no GO on purpose, so the stop covers the whole script. TEST COPY ONLY */
IF DB_NAME() NOT IN (N'PerfumeFactoryDb_TEST', N'PerfumeFactoryDb_Test')
    THROW 50000, N'STOPPED, nothing changed: the selected database is not PerfumeFactoryDb_TEST / PerfumeFactoryDb_Test. Open a NEW query window from that database (right click it > New Query) and run again.', 1;
IF OBJECT_ID(N'dbo.Items', N'U') IS NULL
    THROW 50000, N'STOPPED, nothing changed: expected Oudia tables are missing in this database.', 1;
IF OBJECT_ID(N'dbo.Invoices', N'U') IS NULL
    THROW 50000, N'STOPPED, nothing changed: dbo.Invoices is missing in this database.', 1;
PRINT N'Running on database: ' + DB_NAME();
-- dynamic SQL: the column does not exist yet when SQL Server compiles this batch
IF COL_LENGTH(N'dbo.Invoices', N'Currency') IS NULL
    EXEC(N'ALTER TABLE dbo.Invoices ADD Currency NVARCHAR(3) NOT NULL CONSTRAINT DF_Invoices_Currency DEFAULT N''AED''');
EXEC(N'SELECT Currency, COUNT(*) AS Invoices FROM dbo.Invoices GROUP BY Currency');
PRINT N'14 done (dbo.Invoices.Currency present; every existing invoice is AED, nothing else changed).';
