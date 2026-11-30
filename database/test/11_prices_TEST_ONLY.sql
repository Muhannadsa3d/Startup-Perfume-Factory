/* 11: adds the price list (الأسعار): new table dbo.Prices. One row per price version: Name, UnitLabel, UnitPrice (AED per unit), optional ItemId (link to a stock item), SetAt, IsActive.
   The current price is the active row; older versions stay as history (IsActive = 0). A price is only a suggestion on forms: nothing here changes invoices, stock, cost or profit.
   Creates one new table only. No existing table or row is changed. Safe to run twice. TEST COPY ONLY */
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
IF OBJECT_ID(N'dbo.Prices', N'U') IS NULL
    CREATE TABLE dbo.Prices
    (
        Id        INT IDENTITY(1,1) NOT NULL CONSTRAINT PK_Prices PRIMARY KEY,
        Name      NVARCHAR(200) NOT NULL,
        UnitLabel NVARCHAR(30) NULL,
        ItemId    INT NULL CONSTRAINT FK_Prices_Items REFERENCES dbo.Items(Id),
        UnitPrice DECIMAL(18,8) NOT NULL,
        SetAt     DATETIME2(0) NOT NULL CONSTRAINT DF_Prices_SetAt DEFAULT SYSDATETIME(),
        IsActive  BIT NOT NULL CONSTRAINT DF_Prices_IsActive DEFAULT 1,
        CONSTRAINT CK_Prices_UnitPrice CHECK (UnitPrice > 0)
    );
-- dynamic SQL: the table may not exist yet when SQL Server compiles this batch
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_Prices_ItemId_IsActive' AND object_id = OBJECT_ID(N'dbo.Prices'))
    EXEC(N'CREATE INDEX IX_Prices_ItemId_IsActive ON dbo.Prices (ItemId, IsActive)');
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'UX_Prices_ActiveItem' AND object_id = OBJECT_ID(N'dbo.Prices'))
    EXEC(N'CREATE UNIQUE INDEX UX_Prices_ActiveItem ON dbo.Prices (ItemId) WHERE IsActive = 1 AND ItemId IS NOT NULL');
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'UX_Prices_ActiveName' AND object_id = OBJECT_ID(N'dbo.Prices'))
    EXEC(N'CREATE UNIQUE INDEX UX_Prices_ActiveName ON dbo.Prices (Name) WHERE IsActive = 1');
EXEC(N'SELECT (SELECT COUNT(*) FROM dbo.Prices) AS PriceRows, (SELECT COUNT(*) FROM dbo.Items) AS Items, (SELECT COUNT(*) FROM dbo.Invoices) AS Invoices');
PRINT N'11 done (dbo.Prices present and empty on first run, nothing else changed).';
