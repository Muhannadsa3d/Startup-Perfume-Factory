/* Oudia Perfumes: CLEAN SETUP for a NEW EMPTY database (hosting). Version 3.7.7.
   Creates every table, view and index the app needs, in one go, and adds only the 4 default expense categories.
   No customer data, no test data. Run it ONCE on the empty database you created at the host.
   One single batch on purpose (no GO, no USE): the GUARD below stops the whole script before anything is created.
   GUARD refuses to run on: a system database, a database that already has tables (not empty), or the names PerfumeFactoryDb / PerfumeFactoryDb_Test.
   If anything fails the whole script is rolled back (XACT_ABORT + one transaction), so you can fix and run it again.
   NOT TESTED on SQL Server by the author (no SQL Server was available): it is the repo's scripts 01, 02, 04, 11 and 13 joined (script 14, the invoice currency column, is already included); see HANDOVER-AR.md. */
SET NOCOUNT ON;
SET XACT_ABORT ON;
IF DB_NAME() IN (N'master', N'model', N'msdb', N'tempdb')
    THROW 50000, N'STOPPED, nothing changed: this is a system database. Select YOUR empty database.', 1;
IF DB_NAME() IN (N'PerfumeFactoryDb', N'PerfumeFactoryDb_Test')
    THROW 50000, N'STOPPED, nothing changed: this script is only for a NEW empty hosting database, not for the factory or test database.', 1;
IF EXISTS (SELECT 1 FROM sys.tables)
    THROW 50000, N'STOPPED, nothing changed: the database already has tables. This script is only for an empty database.', 1;
PRINT N'Running on database: ' + DB_NAME();
BEGIN TRANSACTION;
EXEC(N'/* ---------- Items: raw materials, packaging, finished goods ---------- */
CREATE TABLE dbo.Items (
    Id          INT IDENTITY(1,1) CONSTRAINT PK_Items PRIMARY KEY,
    Code        NVARCHAR(30)   NOT NULL CONSTRAINT UQ_Items_Code UNIQUE,
    Name        NVARCHAR(200)  NOT NULL,
    Kind        NVARCHAR(20)   NOT NULL,   -- RawMaterial | Packaging | FinishedGood
    Unit        NVARCHAR(5)    NOT NULL,   -- g | pcs (fixed per item)
    UnitLabel   NVARCHAR(30)   NULL,      -- name typed by the owner for a pieces item (bottle, container...); display only
    TypeLabel   NVARCHAR(30)   NULL,      -- type name typed by the owner (display only); Kind still drives costing
    MinStock    DECIMAL(18,3)  NOT NULL CONSTRAINT DF_Items_MinStock DEFAULT 0,
    IsActive    BIT            NOT NULL CONSTRAINT DF_Items_IsActive DEFAULT 1,
    CreatedAt   DATETIME2(0)   NOT NULL CONSTRAINT DF_Items_CreatedAt DEFAULT SYSUTCDATETIME(),
    CONSTRAINT CK_Items_Kind CHECK (Kind IN (N''RawMaterial'', N''Packaging'', N''FinishedGood'')),
    CONSTRAINT CK_Items_Unit CHECK (Unit IN (N''g'', N''pcs'')),
    CONSTRAINT CK_Items_MinStock CHECK (MinStock >= 0)
);

/* ---------- Parties: customers and suppliers ---------- */
CREATE TABLE dbo.Parties (
    Id        INT IDENTITY(1,1) CONSTRAINT PK_Parties PRIMARY KEY,
    Name      NVARCHAR(200) NOT NULL,
    Type      NVARCHAR(10)  NOT NULL,   -- Customer | Supplier | Both
    Phone     NVARCHAR(30)  NULL,
    Address   NVARCHAR(300) NULL,
    Country   NVARCHAR(100) NULL,
    IsActive  BIT           NOT NULL CONSTRAINT DF_Parties_IsActive DEFAULT 1,
    CreatedAt DATETIME2(0)  NOT NULL CONSTRAINT DF_Parties_CreatedAt DEFAULT SYSUTCDATETIME(),
    CONSTRAINT CK_Parties_Type CHECK (Type IN (N''Customer'', N''Supplier'', N''Both''))
);

/* ---------- Invoices: Sale or Purchase (inventory purchase, not an expense) ---------- */
CREATE TABLE dbo.Invoices (
    Id          INT IDENTITY(1,1) CONSTRAINT PK_Invoices PRIMARY KEY,
    Number      NVARCHAR(30)  NOT NULL CONSTRAINT UQ_Invoices_Number UNIQUE,
    Type        NVARCHAR(10)  NOT NULL,   -- Sale | Purchase
    PartyId     INT           NOT NULL CONSTRAINT FK_Invoices_Parties REFERENCES dbo.Parties(Id),
    InvoiceDate DATE          NOT NULL,
    Status      NVARCHAR(10)  NOT NULL CONSTRAINT DF_Invoices_Status DEFAULT N''Draft'', -- Draft | Posted | Cancelled
    Currency    NVARCHAR(3)   NOT NULL CONSTRAINT DF_Invoices_Currency DEFAULT N''AED'',
    Notes       NVARCHAR(500) NULL,
    CreatedAt   DATETIME2(0)  NOT NULL CONSTRAINT DF_Invoices_CreatedAt DEFAULT SYSUTCDATETIME(),
    PaidBasisConfirmed BIT NOT NULL CONSTRAINT DF_Invoices_PaidBasisConfirmed DEFAULT 0,
    CONSTRAINT CK_Invoices_Type   CHECK (Type IN (N''Sale'', N''Purchase'')),
    CONSTRAINT CK_Invoices_Status CHECK (Status IN (N''Draft'', N''Posted'', N''Cancelled''))
);
CREATE INDEX IX_Invoices_Party_Date ON dbo.Invoices (PartyId, InvoiceDate);

CREATE TABLE dbo.InvoiceLines (
    Id         INT IDENTITY(1,1) CONSTRAINT PK_InvoiceLines PRIMARY KEY,
    InvoiceId  INT           NOT NULL CONSTRAINT FK_InvoiceLines_Invoices REFERENCES dbo.Invoices(Id) ON DELETE CASCADE,
    ItemId     INT           NOT NULL CONSTRAINT FK_InvoiceLines_Items REFERENCES dbo.Items(Id),
    Quantity   DECIMAL(18,3) NOT NULL,
    UnitPrice  DECIMAL(18,8) NOT NULL,   -- per gram/piece; 8 decimals so a per-kg price (2.5 kg x 123.45) converts exactly
    LineTotal  AS (CONVERT(DECIMAL(18,2), Quantity * UnitPrice)) PERSISTED,
    CONSTRAINT CK_InvoiceLines_Qty   CHECK (Quantity > 0),
    CONSTRAINT CK_InvoiceLines_Price CHECK (UnitPrice >= 0)
);
CREATE INDEX IX_InvoiceLines_Invoice ON dbo.InvoiceLines (InvoiceId);

/* ---------- StockMovements: the only source of stock balance ----------
   In / Out: Quantity > 0.  Adjustment: Quantity may be positive or negative (stock count).
   UnitCost: for FinishedGood In = recorded cost per unit (opening or recorded production cost,
   entered manually in v1). For Out with Source = Sale = recorded cost used for cost of goods sold.
   Raw-material purchase price is NOT automatically a finished-bottle cost. */
CREATE TABLE dbo.StockMovements (
    Id            BIGINT IDENTITY(1,1) CONSTRAINT PK_StockMovements PRIMARY KEY,
    ItemId        INT           NOT NULL CONSTRAINT FK_StockMovements_Items REFERENCES dbo.Items(Id),
    Type          NVARCHAR(12)  NOT NULL,   -- In | Out | Adjustment
    Source        NVARCHAR(20)  NOT NULL,   -- Purchase | Sale | OpeningBalance | RecordedProduction | StockCount | Other
    Quantity      DECIMAL(18,3) NOT NULL,
    UnitCost      DECIMAL(18,4) NULL,
    MovementDate  DATE          NOT NULL,
    InvoiceLineId INT           NULL CONSTRAINT FK_StockMovements_InvoiceLines REFERENCES dbo.InvoiceLines(Id),
    Note          NVARCHAR(300) NULL,
    CreatedAt     DATETIME2(0)  NOT NULL CONSTRAINT DF_StockMovements_CreatedAt DEFAULT SYSUTCDATETIME(),
    CONSTRAINT CK_StockMovements_Type   CHECK (Type IN (N''In'', N''Out'', N''Adjustment'')),
    CONSTRAINT CK_StockMovements_Source CHECK (Source IN (N''Purchase'', N''Sale'', N''OpeningBalance'', N''RecordedProduction'', N''StockCount'', N''Other'')),
    CONSTRAINT CK_StockMovements_Qty    CHECK ((Type = N''Adjustment'' AND Quantity <> 0) OR (Type IN (N''In'', N''Out'') AND Quantity > 0)),
    CONSTRAINT CK_StockMovements_Cost   CHECK (UnitCost IS NULL OR UnitCost >= 0)
);
CREATE INDEX IX_StockMovements_Item_Date ON dbo.StockMovements (ItemId, MovementDate);

/* ---------- Payments: money actually received or paid against invoices ---------- */
CREATE TABLE dbo.Payments (
    Id          INT IDENTITY(1,1) CONSTRAINT PK_Payments PRIMARY KEY,
    Direction   NVARCHAR(3)   NOT NULL,   -- In (from customer) | Out (to supplier)
    Amount      DECIMAL(18,2) NOT NULL,
    PaymentDate DATE          NOT NULL,
    Method      NVARCHAR(15)  NOT NULL CONSTRAINT DF_Payments_Method DEFAULT N''Cash'', -- Cash | BankTransfer | Other
    PartyId     INT           NOT NULL CONSTRAINT FK_Payments_Parties REFERENCES dbo.Parties(Id),
    InvoiceId   INT           NULL CONSTRAINT FK_Payments_Invoices REFERENCES dbo.Invoices(Id),
    Note        NVARCHAR(300) NULL,
    CancelledAt DATETIME2(0)  NULL,
    CancelReason NVARCHAR(300) NULL,
    CreatedAt   DATETIME2(0)  NOT NULL CONSTRAINT DF_Payments_CreatedAt DEFAULT SYSUTCDATETIME(),
    CONSTRAINT CK_Payments_Direction CHECK (Direction IN (N''In'', N''Out'')),
    CONSTRAINT CK_Payments_Amount    CHECK (Amount > 0),
    CONSTRAINT CK_Payments_Method    CHECK (Method IN (N''Cash'', N''BankTransfer'', N''Other''))
);
CREATE INDEX IX_Payments_Invoice ON dbo.Payments (InvoiceId);

/* ---------- Operating expenses (salaries, rent, electricity...). Assumed paid on ExpenseDate. ---------- */
CREATE TABLE dbo.ExpenseCategories (
    Id   INT IDENTITY(1,1) CONSTRAINT PK_ExpenseCategories PRIMARY KEY,
    Name NVARCHAR(100) NOT NULL CONSTRAINT UQ_ExpenseCategories_Name UNIQUE
);

CREATE TABLE dbo.Expenses (
    Id          INT IDENTITY(1,1) CONSTRAINT PK_Expenses PRIMARY KEY,
    CategoryId  INT           NOT NULL CONSTRAINT FK_Expenses_Categories REFERENCES dbo.ExpenseCategories(Id),
    ExpenseDate DATE          NOT NULL,
    Amount      DECIMAL(18,2) NOT NULL,
    Currency    NVARCHAR(3)   NOT NULL CONSTRAINT DF_Expenses_Currency DEFAULT N''AED'',
    Description NVARCHAR(300) NULL,
    CancelledAt DATETIME2(0)  NULL,
    CancelReason NVARCHAR(300) NULL,
    ReplacesExpenseId INT      NULL,
    CreatedAt   DATETIME2(0)  NOT NULL CONSTRAINT DF_Expenses_CreatedAt DEFAULT SYSUTCDATETIME(),
    CONSTRAINT CK_Expenses_Amount CHECK (Amount > 0)
);
CREATE INDEX IX_Expenses_Date ON dbo.Expenses (ExpenseDate);');
EXEC(N'INSERT INTO dbo.ExpenseCategories (Name) VALUES (N''Salaries''), (N''Rent''), (N''Electricity''), (N''Other'');');
EXEC(N'/* Current stock per item, computed from movements only. */
CREATE VIEW dbo.vw_ItemStockBalance AS
SELECT i.Id AS ItemId, i.Code, i.Name, i.Kind, i.Unit, i.MinStock,
       ISNULL(SUM(CASE WHEN m.Type = N''Out'' THEN -m.Quantity ELSE m.Quantity END), 0) AS Balance,
       CASE WHEN ISNULL(SUM(CASE WHEN m.Type = N''Out'' THEN -m.Quantity ELSE m.Quantity END), 0) < i.MinStock
            THEN 1 ELSE 0 END AS IsLow
FROM dbo.Items i
LEFT JOIN dbo.StockMovements m ON m.ItemId = i.Id
WHERE i.IsActive = 1
GROUP BY i.Id, i.Code, i.Name, i.Kind, i.Unit, i.MinStock;');
EXEC(N'/* Total, paid and outstanding per posted invoice. */
CREATE VIEW dbo.vw_InvoiceBalances AS
SELECT inv.Id AS InvoiceId, inv.Number, inv.Type, inv.PartyId, inv.InvoiceDate,
       ISNULL(t.Total, 0) AS Total,
       ISNULL(p.Paid, 0)  AS Paid,
       ISNULL(t.Total, 0) - ISNULL(p.Paid, 0) AS Outstanding
FROM dbo.Invoices inv
LEFT JOIN (SELECT InvoiceId, SUM(LineTotal) AS Total FROM dbo.InvoiceLines GROUP BY InvoiceId) t ON t.InvoiceId = inv.Id
LEFT JOIN (SELECT InvoiceId, SUM(Amount) AS Paid FROM dbo.Payments WHERE InvoiceId IS NOT NULL GROUP BY InvoiceId) p ON p.InvoiceId = inv.Id
WHERE inv.Status = N''Posted'';');
EXEC(N'/* PRELIMINARY, SIMPLIFIED profit by month: sales revenue (invoice date)
   minus recorded cost of goods sold minus operating expenses.
   Excludes returns, discounts, taxes, extra manufacturing costs. Needs accountant review. */
CREATE VIEW dbo.vw_MonthlyProfitSimplified AS
WITH Rev AS (
    SELECT DATEFROMPARTS(YEAR(i.InvoiceDate), MONTH(i.InvoiceDate), 1) AS Mth, SUM(l.LineTotal) AS Revenue
    FROM dbo.Invoices i JOIN dbo.InvoiceLines l ON l.InvoiceId = i.Id
    WHERE i.Type = N''Sale'' AND i.Status = N''Posted''
    GROUP BY DATEFROMPARTS(YEAR(i.InvoiceDate), MONTH(i.InvoiceDate), 1)
), Cogs AS (
    SELECT DATEFROMPARTS(YEAR(MovementDate), MONTH(MovementDate), 1) AS Mth, SUM(Quantity * UnitCost) AS Cogs
    FROM dbo.StockMovements
    WHERE Type = N''Out'' AND Source = N''Sale'' AND UnitCost IS NOT NULL
    GROUP BY DATEFROMPARTS(YEAR(MovementDate), MONTH(MovementDate), 1)
), Expn AS (
    SELECT DATEFROMPARTS(YEAR(ExpenseDate), MONTH(ExpenseDate), 1) AS Mth, SUM(Amount) AS Expenses
    FROM dbo.Expenses
    WHERE CancelledAt IS NULL
    GROUP BY DATEFROMPARTS(YEAR(ExpenseDate), MONTH(ExpenseDate), 1)
), Months AS (
    SELECT Mth FROM Rev UNION SELECT Mth FROM Cogs UNION SELECT Mth FROM Expn
)
SELECT m.Mth AS [Month],
       ISNULL(r.Revenue, 0)  AS Revenue,
       ISNULL(c.Cogs, 0)     AS CostOfGoodsSold,
       ISNULL(e.Expenses, 0) AS Expenses,
       ISNULL(r.Revenue, 0) - ISNULL(c.Cogs, 0) - ISNULL(e.Expenses, 0) AS NetProfitPreliminary
FROM Months m
LEFT JOIN Rev r ON r.Mth = m.Mth
LEFT JOIN Cogs c ON c.Mth = m.Mth
LEFT JOIN Expn e ON e.Mth = m.Mth;');
EXEC(N'/* Actual money moved by month (payment date): customer payments in;
   supplier payments and operating expenses out. */
CREATE VIEW dbo.vw_MonthlyCash AS
WITH Moves AS (
    SELECT DATEFROMPARTS(YEAR(PaymentDate), MONTH(PaymentDate), 1) AS Mth,
           CASE WHEN Direction = N''In'' THEN Amount ELSE 0 END AS CashIn,
           CASE WHEN Direction = N''Out'' THEN Amount ELSE 0 END AS CashOut
    FROM dbo.Payments
    UNION ALL
    SELECT DATEFROMPARTS(YEAR(ExpenseDate), MONTH(ExpenseDate), 1), 0, Amount
    FROM dbo.Expenses
    WHERE CancelledAt IS NULL
)
SELECT Mth AS [Month], SUM(CashIn) AS CashIn, SUM(CashOut) AS CashOut, SUM(CashIn) - SUM(CashOut) AS NetCash
FROM Moves GROUP BY Mth;');
EXEC(N'IF OBJECT_ID(N''dbo.Users'', N''U'') IS NULL
BEGIN
    CREATE TABLE dbo.Users (
        Id             INT IDENTITY(1,1) CONSTRAINT PK_Users PRIMARY KEY,
        Username       NVARCHAR(60)  NOT NULL CONSTRAINT UQ_Users_Username UNIQUE,
        PasswordHash   NVARCHAR(200) NOT NULL,
        FailedLogins   INT           NOT NULL CONSTRAINT DF_Users_Failed DEFAULT 0,
        LockedUntilUtc DATETIME2(0)  NULL,
        CreatedAtUtc   DATETIME2(0)  NOT NULL CONSTRAINT DF_Users_Created DEFAULT SYSUTCDATETIME()
    );
END');
EXEC(N'IF OBJECT_ID(N''dbo.Prices'', N''U'') IS NULL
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
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N''IX_Prices_ItemId_IsActive'' AND object_id = OBJECT_ID(N''dbo.Prices''))
    EXEC(N''CREATE INDEX IX_Prices_ItemId_IsActive ON dbo.Prices (ItemId, IsActive)'');
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N''UX_Prices_ActiveItem'' AND object_id = OBJECT_ID(N''dbo.Prices''))
    EXEC(N''CREATE UNIQUE INDEX UX_Prices_ActiveItem ON dbo.Prices (ItemId) WHERE IsActive = 1 AND ItemId IS NOT NULL'');
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N''UX_Prices_ActiveName'' AND object_id = OBJECT_ID(N''dbo.Prices''))
    EXEC(N''CREATE UNIQUE INDEX UX_Prices_ActiveName ON dbo.Prices (Name) WHERE IsActive = 1'');');
EXEC(N'IF OBJECT_ID(N''dbo.AuditLog'', N''U'') IS NULL
    CREATE TABLE dbo.AuditLog
    (
        Id        BIGINT IDENTITY(1,1) NOT NULL CONSTRAINT PK_AuditLog PRIMARY KEY,
        AtUtc     DATETIME2(0) NOT NULL CONSTRAINT DF_AuditLog_AtUtc DEFAULT SYSUTCDATETIME(),
        Username  NVARCHAR(60)  NOT NULL,
        Action    NVARCHAR(30)  NOT NULL,
        Entity    NVARCHAR(30)  NOT NULL,
        EntityId  BIGINT NULL,
        Note      NVARCHAR(300) NULL,
        OldValues NVARCHAR(MAX) NULL
    );
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N''IX_AuditLog_AtUtc'' AND object_id = OBJECT_ID(N''dbo.AuditLog''))
    EXEC(N''CREATE INDEX IX_AuditLog_AtUtc ON dbo.AuditLog (AtUtc)'');');
COMMIT TRANSACTION;
DECLARE @tables INT = (SELECT COUNT(*) FROM sys.tables), @views INT = (SELECT COUNT(*) FROM sys.views);
PRINT N'Clean setup done. Tables: ' + CAST(@tables AS NVARCHAR(10)) + N' (expected 11), views: ' + CAST(@views AS NVARCHAR(10)) + N' (expected 4).';
