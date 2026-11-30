using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using PerfumeFactory.Data;
using PerfumeFactory.Business.Dtos;
using PerfumeFactory.Data.Entities;
using PerfumeFactory.Business.Services;

namespace PerfumeFactory.Tests;

public class AuditTests : IDisposable
{
    private readonly SqliteConnection _conn;
    private readonly AppDbContext _db;
    private readonly AuditService _audit;
    private readonly ItemService _items;
    private readonly PartyService _parties;
    private readonly StockService _stock;
    private readonly InvoiceService _inv;
    private readonly InvoiceDeletionService _del;

    public AuditTests()
    {
        _conn = new SqliteConnection("DataSource=:memory:;Foreign Keys=True");
        _conn.Open();
        _db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>().UseSqlite(_conn).Options);
        _db.Database.EnsureCreated();
        _audit = TestAudit.For(_db);
        _items = new ItemService(_db, new StockService(_db, _audit), _audit); _parties = new PartyService(_db, _audit);
        _stock = new StockService(_db, _audit); _inv = new InvoiceService(_db, _stock, _audit); _del = new InvoiceDeletionService(_db, _stock, _audit);
    }
    public void Dispose() { _db.Dispose(); _conn.Dispose(); }

    private async Task<(int item, int supplier, int customer)> Seed()
    {
        var i = await _items.CreateAsync(new CreateItemRequest { Code = "A", Name = "Oud", Kind = ItemKind.RawMaterial, Unit = "g" });
        var s = await _parties.CreateAsync(new PartyRequest { Name = "Supplier", Type = PartyType.Supplier });
        var c = await _parties.CreateAsync(new PartyRequest { Name = "Customer", Type = PartyType.Customer });
        return (i.Id, s.Id, c.Id);
    }

    private static CreateInvoiceRequest Req(InvoiceType t, int party, int item, decimal q, decimal p) => new()
    {
        Type = t, PartyId = party, InvoiceDate = new DateOnly(2026, 11, 1),
        Lines = new() { new InvoiceLineRequest { ItemId = item, Quantity = q, UnitPrice = p } }
    };

    [Fact]
    public async Task Deleting_an_invoice_keeps_what_it_looked_like()
    {
        var (item, supplier, _) = await Seed();
        var inv = await _inv.CreateAsync(Req(InvoiceType.Purchase, supplier, item, 100, 2));
        await _del.DeleteAsync(inv.Id);

        var row = await _db.AuditLogs.AsNoTracking().SingleAsync(a => a.Action == "Delete");
        Assert.Equal("Invoice", row.Entity);
        Assert.Equal(inv.Id, row.EntityId);
        Assert.Equal("system", row.Username);
        Assert.Contains(inv.Number, row.OldValues);
        Assert.Matches("\"Item\": \"A\"", row.OldValues);
    }

    [Fact]
    public async Task Edits_and_creates_are_recorded_with_the_old_values()
    {
        var (item, supplier, _) = await Seed();
        var inv = await _inv.CreateAsync(Req(InvoiceType.Purchase, supplier, item, 100, 2));
        await _inv.UpdateAsync(inv.Id, Req(InvoiceType.Purchase, supplier, item, 60, 3));

        var rows = await _db.AuditLogs.AsNoTracking().Where(a => a.Entity == "Invoice").OrderBy(a => a.Id).ToListAsync();
        Assert.Equal(new[] { "Create", "Update" }, rows.Select(r => r.Action).ToArray());
        Assert.Contains("100", rows[1].OldValues);   // the quantity before the edit
    }

    [Fact]
    public async Task A_used_item_is_logged_as_hidden_and_an_unused_one_as_deleted()
    {
        var (item, supplier, _) = await Seed();
        await _inv.CreateAsync(Req(InvoiceType.Purchase, supplier, item, 10, 2));
        var spare = await _items.CreateAsync(new CreateItemRequest { Code = "B", Name = "Spare", Kind = ItemKind.RawMaterial, Unit = "g" });
        await _items.DeleteAsync(item);
        await _items.DeleteAsync(spare.Id);

        var actions = await _db.AuditLogs.AsNoTracking().Where(a => a.Entity == "Item").OrderBy(a => a.Id).Select(a => a.Action).ToListAsync();
        Assert.Equal(new[] { "Hide", "Delete" }, actions);
    }

    [Fact]
    public async Task A_missing_audit_table_never_breaks_the_change_itself()
    {
        var (item, supplier, _) = await Seed();
        var inv = await _inv.CreateAsync(Req(InvoiceType.Purchase, supplier, item, 10, 2));
        await _db.Database.ExecuteSqlRawAsync("DROP TABLE AuditLog");

        await _del.DeleteAsync(inv.Id);                     // must still succeed

        Assert.Empty(await _db.Invoices.ToListAsync());
    }
}
