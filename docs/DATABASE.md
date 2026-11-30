# PerfumeFactoryDb: database design (proposal, version 1)

Database name: **PerfumeFactoryDb** (proposed). Engine: SQL Server (proposed; PostgreSQL would need small syntax changes). Currency: AED (confirmed by the owner as base accounting currency). Scope: accounts and inventory only. Production orders and formulas come in a later phase.

## Tables

| Table | Purpose | Key columns |
| --- | --- | --- |
| Items | Raw materials, packaging, finished goods | Code (unique), Name, Kind, Unit (g or pcs), MinStock, IsActive |
| Parties | Customers and suppliers | Name, Type, Phone, Address |
| Invoices | Sale or Purchase invoice header | Number (unique), Type, PartyId, InvoiceDate, Status |
| InvoiceLines | Invoice items | InvoiceId, ItemId, Quantity, UnitPrice, LineTotal (computed) |
| StockMovements | The only source of stock balance | ItemId, Type (In/Out/Adjustment), Source, Quantity, UnitCost, MovementDate, InvoiceLineId |
| Payments | Money actually received or paid | Direction (In/Out), Amount, PaymentDate, PartyId, InvoiceId |
| ExpenseCategories | Salaries, Rent, Electricity, Other | Name (unique) |
| Expenses | Operating expenses | CategoryId, ExpenseDate, Amount |

## Relationships

- Party 1 to many Invoices; Party 1 to many Payments
- Invoice 1 to many InvoiceLines; Invoice 1 to many Payments (a payment may be general, InvoiceId empty)
- Item 1 to many InvoiceLines; Item 1 to many StockMovements
- InvoiceLine 1 to many StockMovements (optional link: a sale line creates an Out movement)
- ExpenseCategory 1 to many Expenses

## Views (reports)

- vw_ItemStockBalance: balance per item from movements, and IsLow when under MinStock
- vw_InvoiceBalances: total, paid and outstanding per posted invoice
- vw_MonthlyProfitSimplified: preliminary profit by month
- vw_MonthlyCash: money in, money out and net cash by month

## Accounting rules built into the design

1. Stock balance is never stored. It is the sum of movements: In and Adjustment add, Out subtracts. Adjustment is a signed quantity (stock count).
2. Raw-material and packaging purchases are inventory purchases (Purchase invoices), not operating expenses. Expenses are salaries, rent, electricity and similar.
3. Finished goods enter stock with a manually recorded unit cost (opening balance or recorded production cost entered by the owner or accountant). Purchase price of raw materials is not turned into a bottle cost automatically in this version.
4. Cost of goods sold = Out movements with Source = Sale, Quantity x UnitCost. The app fills UnitCost on the Out movement (proposal: average of recorded costs).
5. Preliminary profit = sales revenue (invoice date) minus cost of goods sold minus expenses. It excludes returns, discounts, taxes and extra manufacturing costs. The accounting treatment needs an accountant before the report is treated as final.
6. Cash is reported by payment date: Payments In, Payments Out, and Expenses (assumed paid on the expense date). Unpaid invoices show up as outstanding, not as cash.

## Rules the application must enforce (the database does not)

- Reject an Out movement larger than the current balance.
- A Sale invoice needs a Customer or Both party; a Purchase invoice needs a Supplier or Both party.
- Posting an invoice creates its stock movements in one transaction.
- Do not edit a posted invoice; cancel it and enter a new one.

## Open question

Whether goods in and goods out mean ordinary domestic purchases and sales, or international import and export. This design assumes domestic only, in one currency. Import and export would add currency, exchange rate, customs and shipping costs.

## Users (login)
Table `dbo.Users` (Id, Username unique, PasswordHash, FailedLogins, LockedUntilUtc, CreatedAtUtc). Created by `database/04_users.sql` (safe to run on an existing database). Passwords are stored only as PBKDF2 hashes.


## Prices (script 11)
`dbo.Prices`: Id, Name, UnitLabel, ItemId (nullable FK to Items), UnitPrice DECIMAL(18,8) > 0, SetAt, IsActive. One active row per ItemId and one active row per Name (filtered unique indexes). A change adds a new active row and sets the old one IsActive = 0 (history). Selling price list only: no purchase or cost data reads it.


## Audit log (script 13)
`dbo.AuditLog`: Id (BIGINT identity), AtUtc, Username, Action (Create, Update, Delete, Hide, Cancel), Entity, EntityId (nullable), Note, OldValues (JSON of the record before the change). One index on AtUtc. Rows are written by the application after a change has been committed, in a separate save, so a missing table never blocks the change. There is no screen for it. It is read with SQL, for example `SELECT TOP 50 * FROM dbo.AuditLog ORDER BY Id DESC`.
