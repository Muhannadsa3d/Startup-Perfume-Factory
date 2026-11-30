/* 09: Expenses keep a trail. Adds CancelledAt, CancelReason, ReplacesExpenseId to dbo.Expenses (all NULL for existing rows).
   An expense is never deleted or overwritten: cancelling sets CancelledAt; a correction cancels the old row and adds a new row that points to it.
   Safe to run twice. No existing row is changed. TEST COPY ONLY */
SET NOCOUNT ON;
SET XACT_ABORT ON;
/* GUARD: runs before anything else. If the selected database is not exactly PerfumeFactoryDb_TEST, this stops the script
   (nothing below runs, nothing is changed). Script has no GO on purpose, so the stop covers the whole script.
   TEST COPY ONLY */
IF DB_NAME() <> N'PerfumeFactoryDb_TEST'
    THROW 50000, N'STOPPED, nothing changed: the selected database is not PerfumeFactoryDb_TEST. Open a NEW query window from that database (right click it > New Query) and run again.', 1;
IF OBJECT_ID(N'dbo.Expenses', N'U') IS NULL
    THROW 50000, N'STOPPED, nothing changed: expected Oudia tables are missing in this database.', 1;
PRINT N'Running on database: ' + DB_NAME();
IF COL_LENGTH(N'dbo.Expenses', N'CancelledAt') IS NULL
    ALTER TABLE dbo.Expenses ADD CancelledAt DATETIME2(0) NULL;
IF COL_LENGTH(N'dbo.Expenses', N'CancelReason') IS NULL
    ALTER TABLE dbo.Expenses ADD CancelReason NVARCHAR(300) NULL;
IF COL_LENGTH(N'dbo.Expenses', N'ReplacesExpenseId') IS NULL
    ALTER TABLE dbo.Expenses ADD ReplacesExpenseId INT NULL;
-- dynamic SQL: the columns do not exist yet when SQL Server compiles this batch
EXEC(N'SELECT COUNT(*) AS Expenses, SUM(CASE WHEN CancelledAt IS NULL THEN 1 ELSE 0 END) AS Active FROM dbo.Expenses');
PRINT N'09 done (Expenses trail columns present, existing rows unchanged).';
