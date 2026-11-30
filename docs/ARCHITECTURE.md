# Architecture notes

## Projects

- `PerfumeFactory.Data`: entities and `AppDbContext`. Knows nothing about the other projects.
- `PerfumeFactory.Business`: services and DTOs. References Data only. It has no dependency on ASP.NET; the current user name comes through the small `ICurrentUser` interface, which the Api project implements from the HTTP context.
- `PerfumeFactory.Api`: controllers, the UI in `wwwroot`, startup wiring (`Infrastructure/StartupExtensions.cs`), the file logger and the exception filter.

## Rules

- Controllers only translate HTTP to service calls. Errors are mapped in one place (`ApiExceptionFilter`): not found is 404, a broken business rule is 400, anything else is logged and returned as a generic 500.
- `StockService` owns the stock ledger and the moving-average cost. `InvoiceService` creates, edits and cancels invoices on top of it; `InvoiceDeletionService`, `PaymentService` and `PartyRankingService` handle deletion, payments and rankings. `ItemService`, `PartyService`, `PriceService` and `ExpenseService` are smaller services with their own checks.
- Services receive their dependencies through constructors.
- `AuditService` writes an `AuditLog` row after a change has been committed, in a separate save. If it fails, the change still stands and the failure is logged. It does not cover history from before it was added.
- Reports read from the same tables; there is no separate reporting store.

## Things left as they are

- No repository layer. Services use `AppDbContext` directly and some operations run one serializable transaction across services, so a repository abstraction would need a shared unit of work first.
- The DTOs double as the API contract.
- The UI is a single HTML file.
