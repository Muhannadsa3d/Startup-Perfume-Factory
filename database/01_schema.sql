/* PerfumeFactoryDb - SQL Server (T-SQL) schema, version 1 (proposal)
   Scope: inventory movements, sales/purchase invoices, payments, expenses,
   and a simplified preliminary profit report. Currency: AED (confirmed by the owner as base accounting currency).
   Not yet executed against a real SQL Server instance. */

IF DB_ID(N'PerfumeFactoryDb') IS NULL
    CREATE DATABASE PerfumeFactoryDb;
GO
USE PerfumeFactoryDb;
GO

/* ---------- Items: raw materials, packaging, finished goods ---------- */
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
    CONSTRAINT CK_Items_Kind CHECK (Kind IN (N'RawMaterial', N'Packaging', N'FinishedGood')),
    CONSTRAINT CK_Items_Unit CHECK (Unit IN (N'g', N'pcs')),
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
    CONSTRAINT CK_Parties_Type CHECK (Type IN (N'Customer', N'Supplier', N'Both'))
);

/* ---------- Invoices: Sale or Purchase (inventory purchase, not an expense) ---------- */
CREATE TABLE dbo.Invoices (
    Id          INT IDENTITY(1,1) CONSTRAINT PK_Invoices PRIMARY KEY,
    Number      NVARCHAR(30)  NOT NULL CONSTRAINT UQ_Invoices_Number UNIQUE,
    Type        NVARCHAR(10)  NOT NULL,   -- Sale | Purchase
    PartyId     INT           NOT NULL CONSTRAINT FK_Invoices_Parties REFERENCES dbo.Parties(Id),
    InvoiceDate DATE          NOT NULL,
    Status      NVARCHAR(10)  NOT NULL CONSTRAINT DF_Invoices_Status DEFAULT N'Draft', -- Draft | Posted | Cancelled
    Notes       NVARCHAR(500) NULL,
    CreatedAt   DATETIME2(0)  NOT NULL CONSTRAINT DF_Invoices_CreatedAt DEFAULT SYSUTCDATETIME(),
    PaidBasisConfirmed BIT NOT NULL CONSTRAINT DF_Invoices_PaidBasisConfirmed DEFAULT 0,
    CONSTRAINT CK_Invoices_Type   CHECK (Type IN (N'Sale', N'Purchase')),
    CONSTRAINT CK_Invoices_Status CHECK (Status IN (N'Draft', N'Posted', N'Cancelled'))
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
    CONSTRAINT CK_StockMovements_Type   CHECK (Type IN (N'In', N'Out', N'Adjustment')),
    CONSTRAINT CK_StockMovements_Source CHECK (Source IN (N'Purchase', N'Sale', N'OpeningBalance', N'RecordedProduction', N'StockCount', N'Other')),
    CONSTRAINT CK_StockMovements_Qty    CHECK ((Type = N'Adjustment' AND Quantity <> 0) OR (Type IN (N'In', N'Out') AND Quantity > 0)),
    CONSTRAINT CK_StockMovements_Cost   CHECK (UnitCost IS NULL OR UnitCost >= 0)
);
CREATE INDEX IX_StockMovements_Item_Date ON dbo.StockMovements (ItemId, MovementDate);

/* ---------- Payments: money actually received or paid against invoices ---------- */
CREATE TABLE dbo.Payments (
    Id          INT IDENTITY(1,1) CONSTRAINT PK_Payments PRIMARY KEY,
    Direction   NVARCHAR(3)   NOT NULL,   -- In (from customer) | Out (to supplier)
    Amount      DECIMAL(18,2) NOT NULL,
    PaymentDate DATE          NOT NULL,
    Method      NVARCHAR(15)  NOT NULL CONSTRAINT DF_Payments_Method DEFAULT N'Cash', -- Cash | BankTransfer | Other
    PartyId     INT           NOT NULL CONSTRAINT FK_Payments_Parties REFERENCES dbo.Parties(Id),
    InvoiceId   INT           NULL CONSTRAINT FK_Payments_Invoices REFERENCES dbo.Invoices(Id),
    Note        NVARCHAR(300) NULL,
    CancelledAt DATETIME2(0)  NULL,
    CancelReason NVARCHAR(300) NULL,
    CreatedAt   DATETIME2(0)  NOT NULL CONSTRAINT DF_Payments_CreatedAt DEFAULT SYSUTCDATETIME(),
    CONSTRAINT CK_Payments_Direction CHECK (Direction IN (N'In', N'Out')),
    CONSTRAINT CK_Payments_Amount    CHECK (Amount > 0),
    CONSTRAINT CK_Payments_Method    CHECK (Method IN (N'Cash', N'BankTransfer', N'Other'))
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
    Description NVARCHAR(300) NULL,
    CancelledAt DATETIME2(0)  NULL,
    CancelReason NVARCHAR(300) NULL,
    ReplacesExpenseId INT      NULL,
    CreatedAt   DATETIME2(0)  NOT NULL CONSTRAINT DF_Expenses_CreatedAt DEFAULT SYSUTCDATETIME(),
    CONSTRAINT CK_Expenses_Amount CHECK (Amount > 0)
);
CREATE INDEX IX_Expenses_Date ON dbo.Expenses (ExpenseDate);
GO

INSERT INTO dbo.ExpenseCategories (Name) VALUES (N'Salaries'), (N'Rent'), (N'Electricity'), (N'Other');
GO
