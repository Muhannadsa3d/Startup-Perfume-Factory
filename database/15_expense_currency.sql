/* 15: adds the expense currency: one new column dbo.Expenses.Currency (3 letters, default AED). Every existing expense becomes AED, so no amount changes and no row is deleted or rewritten.
   New expenses can be recorded in euro, dollar or any 3-letter currency; the amount is stored exactly as entered.
   Safe to run twice. REAL DATABASE */
SET NOCOUNT ON;
SET XACT_ABORT ON;
/* GUARD: runs before anything else (nothing below runs, nothing is changed if it stops). Script has no GO on purpose, so the stop covers the whole script. REAL DATABASE */
IF DB_NAME() <> N'PerfumeFactoryDb'
    THROW 50000, N'STOPPED, nothing changed: the selected database is not PerfumeFactoryDb. Open a NEW query window from that database (right click it > New Query) and run again.', 1;
IF OBJECT_ID(N'dbo.Expenses', N'U') IS NULL
    THROW 50000, N'STOPPED, nothing changed: expected Oudia tables are missing in this database.', 1;
IF OBJECT_ID(N'dbo.ExpenseCategories', N'U') IS NULL
    THROW 50000, N'STOPPED, nothing changed: dbo.ExpenseCategories is missing in this database.', 1;
PRINT N'Running on database: ' + DB_NAME();
-- dynamic SQL: the column does not exist yet when SQL Server compiles this batch
IF COL_LENGTH(N'dbo.Expenses', N'Currency') IS NULL
    EXEC(N'ALTER TABLE dbo.Expenses ADD Currency NVARCHAR(3) NOT NULL CONSTRAINT DF_Expenses_Currency DEFAULT N''AED''');
EXEC(N'SELECT Currency, COUNT(*) AS Expenses FROM dbo.Expenses GROUP BY Currency');
PRINT N'15 done (dbo.Expenses.Currency present; every existing expense is AED, no amount changed).';
