/* 08: adds an empty TypeLabel column to Items (the type name the owner types). Existing items keep Kind (RawMaterial, Packaging, FinishedGood) and show it as the type name.
   Safe to run twice. No existing row is changed. TEST COPY ONLY */
SET NOCOUNT ON;
SET XACT_ABORT ON;
/* GUARD: runs before anything else. If the selected database is not exactly PerfumeFactoryDb_TEST, this stops the script
   (nothing below runs, nothing is changed). Script has no GO on purpose, so the stop covers the whole script.
   TEST COPY ONLY */
IF DB_NAME() <> N'PerfumeFactoryDb_TEST'
    THROW 50000, N'STOPPED, nothing changed: the selected database is not PerfumeFactoryDb_TEST. Open a NEW query window from that database (right click it > New Query) and run again.', 1;
IF OBJECT_ID(N'dbo.Items', N'U') IS NULL
    THROW 50000, N'STOPPED, nothing changed: expected Oudia tables are missing in this database.', 1;
PRINT N'Running on database: ' + DB_NAME();
IF COL_LENGTH(N'dbo.Items', N'TypeLabel') IS NULL
    ALTER TABLE dbo.Items ADD TypeLabel NVARCHAR(30) NULL;
-- dynamic SQL: the column does not exist yet when SQL Server compiles this batch
EXEC(N'SELECT Kind, COUNT(*) AS Items, SUM(CASE WHEN TypeLabel IS NULL THEN 1 ELSE 0 END) AS WithoutTypeLabel FROM dbo.Items GROUP BY Kind');
PRINT N'08 done (TypeLabel column present, all existing items keep their Kind).';
