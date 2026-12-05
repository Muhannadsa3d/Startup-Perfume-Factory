/* 15: adds the expense currency: one new column dbo.Expenses.Currency (3 letters, default AED). Every existing expense becomes AED, so no amount changes and no row is deleted or rewritten.
   New expenses can be recorded in euro, dollar or any 3-letter currency; the amount is stored exactly as entered.
   Safe to run twice. HOSTING DATABASE */
SET NOCOUNT ON;
SET XACT_ABORT ON;
/* GUARD: runs before anything else (nothing below runs, nothing is changed if it stops). Script has no GO on purpose, so the stop covers the whole script. HOSTING DATABASE */
IF DB_NAME() IN (N'master', N'model', N'msdb', N'tempdb')
    THROW 50000, N'STOPPED, nothing changed: this is a system database. Select YOUR Oudia database at the host.', 1;
IF DB_NAME() IN (N'PerfumeFactoryDb', N'PerfumeFactoryDb_TEST', N'PerfumeFactoryDb_Test')
    THROW 50000, N'STOPPED, nothing changed: this copy is for the hosting database. Use 15_expense_currency.sql for PerfumeFactoryDb.', 1;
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
