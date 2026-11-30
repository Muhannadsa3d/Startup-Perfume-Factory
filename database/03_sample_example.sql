/* OPTIONAL: loads the worked example from the proposal (illustrative numbers, AED).
   Expected: Revenue 60,000; CostOfGoodsSold 18,000; Expenses 25,000; NetProfitPreliminary 17,000.
   Cash: CashIn 40,000; CashOut 55,000; NetCash -15,000. Run only on a test database. */
USE PerfumeFactoryDb;
GO
INSERT INTO dbo.Items (Code, Name, Kind, Unit) VALUES
 (N'RM-OIL', N'Perfume oil', N'RawMaterial', N'g'),
 (N'PK-BTL50', N'Bottle 50 ml', N'Packaging', N'pcs'),
 (N'FG-OUD50', N'Oud Royal 50 ml', N'FinishedGood', N'pcs');
INSERT INTO dbo.Parties (Name, Type) VALUES (N'Example customer', N'Customer'), (N'Example supplier', N'Supplier');

-- Purchase of raw materials: 30,000 paid (inventory purchase, not an expense)
DECLARE @oil INT = (SELECT Id FROM dbo.Items WHERE Code = N'RM-OIL');
DECLARE @fg INT = (SELECT Id FROM dbo.Items WHERE Code = N'FG-OUD50');
DECLARE @cust INT = (SELECT Id FROM dbo.Parties WHERE Name = N'Example customer');
DECLARE @sup INT = (SELECT Id FROM dbo.Parties WHERE Name = N'Example supplier');

INSERT INTO dbo.Invoices (Number, Type, PartyId, InvoiceDate, Status) VALUES (N'PUR-0001', N'Purchase', @sup, '2026-11-02', N'Posted');
DECLARE @pur INT = SCOPE_IDENTITY();
INSERT INTO dbo.InvoiceLines (InvoiceId, ItemId, Quantity, UnitPrice) VALUES (@pur, @oil, 3000, 10);
INSERT INTO dbo.StockMovements (ItemId, Type, Source, Quantity, UnitCost, MovementDate) VALUES (@oil, N'In', N'Purchase', 3000, 10, '2026-11-02');
INSERT INTO dbo.Payments (Direction, Amount, PaymentDate, PartyId, InvoiceId) VALUES (N'Out', 30000, '2026-11-02', @sup, @pur);

-- Finished goods in stock with a manually recorded cost of 120 per bottle
INSERT INTO dbo.StockMovements (ItemId, Type, Source, Quantity, UnitCost, MovementDate, Note)
VALUES (@fg, N'In', N'OpeningBalance', 200, 120, '2026-11-01', N'Recorded cost, entered manually');

-- Sale: 150 bottles at 400 = 60,000; 40,000 collected
INSERT INTO dbo.Invoices (Number, Type, PartyId, InvoiceDate, Status) VALUES (N'SAL-0001', N'Sale', @cust, '2026-11-10', N'Posted');
DECLARE @sal INT = SCOPE_IDENTITY();
INSERT INTO dbo.InvoiceLines (InvoiceId, ItemId, Quantity, UnitPrice) VALUES (@sal, @fg, 150, 400);
DECLARE @line INT = SCOPE_IDENTITY();
INSERT INTO dbo.StockMovements (ItemId, Type, Source, Quantity, UnitCost, MovementDate, InvoiceLineId) VALUES (@fg, N'Out', N'Sale', 150, 120, '2026-11-10', @line);
INSERT INTO dbo.Payments (Direction, Amount, PaymentDate, PartyId, InvoiceId) VALUES (N'In', 40000, '2026-11-12', @cust, @sal);

-- Operating expenses: 15,000 + 8,000 + 2,000
INSERT INTO dbo.Expenses (CategoryId, ExpenseDate, Amount, Description)
SELECT Id, '2026-11-15', CASE Name WHEN N'Salaries' THEN 15000 WHEN N'Rent' THEN 8000 ELSE 2000 END, Name
FROM dbo.ExpenseCategories WHERE Name IN (N'Salaries', N'Rent', N'Electricity');
GO
SELECT * FROM dbo.vw_MonthlyProfitSimplified;
SELECT * FROM dbo.vw_MonthlyCash;
SELECT * FROM dbo.vw_InvoiceBalances;
SELECT * FROM dbo.vw_ItemStockBalance;
GO
