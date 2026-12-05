# Phase 1: items and stock (in / out / balance)

## What is in this package
New files in src/PerfumeFactory.Api:
- Controllers/ItemsController.cs, Controllers/StockController.cs (Controllers/HealthController.cs was sent earlier)
- Dtos/ItemDtos.cs, Dtos/StockDtos.cs
- Services/ItemService.cs, Services/StockService.cs, Services/Exceptions.cs
Replaced files: Data/AppDbContext.cs, Program.cs (registers the services and shows enums as text in Swagger).
Also: tests/PerfumeFactory.Tests (15 xUnit tests) and PerfumeFactory.sln.

## How to add it
1. Stop the app in Visual Studio and close Visual Studio.
2. Extract the ZIP. From its src\PerfumeFactory.Api folder copy only these into your own src\PerfumeFactory.Api folder: the folders Controllers, Dtos, Services, Data, and the file Program.cs. Choose Replace for AppDbContext.cs and Program.cs.
   Leave your own appsettings.json, PerfumeFactory.Api.csproj and Properties folder as they are.
3. Open the project again and press Ctrl+F5. Open /swagger on the address VS shows.
(Optional: put the tests folder and PerfumeFactory.sln next to src, open the .sln, then Test > Run All Tests.)

## Rules the code enforces
- Item code must be unique. Unit is "g" or "pcs" and cannot be changed later.
- Quantity for In and Out is more than 0. Adjustment may be positive or negative, not 0.
- Out or negative Adjustment that would make the balance negative is rejected (400), nothing is saved.
- Source must fit the type: In = Purchase, OpeningBalance, RecordedProduction, Other. Out = Sale, Other. Adjustment = StockCount, Other.
- Finished goods In needs UnitCost (recorded cost). Finished goods Out with Source Sale gets UnitCost = weighted average of recorded In costs (what you send is ignored). No recorded cost = rejected.
- Inactive items cannot move.

## Endpoints
- GET /api/Items (includeInactive, kind, lowOnly), GET /api/Items/{id}, POST /api/Items, PUT /api/Items/{id}
- POST /api/Stock/movements, GET /api/Stock/movements (itemId, from, to, take)
- GET /api/Stock/report?from=2026-11-01&to=2026-11-30 (opening, in, out, adjustments, closing per item)

## Test script in Swagger (use Try it out, then Execute)
Use item codes that are not already in your database. If you ran 03_sample_example.sql, RM-OIL, PK-BTL50 and FG-OUD50 already exist: use RM-TEST and FG-TEST instead.
1. POST /api/Items
   {"code":"RM-TEST","name":"Test oil","kind":"RawMaterial","unit":"g","minStock":500}
   Expect 201 with an id (assume 1 below, use the id you get).
2. POST /api/Stock/movements
   {"itemId":1,"type":"In","source":"Purchase","quantity":3000,"unitCost":10,"movementDate":"2026-11-25","note":"first purchase"}
   Expect balanceAfter 3000.
3. Same endpoint, {"itemId":1,"type":"Out","source":"Other","quantity":3500,"movementDate":"2026-11-25"}
   Expect 400: Not enough stock. Balance stays 3000.
4. {"itemId":1,"type":"Out","source":"Other","quantity":2800,"movementDate":"2026-11-25"}
   Expect balanceAfter 200. Then GET /api/Items?lowOnly=true lists RM-TEST (200 is under 500).
5. Finished goods: POST /api/Items {"code":"FG-TEST","name":"Test perfume 50 ml","kind":"FinishedGood","unit":"pcs","minStock":20}
   Then In: {"itemId":2,"type":"In","source":"OpeningBalance","quantity":200,"unitCost":120,"movementDate":"2026-11-25"}
   Then Out: {"itemId":2,"type":"Out","source":"Sale","quantity":150,"movementDate":"2026-11-25"}
   Expect unitCost 120 and balanceAfter 50.
6. GET /api/Stock/report?from=2026-11-01&to=2026-11-30

## Test data cleanup
There is no delete endpoint. These test rows live in your real PerfumeFactoryDb. To remove only the test items in SSMS:
USE PerfumeFactoryDb;
DELETE FROM dbo.StockMovements WHERE ItemId IN (SELECT Id FROM dbo.Items WHERE Code IN (N'RM-TEST', N'FG-TEST'));
DELETE FROM dbo.Items WHERE Code IN (N'RM-TEST', N'FG-TEST');

## Suppliers, customers, invoices and rankings (added)
- New screens: الفواتير (purchase and sale invoices), موردين وعملاء, الأكثر تعاملاً (top supplier/customer by AED value or invoice count in a chosen period).
- All invoice amounts are AED (confirmed by the owner). No currency or exchange-rate fields.
- Saving an invoice also records the stock movement (purchase = In, sale = Out) in one step. If any line fails (for example not enough stock), nothing is saved.
- Cancelling an invoice reverses its stock and removes it from the rankings. A purchase cannot be cancelled if its stock was already used.
- Suppliers and customers have a Country field (free text). Run database/05_party_country.sql once in SSMS before opening this version. It only adds one empty column. Do not run any other SQL file.
- Stock report layout is unchanged.
- Tested on SQLite (31 tests) and in a browser. Not yet run on the owner's SQL Server.
- Payments are not in the screens yet. An invoice that has a payment row (added by hand in SQL) cannot be cancelled, so no balance is left orphaned.
- Search (parties and items) is live as you type, ignores Arabic spelling variants (أ/إ/ا, ى/ي, ة/ه). With 1 or 2 letters it matches the START of a word (so "اح" gives names starting with اح); with 3 or more letters it matches anywhere. Stopped parties show only while searching.
- Large-data check (synthetic, SQLite on the build machine, not SQL Server): 5,000 items, 6,000 suppliers and customers, 120,000 invoices (360,000 lines) and about 378,000 stock movements. Stock report and rankings load in about 0.3 seconds. Totals matched an independent calculation exactly. The stock report no longer loads every movement into memory.

## v3.4
- Movement screen: Purchase/Sale now needs supplier/customer + unit price (AED) and creates an invoice (stock counted once). Other reasons stay direct movements.
- Quantity selector g/kg for gram items (stored in grams always); price is per gram or per kg, converted to per-gram (4 decimals) on save.
- Movement log shows invoice number + party. No new SQL.
- v3.4 also adds a "+ جديد" button beside the party select on the movement screen (adds and selects the new supplier/customer).
- v3.4 needs SQL scripts 05 and 06 (06: UnitPrice DECIMAL(18,4)->(18,8), transaction with preflight + before/after verification, backup first). Not run on real SQL Server. Input limits: price <= 1,000,000 with <= 8 decimals; quantity <= 999,999,999 with <= 3 decimals (rejected, not rounded).

- v3.4.2 (internal): 06 dependency preflight allows only LineTotal + CK_InvoiceLines_Qty/Price, found on a real SQL Server test copy. v3.4.1: scripts 05/06 replaced by fail-closed versions (guard THROWs before any change unless DB_NAME() is PerfumeFactoryDb; test copies in database/test/ require PerfumeFactoryDb_TEST). No USE statements, no GO. 00_reset_dev_only.sql removed from the package. Not run on a real SQL Server.

## v3.5
- Items search works like parties search (live, Arabic-normalised, word-start for 1-2 letters, anywhere for 3+). No "show inactive" box; inactive items show only while searching.
- Movement screen: pieces items show a fixed "قطعة" label (no kg); g items keep the g/kg select. Date resets to today when the tab opens unless edited.
- Purchase: the user types the TOTAL for the whole quantity (AED). The unit price is derived (8 decimals) with exact integer math. The invoice total is the invoice total only: there is no payment/settlement record, so it is NOT "amount paid". Sale keeps a unit price.
- Server check: optional ExpectedLineTotal on an invoice line. The server refuses (nothing saved) unless quantity x price rounds to exactly that (2 decimals). On SQL Server it also compares the stored computed column inside the transaction. The SQL Server part has not been run.
- Home: active items, low items, today's movements, and a month selector with purchases (In) and sales (Out) totals in AED, from posted invoices only (cancelled and old unpriced movements excluded). Not payments or collections.
- Invoice view shows unit price up to 8 decimals.
- Item unit name (UnitLabel, pieces items only): typed by the owner, settable only while the item has no movements. Legacy items with history keep "قطعة". No conversions.
- Item type name (TypeLabel) is display only. Kind still drives costing; the "finished product" checkbox sets Kind=FinishedGood and is locked after save. Old items keep their Kind name.
- appsettings.Development.json points to PerfumeFactoryDb_Test (VS F5); Production keeps PerfumeFactoryDb.
- Needs scripts 05, 06 (corrected), 07, 08, in that order. 07/08 and the server-side ExpectedLineTotal check are NOT run on SQL Server. 50 unit tests pass (SQLite).
