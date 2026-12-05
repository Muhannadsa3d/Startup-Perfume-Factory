/* 14: adds the invoice currency: one new column dbo.Invoices.Currency (3 letters, default AED). Every existing invoice becomes AED. No row is deleted or changed otherwise.
   Safe to run twice. HOSTING DATABASE */
SET NOCOUNT ON;
SET XACT_ABORT ON;
/* GUARD: runs before anything else (nothing below runs, nothing is changed if it stops). Script has no GO on purpose, so the stop covers the whole script. HOSTING DATABASE */
IF DB_NAME() IN (N'master', N'model', N'msdb', N'tempdb')
    THROW 50000, N'STOPPED, nothing changed: this is a system database. Select YOUR Oudia database at the host.', 1;
IF DB_NAME() IN (N'PerfumeFactoryDb', N'PerfumeFactoryDb_TEST', N'PerfumeFactoryDb_Test')
    THROW 50000, N'STOPPED, nothing changed: this copy is for the hosting database. Use 14_invoice_currency.sql for PerfumeFactoryDb.', 1;
IF OBJECT_ID(N'dbo.Items', N'U') IS NULL OR OBJECT_ID(N'dbo.Users', N'U') IS NULL
    THROW 50000, N'STOPPED, nothing changed: the Oudia tables are missing in this database. Select the database where you ran the clean setup.', 1;
IF OBJECT_ID(N'dbo.Invoices', N'U') IS NULL
    THROW 50000, N'STOPPED, nothing changed: dbo.Invoices is missing in this database.', 1;
PRINT N'Running on database: ' + DB_NAME();
-- dynamic SQL: the column does not exist yet when SQL Server compiles this batch
IF COL_LENGTH(N'dbo.Invoices', N'Currency') IS NULL
    EXEC(N'ALTER TABLE dbo.Invoices ADD Currency NVARCHAR(3) NOT NULL CONSTRAINT DF_Invoices_Currency DEFAULT N''AED''');
EXEC(N'SELECT Currency, COUNT(*) AS Invoices FROM dbo.Invoices GROUP BY Currency');
PRINT N'14 done (dbo.Invoices.Currency present; every existing invoice is AED, nothing else changed).';
