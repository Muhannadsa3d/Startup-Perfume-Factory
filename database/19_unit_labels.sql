/* 19: keeps the unit word typed with a quantity on the invoice line and on the stock movement, exactly as typed.
   Two nullable columns, nothing else touched: no amount changes, no row is deleted or rewritten, safe to run twice.
   REAL DATABASE */
SET NOCOUNT ON;
SET XACT_ABORT ON;
/* GUARD: runs before anything else (nothing below runs, nothing is changed if it stops). Script has no GO on purpose, so the stop covers the whole script. REAL DATABASE */
IF DB_NAME() <> N'PerfumeFactoryDb'
    THROW 50000, N'STOPPED, nothing changed: the selected database is not PerfumeFactoryDb. Open a NEW query window from that database (right click it > New Query) and run again.', 1;
IF OBJECT_ID(N'dbo.InvoiceLines', N'U') IS NULL
    THROW 50000, N'STOPPED, nothing changed: dbo.InvoiceLines is missing in this database.', 1;
IF OBJECT_ID(N'dbo.StockMovements', N'U') IS NULL
    THROW 50000, N'STOPPED, nothing changed: dbo.StockMovements is missing in this database.', 1;
PRINT N'Running on database: ' + DB_NAME();
IF COL_LENGTH(N'dbo.InvoiceLines', N'UnitLabel') IS NULL
    ALTER TABLE dbo.InvoiceLines ADD UnitLabel NVARCHAR(30) NULL;
IF COL_LENGTH(N'dbo.StockMovements', N'UnitLabel') IS NULL
    ALTER TABLE dbo.StockMovements ADD UnitLabel NVARCHAR(30) NULL;
SELECT
    COL_LENGTH(N'dbo.InvoiceLines', N'UnitLabel')   AS InvoiceLinesUnitLabel,
    COL_LENGTH(N'dbo.StockMovements', N'UnitLabel') AS StockMovementsUnitLabel,
    (SELECT COUNT(*) FROM dbo.InvoiceLines)         AS InvoiceLines,
    (SELECT COUNT(*) FROM dbo.StockMovements)       AS StockMovements;
PRINT N'19 done (both UnitLabel columns are there; no existing row was changed).';
