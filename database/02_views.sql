USE PerfumeFactoryDb;
GO

/* Current stock per item, computed from movements only. */
CREATE VIEW dbo.vw_ItemStockBalance AS
SELECT i.Id AS ItemId, i.Code, i.Name, i.Kind, i.Unit, i.MinStock,
       ISNULL(SUM(CASE WHEN m.Type = N'Out' THEN -m.Quantity ELSE m.Quantity END), 0) AS Balance,
       CASE WHEN ISNULL(SUM(CASE WHEN m.Type = N'Out' THEN -m.Quantity ELSE m.Quantity END), 0) < i.MinStock
            THEN 1 ELSE 0 END AS IsLow
FROM dbo.Items i
LEFT JOIN dbo.StockMovements m ON m.ItemId = i.Id
WHERE i.IsActive = 1
GROUP BY i.Id, i.Code, i.Name, i.Kind, i.Unit, i.MinStock;
GO

/* Total, paid and outstanding per posted invoice. */
CREATE VIEW dbo.vw_InvoiceBalances AS
SELECT inv.Id AS InvoiceId, inv.Number, inv.Type, inv.PartyId, inv.InvoiceDate,
       ISNULL(t.Total, 0) AS Total,
       ISNULL(p.Paid, 0)  AS Paid,
       ISNULL(t.Total, 0) - ISNULL(p.Paid, 0) AS Outstanding
FROM dbo.Invoices inv
LEFT JOIN (SELECT InvoiceId, SUM(LineTotal) AS Total FROM dbo.InvoiceLines GROUP BY InvoiceId) t ON t.InvoiceId = inv.Id
LEFT JOIN (SELECT InvoiceId, SUM(Amount) AS Paid FROM dbo.Payments WHERE InvoiceId IS NOT NULL GROUP BY InvoiceId) p ON p.InvoiceId = inv.Id
WHERE inv.Status = N'Posted';
GO

/* PRELIMINARY, SIMPLIFIED profit by month: sales revenue (invoice date)
   minus recorded cost of goods sold minus operating expenses.
   Excludes returns, discounts, taxes, extra manufacturing costs. Needs accountant review. */
CREATE VIEW dbo.vw_MonthlyProfitSimplified AS
WITH Rev AS (
    SELECT DATEFROMPARTS(YEAR(i.InvoiceDate), MONTH(i.InvoiceDate), 1) AS Mth, SUM(l.LineTotal) AS Revenue
    FROM dbo.Invoices i JOIN dbo.InvoiceLines l ON l.InvoiceId = i.Id
    WHERE i.Type = N'Sale' AND i.Status = N'Posted'
    GROUP BY DATEFROMPARTS(YEAR(i.InvoiceDate), MONTH(i.InvoiceDate), 1)
), Cogs AS (
    SELECT DATEFROMPARTS(YEAR(MovementDate), MONTH(MovementDate), 1) AS Mth, SUM(Quantity * UnitCost) AS Cogs
    FROM dbo.StockMovements
    WHERE Type = N'Out' AND Source = N'Sale' AND UnitCost IS NOT NULL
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
LEFT JOIN Expn e ON e.Mth = m.Mth;
GO

/* Actual money moved by month (payment date): customer payments in;
   supplier payments and operating expenses out. */
CREATE VIEW dbo.vw_MonthlyCash AS
WITH Moves AS (
    SELECT DATEFROMPARTS(YEAR(PaymentDate), MONTH(PaymentDate), 1) AS Mth,
           CASE WHEN Direction = N'In' THEN Amount ELSE 0 END AS CashIn,
           CASE WHEN Direction = N'Out' THEN Amount ELSE 0 END AS CashOut
    FROM dbo.Payments
    UNION ALL
    SELECT DATEFROMPARTS(YEAR(ExpenseDate), MONTH(ExpenseDate), 1), 0, Amount
    FROM dbo.Expenses
    WHERE CancelledAt IS NULL
)
SELECT Mth AS [Month], SUM(CashIn) AS CashIn, SUM(CashOut) AS CashOut, SUM(CashIn) - SUM(CashOut) AS NetCash
FROM Moves GROUP BY Mth;
GO
