using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using PerfumeFactory.Data;
using PerfumeFactory.Business.Dtos;
using PerfumeFactory.Data.Entities;
using PerfumeFactory.Business.Services;

namespace PerfumeFactory.Tests;

public class PaymentsTests : IDisposable
{
    private readonly PaymentService _pay;
    private readonly SqliteConnection _conn; private readonly AppDbContext _db;
    private readonly ItemService _items; private readonly StockService _stock; private readonly InvoiceService _inv; private readonly ProfitService _profit;
    public PaymentsTests()
    {
        _conn = new SqliteConnection("DataSource=:memory:;Foreign Keys=True"); _conn.Open();
        _db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>().UseSqlite(_conn).Options); _db.Database.EnsureCreated();
        _items = new ItemService(_db, new StockService(_db, TestAudit.For(_db)), TestAudit.For(_db)); _stock = new StockService(_db, TestAudit.For(_db)); _inv = new InvoiceService(_db, _stock, TestAudit.For(_db)); _pay = new PaymentService(_db, TestAudit.For(_db)); _profit = new ProfitService(_db);
    }
    public void Dispose() { _db.Dispose(); _conn.Dispose(); }
    static readonly DateOnly D2 = DateOnly.FromDateTime(DateTime.Now), M0 = new(D2.Year, D2.Month, 1), M1 = M0.AddMonths(1).AddDays(-1);   // the opening stock is dated today, so use today

    private async Task<int> Item(decimal qty = 20, decimal? total = 500) => (await _items.CreateAsync(new CreateItemRequest { Code = "K" + Guid.NewGuid().ToString("N")[..4], Name = "k", Kind = ItemKind.RawMaterial, Unit = "pcs", UnitLabel = "كيلو", OpeningQuantity = qty, OpeningTotalCost = total })).Id;
    private Task<InvoiceResponse> Sale(string customer, int item, decimal q, decimal total, InvoicePaymentMode mode = InvoicePaymentMode.None, decimal? paid = null, int partyId = 0)
        => _inv.CreateAsync(new CreateInvoiceRequest { Type = InvoiceType.Sale, PartyId = partyId, PartyName = customer, InvoiceDate = D2, PaymentMode = mode, PaidAmount = paid,
            Lines = { new InvoiceLineRequest { ItemId = item, Quantity = q, UnitPrice = Math.Round(total / q, 8), ExpectedLineTotal = total } } });

    [Fact]
    public async Task Typed_name_creates_party_once_and_reuses_it_case_insensitively()
    {
        var it = await Item(100, 1000);
        var a = await Sale("  أحمد ", it, 1, 10); var b = await Sale("أحمد", it, 1, 10);
        var c = await Sale("Ali", it, 1, 10); var d = await Sale("ALI", it, 1, 10);
        Assert.Equal(a.PartyId, b.PartyId); Assert.Equal(c.PartyId, d.PartyId); Assert.NotEqual(a.PartyId, c.PartyId);
        Assert.Equal(2, await _db.Parties.CountAsync());
        Assert.All(_db.Parties, p => Assert.Equal(PartyType.Customer, p.Type));
        Assert.Null((await _db.Parties.FirstAsync()).Country);
        await Assert.ThrowsAsync<BusinessRuleException>(() => Sale("  ", it, 1, 10));
    }
    [Fact]
    public async Task Payment_amount_can_be_edited_within_the_invoice_total()
    {
        var it = await Item(); var inv = await Sale("C", it, 2, 100);   // total 100
        var r = await _pay.AddPaymentAsync(inv.Id, new AddPaymentRequest { Amount = 50, PaymentDate = D2 });
        var pid = r.Payments.Single().Id;
        r = await _pay.AddPaymentAsync(inv.Id, new AddPaymentRequest { Amount = 30, PaymentDate = D2 });
        Assert.Equal(80m, r.PaidRecorded); Assert.Equal(20m, r.Remaining); Assert.Equal(InvoicePaymentStatus.Partial, r.PaymentStatus);
        r = await _pay.UpdatePaymentAsync(pid, new AddPaymentRequest { Amount = 60, PaymentDate = D2, Note = "تاني" });
        Assert.Equal(90m, r.PaidRecorded); Assert.Equal(10m, r.Remaining); Assert.Equal(2, r.Payments.Count);
        Assert.Equal("تاني", r.Payments.Single(x => x.Id == pid).Note);
        await Assert.ThrowsAsync<BusinessRuleException>(() => _pay.UpdatePaymentAsync(pid, new AddPaymentRequest { Amount = 71, PaymentDate = D2 }));   // 71 + 30 > 100
        r = await _pay.UpdatePaymentAsync(pid, new AddPaymentRequest { Amount = 70, PaymentDate = D2 });
        Assert.Equal(0m, r.Remaining); Assert.Equal(InvoicePaymentStatus.Paid, r.PaymentStatus);
        await Assert.ThrowsAsync<BusinessRuleException>(() => _pay.UpdatePaymentAsync(pid, new AddPaymentRequest { Amount = 0, PaymentDate = D2 }));
        await _pay.CancelPaymentAsync(pid, "x");
        await Assert.ThrowsAsync<BusinessRuleException>(() => _pay.UpdatePaymentAsync(pid, new AddPaymentRequest { Amount = 10, PaymentDate = D2 }));   // cancelled
    }
    [Fact]
    public async Task Failed_invoice_does_not_leave_a_new_party()
    {
        var it = await Item(5, 50);
        await Assert.ThrowsAsync<BusinessRuleException>(() => Sale("New Buyer", it, 99, 10));   // not enough stock
        Assert.Equal(0, await _db.Parties.CountAsync()); Assert.Equal(0, await _db.Invoices.CountAsync());
    }
    [Fact]
    public async Task Invoice_with_no_recorded_payment_is_unpaid_with_the_whole_total_remaining()
    {
        var it = await Item();
        var r = await Sale("C", it, 2, 100);
        Assert.Equal(InvoicePaymentStatus.Unpaid, r.PaymentStatus); Assert.Equal(100m, r.Remaining); Assert.Equal(0m, r.PaidRecorded); Assert.Equal(0, await _db.Payments.CountAsync());
    }
    [Fact]
    public async Task Payment_modes_full_partial_none()
    {
        var it = await Item();
        var full = await Sale("C", it, 2, 100, InvoicePaymentMode.Full);
        Assert.Equal(InvoicePaymentStatus.Paid, full.PaymentStatus); Assert.Equal(100m, full.PaidRecorded); Assert.Equal(0m, full.Remaining);
        var part = await Sale("C", it, 2, 100, InvoicePaymentMode.Partial, 40);
        Assert.Equal(InvoicePaymentStatus.Partial, part.PaymentStatus); Assert.Equal(40m, part.PaidRecorded); Assert.Equal(60m, part.Remaining);
        var none = await Sale("C", it, 2, 100, InvoicePaymentMode.None);
        Assert.Equal(InvoicePaymentStatus.Unpaid, none.PaymentStatus); Assert.Equal(100m, none.Remaining);
        await Assert.ThrowsAsync<BusinessRuleException>(() => Sale("C", it, 2, 100, InvoicePaymentMode.Partial, 101));
        await Assert.ThrowsAsync<BusinessRuleException>(() => Sale("C", it, 2, 100, InvoicePaymentMode.Partial, null));
        var p = _db.Payments.First(); Assert.Equal(PaymentDirection.In, p.Direction);
    }
    [Fact]
    public async Task Recorded_payments_move_the_status_from_unpaid_to_partial_to_paid()
    {
        var it = await Item(); var inv = await Sale("C", it, 2, 100);
        Assert.Equal(InvoicePaymentStatus.Unpaid, inv.PaymentStatus);
        var r = await _pay.AddPaymentAsync(inv.Id, new AddPaymentRequest { Amount = 30, PaymentDate = D2 });
        Assert.Equal(30m, r.PaidRecorded); Assert.Equal(InvoicePaymentStatus.Partial, r.PaymentStatus); Assert.Equal(70m, r.Remaining);
        r = await _pay.AddPaymentAsync(inv.Id, new AddPaymentRequest { Amount = 20, PaymentDate = D2 });
        Assert.Equal(InvoicePaymentStatus.Partial, r.PaymentStatus); Assert.Equal(50m, r.Remaining);
        await Assert.ThrowsAsync<BusinessRuleException>(() => _pay.AddPaymentAsync(inv.Id, new AddPaymentRequest { Amount = 50.01m, PaymentDate = D2 }));   // cap
        r = await _pay.AddPaymentAsync(inv.Id, new AddPaymentRequest { Amount = 50, PaymentDate = D2 });
        Assert.Equal(InvoicePaymentStatus.Paid, r.PaymentStatus); Assert.Equal(0m, r.Remaining);
        var again = await _inv.GetAsync(inv.Id);
        Assert.Equal(InvoicePaymentStatus.Paid, again.PaymentStatus); Assert.Equal(0m, again.Remaining);
    }
    [Fact]
    public async Task Cancel_payment_once_trail_kept_and_invoice_cancel_blocked_until_then()
    {
        var it = await Item(); var inv = await Sale("C", it, 2, 100, InvoicePaymentMode.Full);
        await Assert.ThrowsAsync<BusinessRuleException>(() => _inv.CancelAsync(inv.Id));
        var pid = inv.Payments.Single().Id;
        var r = await _pay.CancelPaymentAsync(pid, "اتسجلت غلط");
        Assert.Equal(0m, r.PaidRecorded); Assert.Equal(InvoicePaymentStatus.Unpaid, r.PaymentStatus); Assert.Equal(100m, r.Remaining); Assert.True(r.Payments.Single().Cancelled); Assert.Equal(100m, r.Payments.Single().Amount);
        await Assert.ThrowsAsync<BusinessRuleException>(() => _pay.CancelPaymentAsync(pid, null));   // once only
        Assert.Equal(1, await _db.Payments.CountAsync());                                           // never deleted
        var c = await _inv.CancelAsync(inv.Id);
        Assert.Equal(InvoiceStatus.Cancelled, c.Status);
        await Assert.ThrowsAsync<BusinessRuleException>(() => _pay.AddPaymentAsync(inv.Id, new AddPaymentRequest { Amount = 1, PaymentDate = D2 }));
    }
    [Fact]
    public async Task Payments_do_not_change_profit()
    {
        var it = await Item(20, 500);
        await Sale("C", it, 20, 600, InvoicePaymentMode.None);
        var a = await _profit.GetAsync(M0, M1);
        var inv = await _db.Invoices.FirstAsync();
        await _pay.AddPaymentAsync(inv.Id, new AddPaymentRequest { Amount = 100, PaymentDate = D2 });
        var b = await _profit.GetAsync(M0, M1);
        Assert.Equal((100m, 600m, 500m), (a.Profit, a.Revenue, a.Cost)); Assert.Equal((a.Profit, a.Revenue, a.Cost), (b.Profit, b.Revenue, b.Cost));
    }
    [Fact]
    public async Task Waste_costs_net_but_stock_count_correction_does_not()
    {
        var it = await Item(20, 500);   // 25 per kg
        await _stock.CreateMovementAsync(new CreateMovementRequest { ItemId = it, Type = MovementType.Adjustment, Source = MovementSource.Other, Quantity = -4, MovementDate = D2, Note = "تالف" });
        await _stock.CreateMovementAsync(new CreateMovementRequest { ItemId = it, Type = MovementType.Adjustment, Source = MovementSource.StockCount, Quantity = -2, MovementDate = D2, Note = "جرد" });
        var r = await _profit.GetAsync(M0, M1);
        Assert.Equal(100m, r.WasteCost); Assert.Equal(0, r.WasteUnknown);   // only the 4 wasted kg at 25
        Assert.Equal(14m, (await _items.GetAsync(it)).Balance);
        // the count correction removed 2 kg from the pool at the average, so later sales still use 25
        await Sale("C", it, 14, 700);
        var r2 = await _profit.GetAsync(M0, M1);
        Assert.Equal((700m, 350m, 350m), (r2.Revenue, r2.Cost, r2.Profit));
    }
    [Fact]
    public async Task Waste_with_unknown_cost_is_counted_separately_not_as_zero()
    {
        var it = await Item(10, null);
        await _stock.CreateMovementAsync(new CreateMovementRequest { ItemId = it, Type = MovementType.Adjustment, Source = MovementSource.Other, Quantity = -1, MovementDate = D2 });
        var r = await _profit.GetAsync(M0, M1);
        Assert.Equal(0m, r.WasteCost); Assert.Equal(1, r.WasteUnknown);
    }

    [Fact]
    public async Task Cancelling_a_payment_puts_the_invoice_back_to_unpaid_and_the_whole_total_remaining()
    {
        var it = await Item(); var inv = await Sale("C2", it, 2, 100, InvoicePaymentMode.Partial, 40);
        Assert.Equal(60m, inv.Remaining); Assert.Equal(InvoicePaymentStatus.Partial, inv.PaymentStatus);
        var r = await _pay.CancelPaymentAsync(inv.Payments.Single().Id, "غلط");
        Assert.Equal(100m, r.Remaining); Assert.Equal(InvoicePaymentStatus.Unpaid, r.PaymentStatus); Assert.Equal(0m, r.PaidRecorded);
    }

    [Fact]
    public async Task Creating_an_invoice_with_no_payment_mode_given_records_nothing()
    {
        var it = await Item();
        var r = await _inv.CreateAsync(new CreateInvoiceRequest { Type = InvoiceType.Sale, PartyName = "C", InvoiceDate = D2,
            Lines = { new InvoiceLineRequest { ItemId = it, Quantity = 2, UnitPrice = 50, ExpectedLineTotal = 100 } } });
        Assert.Equal(InvoicePaymentStatus.Unpaid, r.PaymentStatus); Assert.Equal(100m, r.Remaining); Assert.Empty(r.Payments);
    }
    [Fact]
    public async Task Item_edit_decrease_is_atomic_with_the_edit()
    {
        var it = await Item(10, 100);
        // invalid edit (name too long is DTO-level; use bad reason) -> nothing reduced
        await Assert.ThrowsAsync<BusinessRuleException>(() => _items.UpdateAsync(it, new UpdateItemRequest { Name = "x", IsActive = true, DecreaseQuantity = 3 }));
        await Assert.ThrowsAsync<BusinessRuleException>(() => _items.UpdateAsync(it, new UpdateItemRequest { Name = "x", IsActive = true, DecreaseQuantity = 30, DecreaseReason = "Waste" }));   // more than stock
        await Assert.ThrowsAsync<BusinessRuleException>(() => _items.UpdateAsync(it, new UpdateItemRequest { Name = "x", IsActive = true, DecreaseQuantity = 3, DecreaseReason = "Waste", UnitLabel = "علبة" }));   // label locked after movement -> whole edit fails
        Assert.Equal(10m, await _stock.GetBalanceAsync(it));
        Assert.Equal("k", (await _db.Items.AsNoTracking().FirstAsync(i => i.Id == it)).Name);
        var ok = await _items.UpdateAsync(it, new UpdateItemRequest { Name = "y", IsActive = true, UnitLabel = "كيلو", DecreaseQuantity = 3, DecreaseReason = "Waste" });
        Assert.Equal(7m, await _stock.GetBalanceAsync(it));
        var r = await _profit.GetAsync(M0, M1);
        Assert.Equal(30m, r.WasteCost);
    }
}
