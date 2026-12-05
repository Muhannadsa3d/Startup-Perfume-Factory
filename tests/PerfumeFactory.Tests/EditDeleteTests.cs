using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using PerfumeFactory.Data;
using PerfumeFactory.Business.Dtos;
using PerfumeFactory.Data.Entities;
using PerfumeFactory.Business.Services;

namespace PerfumeFactory.Tests;

public class EditDeleteTests : IDisposable
{
    private readonly SqliteConnection _conn;
    private readonly AppDbContext _db;
    private readonly ItemService _items;
    private readonly PartyService _parties;
    private readonly StockService _stock;
    private readonly InvoiceService _inv;
    private readonly InvoiceDeletionService _del;
    private readonly PaymentService _pay;
    private readonly PartyRankingService _rank;
    private readonly ProfitService _profit;

    public EditDeleteTests()
    {
        _conn = new SqliteConnection("DataSource=:memory:;Foreign Keys=True");
        _conn.Open();
        _db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>().UseSqlite(_conn).Options);
        _db.Database.EnsureCreated();
        _items = new ItemService(_db, new StockService(_db, TestAudit.For(_db)), TestAudit.For(_db)); _parties = new PartyService(_db, TestAudit.For(_db)); _stock = new StockService(_db, TestAudit.For(_db));
        _inv = new InvoiceService(_db, _stock, TestAudit.For(_db)); _del = new InvoiceDeletionService(_db, _stock, TestAudit.For(_db)); _pay = new PaymentService(_db, TestAudit.For(_db)); _rank = new PartyRankingService(_db); _profit = new ProfitService(_db);
    }
    public void Dispose() { _db.Dispose(); _conn.Dispose(); }

    private Task<ItemResponse> Item(string code) => _items.CreateAsync(new CreateItemRequest { Code = code, Name = code, Kind = ItemKind.RawMaterial, Unit = "g" });
    private Task<PartyResponse> Party(string name, PartyType t) => _parties.CreateAsync(new PartyRequest { Name = name, Type = t });
    private CreateInvoiceRequest Req(InvoiceType t, int party, string date, params (int item, decimal q, decimal p)[] lines) => new()
    {
        Type = t, PartyId = party, InvoiceDate = DateOnly.Parse(date),
        Lines = lines.Select(l => new InvoiceLineRequest { ItemId = l.item, Quantity = l.q, UnitPrice = l.p }).ToList()
    };
    private Task<InvoiceResponse> Make(InvoiceType t, int party, string date, params (int item, decimal q, decimal p)[] lines) => _inv.CreateAsync(Req(t, party, date, lines));
    private Task<decimal> Bal(int item) => _stock.GetBalanceAsync(item);

    [Fact]
    public async Task Edit_purchase_replaces_stock_and_lines_in_one_step()
    {
        var a = await Item("A"); var b = await Item("B"); var s1 = await Party("S1", PartyType.Supplier); var s2 = await Party("S2", PartyType.Supplier);
        var p = await Make(InvoiceType.Purchase, s1.Id, "2026-11-01", (a.Id, 100, 2));
        var r = await _inv.UpdateAsync(p.Id, Req(InvoiceType.Purchase, s2.Id, "2026-11-02", (a.Id, 60, 3), (b.Id, 5, 10)));
        Assert.Equal(p.Number, r.Number);
        Assert.Equal(s2.Id, r.PartyId);
        Assert.Equal(60, await Bal(a.Id)); Assert.Equal(5, await Bal(b.Id));
        Assert.Equal(2, r.Lines.Count); Assert.Equal(230m, r.Total);
        Assert.Equal(2, await _db.StockMovements.CountAsync());
        Assert.Equal(2, await _db.InvoiceLines.CountAsync());
    }

    [Fact]
    public async Task Edit_sale_gives_back_old_stock_then_takes_new_and_refuses_too_much()
    {
        var a = await Item("A"); var s = await Party("S", PartyType.Supplier); var c = await Party("C", PartyType.Customer);
        await Make(InvoiceType.Purchase, s.Id, "2026-11-01", (a.Id, 100, 2));
        var sale = await Make(InvoiceType.Sale, c.Id, "2026-11-02", (a.Id, 30, 5));
        Assert.Equal(70, await Bal(a.Id));
        await _inv.UpdateAsync(sale.Id, Req(InvoiceType.Sale, c.Id, "2026-11-02", (a.Id, 90, 5)));
        Assert.Equal(10, await Bal(a.Id));
        var ex = await Assert.ThrowsAsync<BusinessRuleException>(() => _inv.UpdateAsync(sale.Id, Req(InvoiceType.Sale, c.Id, "2026-11-02", (a.Id, 101, 5))));
        Assert.Contains("Not enough stock", ex.Message);
        Assert.Equal(10, await Bal(a.Id));                       // nothing changed
        Assert.Equal(90, (await _inv.GetAsync(sale.Id)).Lines.Single().Quantity);
    }

    [Fact]
    public async Task Edit_purchase_is_refused_when_the_stock_was_already_sold()
    {
        var a = await Item("A"); var s = await Party("S", PartyType.Supplier); var c = await Party("C", PartyType.Customer);
        var p = await Make(InvoiceType.Purchase, s.Id, "2026-11-01", (a.Id, 100, 2));
        await Make(InvoiceType.Sale, c.Id, "2026-11-02", (a.Id, 80, 5));
        var ex = await Assert.ThrowsAsync<BusinessRuleException>(() => _inv.UpdateAsync(p.Id, Req(InvoiceType.Purchase, s.Id, "2026-11-01", (a.Id, 50, 2))));
        Assert.True(ex.Message.Contains("would be negative"), ex.Message);
        Assert.Equal(20, await Bal(a.Id));
        Assert.Equal(100, (await _inv.GetAsync(p.Id)).Lines.Single().Quantity);
    }

    [Fact]
    public async Task Edit_refuses_cancelled_type_change_and_total_below_recorded_payments()
    {
        var a = await Item("A"); var s = await Party("S", PartyType.Supplier);
        var p = await Make(InvoiceType.Purchase, s.Id, "2026-11-01", (a.Id, 10, 10));      // total 100
        await _pay.AddPaymentAsync(p.Id, new AddPaymentRequest { Amount = 60, PaymentDate = new DateOnly(2026, 11, 1) });
        await Assert.ThrowsAsync<BusinessRuleException>(() => _inv.UpdateAsync(p.Id, Req(InvoiceType.Purchase, s.Id, "2026-11-01", (a.Id, 5, 10))));   // 50 < 60 paid
        await Assert.ThrowsAsync<BusinessRuleException>(() => _inv.UpdateAsync(p.Id, Req(InvoiceType.Sale, s.Id, "2026-11-01", (a.Id, 10, 10))));
        var ok = await _inv.UpdateAsync(p.Id, Req(InvoiceType.Purchase, s.Id, "2026-11-01", (a.Id, 10, 20)));
        Assert.Equal(200m, ok.Total); Assert.Equal(60m, ok.PaidRecorded);                  // payments kept
        var q = await Make(InvoiceType.Purchase, s.Id, "2026-11-03", (a.Id, 1, 1));
        await _inv.CancelAsync(q.Id);
        await Assert.ThrowsAsync<BusinessRuleException>(() => _inv.UpdateAsync(q.Id, Req(InvoiceType.Purchase, s.Id, "2026-11-03", (a.Id, 2, 1))));
    }

    [Fact]
    public async Task Delete_purchase_removes_stock_payments_and_the_item_and_supplier_it_created()
    {
        var req = new CreateInvoiceRequest { Type = InvoiceType.Purchase, PartyName = "مورد جديد", InvoiceDate = new DateOnly(2026, 11, 1), PaymentMode = InvoicePaymentMode.Full,
            Lines = { new InvoiceLineRequest { NewItem = new NewItemRequest { Name = "صندل", UnitLabel = "كيلو" }, Quantity = 3, UnitPrice = 10 } } };
        var p = await _inv.CreateAsync(req);
        var pre = await _del.DeletePreviewAsync(p.Id);
        Assert.Equal(new[] { "صندل" }, pre.RemovedItems); Assert.Equal("مورد جديد", pre.RemovedParty); Assert.Equal(1, pre.PaymentsCount);
        await _del.DeleteAsync(p.Id);
        Assert.Empty(_db.Invoices); Assert.Empty(_db.InvoiceLines); Assert.Empty(_db.StockMovements); Assert.Empty(_db.Payments);
        Assert.Empty(_db.Items); Assert.Empty(_db.Parties);
        await Assert.ThrowsAsync<NotFoundException>(() => _inv.GetAsync(p.Id));
    }

    [Fact]
    public async Task Delete_purchase_keeps_an_old_item_and_a_supplier_with_other_invoices()
    {
        var a = await Item("A"); var s = await Party("S", PartyType.Supplier);
        await Make(InvoiceType.Purchase, s.Id, "2026-11-01", (a.Id, 10, 1));
        var p2 = await Make(InvoiceType.Purchase, s.Id, "2026-11-02", (a.Id, 5, 1));
        var res = await _del.DeleteAsync(p2.Id);
        Assert.Empty(res.RemovedItems); Assert.Null(res.RemovedParty);
        Assert.Equal(10, await Bal(a.Id)); Assert.Single(_db.Items); Assert.Single(_db.Parties); Assert.Single(_db.Invoices);
    }

    [Fact]
    public async Task Delete_purchase_is_refused_when_its_stock_was_sold_and_nothing_is_deleted()
    {
        var a = await Item("A"); var s = await Party("S", PartyType.Supplier); var c = await Party("C", PartyType.Customer);
        var p = await Make(InvoiceType.Purchase, s.Id, "2026-11-01", (a.Id, 100, 2));
        await Make(InvoiceType.Sale, c.Id, "2026-11-02", (a.Id, 80, 5));
        var pre = await _del.DeletePreviewAsync(p.Id);
        Assert.Equal("A", pre.Negative.Single().ItemCode); Assert.Equal(-80, pre.Negative.Single().BalanceAfter);
        var ex = await Assert.ThrowsAsync<BusinessRuleException>(() => _del.DeleteAsync(p.Id));
        Assert.Contains("would be negative", ex.Message);
        Assert.Equal(2, await _db.Invoices.CountAsync()); Assert.Equal(20, await Bal(a.Id));
    }

    [Fact]
    public async Task Delete_sale_returns_stock_and_drops_out_of_profit_and_ranking()
    {
        var a = await Item("A"); var s = await Party("S", PartyType.Supplier); var c = await Party("C", PartyType.Customer);
        await Make(InvoiceType.Purchase, s.Id, "2026-11-01", (a.Id, 100, 2));
        var sale = await Make(InvoiceType.Sale, c.Id, "2026-11-02", (a.Id, 10, 5));    // revenue 50, cost 20
        var before = await _profit.GetAsync(new DateOnly(2026, 11, 1), new DateOnly(2026, 11, 30));
        Assert.Equal(50m, before.Revenue); Assert.Equal(30m, before.Profit);
        await _del.DeleteAsync(sale.Id);
        Assert.Equal(100, await Bal(a.Id));
        var after = await _profit.GetAsync(new DateOnly(2026, 11, 1), new DateOnly(2026, 11, 30));
        Assert.Equal(0m, after.Revenue); Assert.Equal(0m, after.Profit);
        var rank = await _rank.RankingAsync(InvoiceType.Sale, new DateOnly(2026, 11, 1), new DateOnly(2026, 11, 30), "value", 10);
        Assert.Empty(rank.Rows);
        Assert.Single(_db.Parties.Where(x => x.Id == c.Id));      // a customer typed by hand is not removed with the sale
    }

    [Fact]
    public async Task A_deleted_party_leaves_the_ranking_but_its_invoices_and_profit_stay()
    {
        var a = await Item("A"); var s = await Party("S", PartyType.Supplier); var c = await Party("C", PartyType.Customer);
        await Make(InvoiceType.Purchase, s.Id, "2026-11-01", (a.Id, 100, 2));
        await Make(InvoiceType.Sale, c.Id, "2026-11-02", (a.Id, 10, 5));
        var from = new DateOnly(2026, 11, 1); var to = new DateOnly(2026, 11, 30);
        Assert.Single((await _rank.RankingAsync(InvoiceType.Sale, from, to, "value", 10)).Rows);

        var res = await _parties.DeleteAsync(c.Id);
        Assert.False(res.Removed);                       // it has invoices, so it is hidden, not removed
        var after = await _rank.RankingAsync(InvoiceType.Sale, from, to, "value", 10);
        Assert.Empty(after.Rows);
        Assert.Equal(50m, after.GrandTotalAed);          // the period total (dashboard card) still counts the hidden party's invoice
        Assert.Equal(1, await _db.Invoices.CountAsync(i => i.PartyId == c.Id));
        Assert.Equal(50m, (await _profit.GetAsync(from, to)).Revenue);
        Assert.Equal(90, await Bal(a.Id));
    }

    [Fact]
    public async Task Purchase_invoices_show_next_to_expenses_by_amount_without_changing_expenses_or_profit()
    {
        var a = await Item("A"); var s = await Party("S", PartyType.Supplier); var c = await Party("C", PartyType.Customer);
        var ex = new ExpenseService(_db, TestAudit.For(_db));
        var from = new DateOnly(2026, 11, 1); var to = new DateOnly(2026, 11, 30);
        await ex.CreateAsync(new ExpenseRequest { Category = "rent", Amount = 100, ExpenseDate = new DateOnly(2026, 11, 3) });
        var req = Req(InvoiceType.Purchase, s.Id, "2026-11-02", (a.Id, 10, 4.5m)); req.PaymentMode = InvoicePaymentMode.Partial; req.PaidAmount = 15;
        var p1 = await _inv.CreateAsync(req);
        var p2 = await Make(InvoiceType.Purchase, s.Id, "2026-11-04", (a.Id, 2, 10));
        await Make(InvoiceType.Purchase, s.Id, "2026-12-04", (a.Id, 1, 10));            // other month
        await Make(InvoiceType.Sale, c.Id, "2026-11-05", (a.Id, 3, 20));                // a sale is not a purchase
        var profitBefore = await _profit.GetAsync(from, to);
        var r = await ex.ListAsync(from, to);
        Assert.Equal(100m, r.Total);                                                    // expenses unchanged
        Assert.Equal(2, r.Purchases.Count); Assert.Equal(65m, r.PurchasesTotal);        // 45 + 20, counted once each
        Assert.Equal(15m, r.Purchases.Single(x => x.InvoiceId == p1.Id).Paid);
        await _inv.CancelAsync(p2.Id);
        Assert.Equal(45m, (await ex.ListAsync(from, to)).PurchasesTotal);               // a cancelled purchase drops out
        var profitAfter = await _profit.GetAsync(from, to);
        Assert.Equal(profitBefore.Revenue, profitAfter.Revenue);
    }

    private async Task<InvoiceResponse> MakeIn(string cur, InvoiceType t, int party, string date, params (int item, decimal q, decimal p)[] lines)
    { var r = Req(t, party, date, lines); r.Currency = cur; return await _inv.CreateAsync(r); }

    [Fact]
    public async Task Currency_defaults_to_AED_is_normalised_is_validated_and_kept_on_edit()
    {
        var a = await Item("A"); var s = await Party("S", PartyType.Supplier);
        Assert.Equal("AED", (await Make(InvoiceType.Purchase, s.Id, "2026-11-01", (a.Id, 10, 1))).Currency);
        var usd = await MakeIn(" usd ", InvoiceType.Purchase, s.Id, "2026-11-02", (a.Id, 10, 1));
        Assert.Equal("USD", usd.Currency);
        foreach (var bad in new[] { "US", "DOLLAR", "U$D", "12E" })
            await Assert.ThrowsAsync<BusinessRuleException>(() => MakeIn(bad, InvoiceType.Purchase, s.Id, "2026-11-03", (a.Id, 1, 1)));
        Assert.Equal(2, await _db.Invoices.CountAsync());                                   // refused ones saved nothing
        var edit = Req(InvoiceType.Purchase, s.Id, "2026-11-02", (a.Id, 12, 1)); edit.Currency = "EUR";   // an edit cannot change the currency
        var after = await _inv.UpdateAsync(usd.Id, edit);
        Assert.Equal("USD", after.Currency);
        Assert.Equal("USD", (await _inv.ListAsync(InvoiceType.Purchase, null, null, null, 50)).Single(x => x.Id == usd.Id).Currency);
    }

    [Fact]
    public async Task Totals_are_per_currency_and_profit_is_AED_only_with_no_conversion()
    {
        var a = await Item("A"); var s = await Party("S", PartyType.Supplier); var c = await Party("C", PartyType.Customer);
        var from = new DateOnly(2026, 11, 1); var to = new DateOnly(2026, 11, 30);
        await Make(InvoiceType.Purchase, s.Id, "2026-11-01", (a.Id, 100, 2));                    // AED cost 2 per unit
        await Make(InvoiceType.Sale, c.Id, "2026-11-02", (a.Id, 10, 5));                          // AED sale: revenue 50, cost 20
        var usdSale = await MakeIn("USD", InvoiceType.Sale, c.Id, "2026-11-03", (a.Id, 10, 7));  // USD sale: 70 USD
        var p = await _profit.GetAsync(from, to);
        Assert.Equal(50m, p.Revenue); Assert.Equal(20m, p.Cost); Assert.Equal(30m, p.Profit);   // the USD sale is not in AED profit
        Assert.Equal(1, p.OtherCurrencySales); Assert.Equal(1, p.KnownSales);
        Assert.Equal(80, await Bal(a.Id));                                                       // but its stock still went out

        var rk = await _rank.RankingAsync(InvoiceType.Sale, from, to, "value", 10);              // default currency AED
        Assert.Equal("AED", rk.Currency); Assert.Equal(50m, rk.GrandTotalAed); Assert.Single(rk.Rows);
        Assert.Equal(new[] { "AED", "USD" }, rk.Totals.Select(x => x.Currency).ToArray());
        Assert.Equal(70m, rk.Totals.Single(x => x.Currency == "USD").Total);
        var rku = await _rank.RankingAsync(InvoiceType.Sale, from, to, "value", 10, "usd");
        Assert.Equal(70m, rku.GrandTotalAed); Assert.Equal(70m, rku.Rows.Single().TotalAed);
    }

    [Fact]
    public async Task A_purchase_in_another_currency_makes_the_cost_unknown_not_converted()
    {
        var a = await Item("A"); var s = await Party("S", PartyType.Supplier); var c = await Party("C", PartyType.Customer);
        var from = new DateOnly(2026, 11, 1); var to = new DateOnly(2026, 11, 30);
        await MakeIn("USD", InvoiceType.Purchase, s.Id, "2026-11-01", (a.Id, 100, 2));           // bought in USD
        await Make(InvoiceType.Sale, c.Id, "2026-11-02", (a.Id, 10, 5));                          // sold in AED
        var p = await _profit.GetAsync(from, to);
        Assert.Equal(0m, p.Revenue); Assert.Equal(0m, p.Profit);                                 // never 2 USD treated as 2 AED
        Assert.Equal(1, p.UnknownSales); Assert.Equal(50m, p.UnknownRevenue);
        var m = await _db.StockMovements.SingleAsync(x => x.Source == MovementSource.Purchase);
        Assert.Null(m.UnitCost);
        var ex = new ExpenseService(_db, TestAudit.For(_db));
        await Make(InvoiceType.Purchase, s.Id, "2026-11-04", (a.Id, 5, 10));
        var r = await ex.ListAsync(from, to);
        Assert.Equal(50m, r.PurchasesTotal);                                                      // AED only
        Assert.Equal(new[] { "AED", "USD" }, r.PurchasesTotals.Select(x => x.Currency).ToArray());
        Assert.Equal(200m, r.PurchasesTotals.Single(x => x.Currency == "USD").Total);
    }

    [Fact]
    public async Task A_hidden_item_is_not_in_the_stock_report_but_its_movements_and_profit_stay()
    {
        var a = await Item("A"); var b = await Item("B"); var s = await Party("S", PartyType.Supplier); var c = await Party("C", PartyType.Customer);
        await Make(InvoiceType.Purchase, s.Id, "2026-11-01", (a.Id, 20, 2), (b.Id, 10, 3));
        await Make(InvoiceType.Sale, c.Id, "2026-11-02", (a.Id, 5, 10));
        var from = new DateOnly(2026, 11, 1); var to = new DateOnly(2026, 11, 30);
        Assert.Equal(2, (await _stock.ReportAsync(from, to)).Count);
        var profitBefore = await _profit.GetAsync(from, to);

        var res = await _items.DeleteAsync(a.Id);
        Assert.True(res.HiddenOnly);                     // it is used, so it is hidden, not removed
        var report = await _stock.ReportAsync(from, to);
        Assert.Equal(new[] { "B" }, report.Select(r => r.Code).ToArray());
        Assert.Equal(15, await Bal(a.Id));               // the ledger still has its movements
        var profitAfter = await _profit.GetAsync(from, to);
        Assert.Equal(profitBefore.Revenue, profitAfter.Revenue);
        Assert.Equal(profitBefore.Profit, profitAfter.Profit);
    }

    [Fact]
    public async Task Delete_cancelled_invoice_also_removes_its_cancel_movements()
    {
        var a = await Item("A"); var s = await Party("S", PartyType.Supplier);
        var p = await Make(InvoiceType.Purchase, s.Id, "2026-11-01", (a.Id, 10, 1));
        await _inv.CancelAsync(p.Id);
        Assert.Equal(2, await _db.StockMovements.CountAsync());
        await _del.DeleteAsync(p.Id);
        Assert.Empty(_db.StockMovements); Assert.Empty(_db.Invoices); Assert.Equal(0, await Bal(a.Id));
    }

    [Fact]
    public async Task Manual_movement_can_be_edited_and_deleted_but_not_below_zero_or_from_an_invoice()
    {
        var a = await Item("A"); var s = await Party("S", PartyType.Supplier);
        var m = await _stock.CreateMovementAsync(new CreateMovementRequest { ItemId = a.Id, Type = MovementType.In, Source = MovementSource.OpeningBalance, Quantity = 50, MovementDate = new DateOnly(2026, 11, 1) });
        var e = await _stock.UpdateMovementAsync(m.Id, new UpdateMovementRequest { Quantity = 70, MovementDate = new DateOnly(2026, 11, 2), Note = "تصحيح" });
        Assert.Equal(70, await Bal(a.Id)); Assert.Equal("تصحيح", e.Note);
        await _stock.CreateMovementAsync(new CreateMovementRequest { ItemId = a.Id, Type = MovementType.Out, Source = MovementSource.Other, Quantity = 60, MovementDate = new DateOnly(2026, 11, 3) });
        await Assert.ThrowsAsync<BusinessRuleException>(() => _stock.UpdateMovementAsync(e.Id, new UpdateMovementRequest { Quantity = 20, MovementDate = new DateOnly(2026, 11, 2) }));
        Assert.Equal(10, await Bal(a.Id));
        await Assert.ThrowsAsync<BusinessRuleException>(() => _stock.DeleteMovementAsync(e.Id));
        Assert.Equal(10, await Bal(a.Id));
        var inv = await Make(InvoiceType.Purchase, s.Id, "2026-11-04", (a.Id, 5, 1));
        var invMov = await _db.StockMovements.FirstAsync(x => x.InvoiceLineId != null);
        await Assert.ThrowsAsync<BusinessRuleException>(() => _stock.DeleteMovementAsync(invMov.Id));
        await Assert.ThrowsAsync<BusinessRuleException>(() => _stock.UpdateMovementAsync(invMov.Id, new UpdateMovementRequest { Quantity = 1, MovementDate = new DateOnly(2026, 11, 4) }));
        var list = await _stock.ListMovementsAsync(a.Id, null, null, 50);
        Assert.Equal(new[] { true, true, false }, list.OrderBy(x => x.Id).Select(x => x.Manual).ToArray());
        var outMov = list.First(x => x.Type == MovementType.Out);
        await _stock.DeleteMovementAsync(outMov.Id);
        Assert.Equal(75, await Bal(a.Id));
    }

    [Fact]
    public async Task Delete_party_removes_an_unused_one_and_hides_a_used_one_keeping_invoice_names()
    {
        var a = await Item("A"); var s = await Party("S", PartyType.Supplier); var free = await Party("Free", PartyType.Customer);
        var r1 = await _parties.DeleteAsync(free.Id);
        Assert.True(r1.Removed); Assert.Null(await _db.Parties.FindAsync(free.Id));
        var p = await Make(InvoiceType.Purchase, s.Id, "2026-11-01", (a.Id, 10, 1));
        var r2 = await _parties.DeleteAsync(s.Id);
        Assert.False(r2.Removed);
        Assert.Empty(await _parties.ListAsync(null, false));
        Assert.Equal("S", (await _inv.GetAsync(p.Id)).PartyName);                      // old invoice keeps the name
        var again = await _inv.CreateAsync(new CreateInvoiceRequest { Type = InvoiceType.Purchase, PartyName = "S", InvoiceDate = new DateOnly(2026, 11, 2), Lines = { new InvoiceLineRequest { ItemId = a.Id, Quantity = 1, UnitPrice = 1 } } });
        Assert.NotEqual(s.Id, again.PartyId);                                          // a deleted name can be used again as a new supplier
        Assert.Single(await _parties.ListAsync(null, false));
    }

    [Fact]
    public async Task Empty_database_edit_and_delete_are_not_found_not_a_crash()
    {
        await Assert.ThrowsAsync<NotFoundException>(() => _del.DeleteAsync(1));
        await Assert.ThrowsAsync<NotFoundException>(() => _del.DeletePreviewAsync(1));
        await Assert.ThrowsAsync<NotFoundException>(() => _inv.UpdateAsync(1, Req(InvoiceType.Purchase, 0, "2026-11-01", (1, 1, 1))));
        await Assert.ThrowsAsync<NotFoundException>(() => _stock.DeleteMovementAsync(1));
        await Assert.ThrowsAsync<NotFoundException>(() => _parties.DeleteAsync(1));
    }

    [Fact]
    public async Task Delete_item_without_invoices_removes_it_with_movements_and_prices()
    {
        var a = await _items.CreateAsync(new CreateItemRequest { Code = "A", Name = "A", Kind = ItemKind.RawMaterial, Unit = "g", OpeningQuantity = 20 });
        _db.Prices.Add(new Price { Name = "A", ItemId = a.Id, UnitPrice = 5 }); await _db.SaveChangesAsync();
        var pv = await _items.DeletePreviewAsync(a.Id);
        Assert.Equal(1, pv.MovementsCount); Assert.Equal(1, pv.PricesCount); Assert.Equal(0, pv.InvoiceLinesCount); Assert.False(pv.HiddenOnly); Assert.Equal(20, pv.Balance);
        await _items.DeleteAsync(a.Id);
        Assert.Empty(_db.Items); Assert.Empty(_db.StockMovements); Assert.Empty(_db.Prices);
    }

    [Fact]
    public async Task Delete_item_used_by_invoices_only_hides_it_and_keeps_invoices_stock_and_profit()
    {
        var a = await Item("A"); var s = await Party("S", PartyType.Supplier); var c = await Party("C", PartyType.Customer);
        await Make(InvoiceType.Purchase, s.Id, "2026-11-01", (a.Id, 100, 2));
        await Make(InvoiceType.Sale, c.Id, "2026-11-02", (a.Id, 10, 5));
        var pv = await _items.DeletePreviewAsync(a.Id);
        Assert.True(pv.HiddenOnly); Assert.Equal(2, pv.InvoiceLinesCount); Assert.Equal(2, pv.InvoicesCount); Assert.Equal(2, pv.MovementsCount);
        await _items.DeleteAsync(a.Id);
        Assert.False((await _db.Items.SingleAsync()).IsActive);
        Assert.Equal(2, await _db.StockMovements.CountAsync()); Assert.Equal(2, await _db.InvoiceLines.CountAsync());
        var profit = await _profit.GetAsync(new DateOnly(2026, 11, 1), new DateOnly(2026, 11, 30));
        Assert.Equal(50m, profit.Revenue); Assert.Equal(30m, profit.Profit);
        Assert.Equal("A", (await _inv.GetAsync(1)).Lines.Single().ItemName);
    }

    [Fact]
    public async Task Delete_item_on_empty_database_is_not_found()
    {
        await Assert.ThrowsAsync<NotFoundException>(() => _items.DeleteAsync(1));
        await Assert.ThrowsAsync<NotFoundException>(() => _items.DeletePreviewAsync(1));
    }
}
