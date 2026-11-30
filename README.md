# Startup Perfume Factory

A small web app for running a perfume factory's day-to-day books: raw materials and finished goods in stock, purchase and sales invoices, payments, expenses, and a simple profit report. It was built for a real small business (Oudia Perfumes) that starts with an empty database and runs on a free ASP.NET host, so it is kept deliberately small.

The interface is Arabic (right to left) and works on phones and desktop widths.

## Features

- Items (raw materials, packaging, finished goods) with a stock ledger: opening balance, purchases, sales and manual adjustments. Stock can not go negative.
- Suppliers and customers. Parties that are used on invoices are hidden instead of deleted.
- Purchase and sales invoices with line items. Purchases update the item cost using a moving average.
- Payments against invoices, with cancel.
- Expenses.
- A selling price list (separate from cost).
- Profit and item ranking reports.
- Audit trail: every edit, delete, hide and cancel is written to the `AuditLog` table (user, time, action, entity, and the old values as JSON). It is read with SQL; there is no screen for it.
- Daily log files in `logs/` for unexpected errors, failed logins and audit entries.
- Login with a one-time setup key for the first account.

## Tech

- ASP.NET Core 8 Web API, Entity Framework Core, SQL Server
- Plain HTML, CSS and JavaScript front end served from `wwwroot` (no build step)
- xUnit tests (run against SQLite in memory)

## Architecture

Three projects, each depending only on the one below it:

```
PerfumeFactory.Api        controllers, the single-page UI, startup, logging, exception filter
        |
PerfumeFactory.Business   services (stock, invoices, payments, expenses, prices, audit), DTOs
        |
PerfumeFactory.Data       EF Core entities and AppDbContext
```

There is no repository layer: the services use `AppDbContext` directly, which is already a unit of work, and several operations need one transaction across services. More detail is in `docs/ARCHITECTURE.md`.

```
src/PerfumeFactory.Api/        Controllers/, Infrastructure/, wwwroot/, Program.cs
src/PerfumeFactory.Business/   Services/, Dtos/
src/PerfumeFactory.Data/       Entities/, Data/
tests/PerfumeFactory.Tests/
database/                      numbered SQL scripts
deploy/                        helper scripts for a local Windows install
docs/                          database notes, architecture, Arabic setup guides (docs/ar)
```

## Running locally

Requirements: .NET 8 SDK and a SQL Server instance (LocalDB or Express is fine).

1. Create the database with the scripts in `database/`, in order (`01_schema.sql` through the highest number). `12_clean_setup_hosting.sql` is a single script that sets up an empty database for hosting.
2. Set the connection string, for example with user secrets or an environment variable:
   ```
   ConnectionStrings__Default="Server=(localdb)\MSSQLLocalDB;Database=PerfumeFactoryDb;Trusted_Connection=True;"
   ```
3. Run:
   ```
   dotnet run --project src/PerfumeFactory.Api
   ```
4. For the first account in Production mode, also set `Auth__SetupKey` (16+ characters); the key is used once to create the owner account.

Swagger is available in Development mode at `/swagger`.

## Tests

```
dotnet test
```

The tests cover stock rules, invoices, payments, expenses, prices, profit, auth and the audit trail. They use SQLite, so SQL Server specific behavior (the SQL scripts and views) is not covered by them.

## Deployment

The app has been deployed as a published folder to a free MonsterASP.NET site. The Arabic step-by-step guide is in `docs/ar/GO-LIVE-AR.md`. Production settings expect `ASPNETCORE_ENVIRONMENT=Production`, `ConnectionStrings__Default` and `Auth__SetupKey`, and HTTPS is enforced.

## Status

Working and in use for a single small business. Not a general ERP: there is no multi-company support, no tax handling and no automatic backups (see `deploy/backup.bat`). The front end is one HTML file and is the next thing that would be split up.

## Author

Muhannad Saad, +201151311340
