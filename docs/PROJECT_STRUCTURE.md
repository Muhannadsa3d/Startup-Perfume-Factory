# Project structure (proposal)

```
PerfumeFactory/
  PerfumeFactory.sln             (to create with dotnet new sln)
  database/
    01_schema.sql              creates PerfumeFactoryDb and the tables
    02_views.sql               stock, invoice balance, profit and cash views
    03_sample_example.sql      optional: loads the worked example from the proposal
  docs/
    DATABASE.md
    PROJECT_STRUCTURE.md
  src/
    PerfumeFactory.Api/        ASP.NET Core Web API
      Entities/                Enums.cs, Entities.cs
      Data/                    AppDbContext.cs
      Controllers/             (to write) ItemsController, StockMovementsController, ...
      Services/                (to write) StockService, InvoiceService, ReportService
      Dtos/                    (to write) request and response models
      Program.cs
      appsettings.json
  tests/
    PerfumeFactory.Tests/      (to write) xUnit tests
```

## Two ways to create the database (pick one)

A. SQL scripts: run 01_schema.sql, then 02_views.sql in SQL Server Management Studio. Then use EF Core only to read and write, without migrations.
B. EF Core migrations: `dotnet ef migrations add Initial` and `dotnet ef database update` create the tables from the entities. Then run only the view definitions from 02_views.sql.

Do not run both on the same database.

## Suggested build order

1. Phase 1: Items and StockMovements (ItemsController, StockMovementsController, StockService with the balance rule), low-stock and in/out report, xUnit tests.
2. Phase 2: Parties, Invoices, InvoiceLines, Payments.
3. Phase 3: Expenses, ExpenseCategories, profit and cash reports.
4. Phase 4: login and roles.

Controllers, services and tests are not written yet. The entities and AppDbContext here are a starting point and have not been compiled or run.
