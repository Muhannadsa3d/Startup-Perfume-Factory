/* 05: adds an empty Country column to suppliers/customers. Safe to run twice, no data is changed. REAL DATABASE */
SET NOCOUNT ON;
SET XACT_ABORT ON;
/* GUARD: runs before anything else. If the selected database is not exactly PerfumeFactoryDb, this stops the script
   (nothing below runs, nothing is changed). Script has no GO on purpose, so the stop covers the whole script.
   REAL DATABASE */
IF DB_NAME() <> N'PerfumeFactoryDb'
    THROW 50000, N'STOPPED, nothing changed: the selected database is not PerfumeFactoryDb. Open a NEW query window from that database (right click it > New Query) and run again.', 1;
IF OBJECT_ID(N'dbo.Parties', N'U') IS NULL
    THROW 50000, N'STOPPED, nothing changed: expected Oudia tables are missing in this database.', 1;
PRINT N'Running on database: ' + DB_NAME();
IF COL_LENGTH(N'dbo.Parties', N'Country') IS NULL
    ALTER TABLE dbo.Parties ADD Country NVARCHAR(100) NULL;
PRINT N'05 done (Country column present).';

