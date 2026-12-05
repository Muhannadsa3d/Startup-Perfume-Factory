using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using PerfumeFactory.Data;
using PerfumeFactory.Business.Dtos;
using PerfumeFactory.Data.Entities;
using PerfumeFactory.Business.Services;

namespace PerfumeFactory.Tests;

public class InvoiceServiceTests : IDisposable
{
    private readonly SqliteConnection _conn;
    private readonly AppDbContext _db;
    private readonly ItemService _items;
    private readonly PartyService _parties;
    private readonly StockService _stock;
    private readonly InvoiceService _inv;
    private readonly PartyRankingService _rank;

    public InvoiceServiceTests()
    {
        _conn = new SqliteConnection("DataSource=:memory:;Foreign Keys=True");
        _conn.Open();
        _db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>().UseSqlite(_conn).Options);
        _db.Database.EnsureCreated();
        _items = new ItemService(_db, new StockService(_db, TestAudit.For(_db)), TestAudit.For(_db)); _parties = new PartyService(_db, TestAudit.For(_db)); _stock = new StockService(_db, TestAudit.For(_db));
        _inv = new InvoiceService(_db, _stock, TestAudit.For(_db)); _rank = new PartyRankingService(_db);
    }
    public void Dispose() { _db.Dispose(); _conn.Dispose(); }

    private Task<ItemResponse> Item(string code, ItemKind k = ItemKind.RawMaterial, string unit = "g") =>
        _items.CreateAsync(new CreateItemRequest { Code = code, Name = code, Kind = k, Unit = unit, UnitLabel = unit == "pcs" ? "قطعة" : null });
    private async Task<ItemResponse> LegacyPcs(string code)
    {   // an item created before the unit was typed: pieces, no name
        _db.Items.Add(new PerfumeFactory.Data.Entities.Item { Code = code, Name = code, Kind = ItemKind.Packaging, Unit = "pcs" });
        await _db.SaveChangesAsync();
        return await _items.GetAsync(_db.Items.Single(i => i.Code == code).Id);
    }
    [Fact]
    public async Task Purchase_without_supplier_uses_default_supplier_and_sale_still_needs_customer()
    {
        var item = await Item("NS1");
        var req = new CreateInvoiceRequest { Type = InvoiceType.Purchase, PartyId = 0, PartyName = "  ", InvoiceDate = new DateOnly(2026, 11, 1), Lines = { new InvoiceLineRequest { ItemId = item.Id, Quantity = 10, UnitPrice = 1 } } };
        var a = await _inv.CreateAsync(req);
        var b = await _inv.CreateAsync(req);
        Assert.Equal("بدون مورد", a.PartyName);
        Assert.Equal(a.PartyId, b.PartyId);
        Assert.Equal(1, await _db.Parties.CountAsync(p => p.Name == "بدون مورد"));
        var sale = new CreateInvoiceRequest { Type = InvoiceType.Sale, PartyId = 0, PartyName = "", InvoiceDate = new DateOnly(2026, 11, 2), Lines = { new InvoiceLineRequest { ItemId = item.Id, Quantity = 1, UnitPrice = 1 } } };
        await Assert.ThrowsAsync<BusinessRuleException>(() => _inv.CreateAsync(sale));
    }
    private Task<PartyResponse> Party(string name, PartyType t) => _parties.CreateAsync(new PartyRequest { Name = name, Type = t });
    private Task<InvoiceResponse> Make(InvoiceType t, int party, string date, params (int item, decimal q, decimal p)[] lines) =>
        _inv.CreateAsync(new CreateInvoiceRequest
        {
            Type = t, PartyId = party, InvoiceDate = DateOnly.Parse(date),
            Lines = lines.Select(l => new InvoiceLineRequest { ItemId = l.item, Quantity = l.q, UnitPrice = l.p }).ToList()
        });

    private Task<InvoiceResponse> WithTotal(int party, int item, decimal q, decimal p, decimal? expected) =>
        _inv.CreateAsync(new CreateInvoiceRequest
        {
            Type = InvoiceType.Purchase, PartyId = party, InvoiceDate = new DateOnly(2026, 11, 1),
            Lines = { new InvoiceLineRequest { ItemId = item, Quantity = q, UnitPrice = p, ExpectedLineTotal = expected } }
        });

    private CreateInvoiceRequest NewItemPurchase(string name, string? unit, decimal q = 5, decimal p = 40, string? code = null, string? type = null, int partyId = 0) =>
        new() { Type = InvoiceType.Purchase, PartyId = partyId, PartyName = partyId == 0 ? "مورد جديد" : null, InvoiceDate = new DateOnly(2026, 11, 1),
                Lines = { new InvoiceLineRequest { NewItem = new NewItemRequest { Name = name, UnitLabel = unit, Code = code, TypeLabel = type }, Quantity = q, UnitPrice = p } } };

    [Fact]
    public async Task Purchase_creates_a_typed_new_item_with_auto_code_and_stock_from_the_line_only()
    {
        var r = await _inv.CreateAsync(NewItemPurchase("  زيت   جديد ", "كيلو", 5, 40, type: "خامة"));
        var item = _db.Items.Single();
        Assert.Equal("IT-0001", item.Code);
        Assert.Equal("زيت جديد", item.Name);
        Assert.Equal("pcs", item.Unit); Assert.Equal("كيلو", item.UnitLabel); Assert.Equal("خامة", item.TypeLabel);
        Assert.Equal(item.Id, r.Lines.Single().ItemId);
        Assert.Equal(5m, await _stock.GetBalanceAsync(item.Id));
        Assert.Single(_db.StockMovements);            // no opening-balance movement
        Assert.Empty(_db.Prices);                     // not added to الأسعار
    }

    [Fact]
    public async Task Purchase_works_on_a_completely_empty_database_with_a_typed_new_item()
    {
        Assert.Empty(_db.Items); Assert.Empty(_db.Parties); Assert.Empty(_db.Invoices);
        var r = await _inv.CreateAsync(NewItemPurchase("أول صنف", "عبوة", 10, 25));
        Assert.Equal(1, _db.Items.Count()); Assert.Equal(1, _db.Parties.Count());
        Assert.Equal(10m, await _stock.GetBalanceAsync(_db.Items.Single().Id));
        Assert.Equal(250m, r.Total);
    }

    [Fact]
    public async Task Purchase_reuses_an_existing_name_case_insensitively_and_never_duplicates()
    {
        var first = await _inv.CreateAsync(NewItemPurchase("Rose Oil", "kg", 2, 10));
        var second = await _inv.CreateAsync(NewItemPurchase("  rose OIL ", "KG", 3, 10));
        Assert.Single(_db.Items);
        Assert.Equal(first.Lines.Single().ItemId, second.Lines.Single().ItemId);
        Assert.Equal(5m, await _stock.GetBalanceAsync(_db.Items.Single().Id));
        // second code is still free for the next different item
        await _inv.CreateAsync(NewItemPurchase("Musk", "kg"));
        Assert.Equal(new[] { "IT-0001", "IT-0002" }, _db.Items.OrderBy(i => i.Id).Select(i => i.Code).ToArray());
    }

    [Fact]
    public async Task Same_new_name_twice_on_one_invoice_creates_one_item()
    {
        var req = NewItemPurchase("Amber", "g", 1, 5);
        req.Lines.Add(new InvoiceLineRequest { NewItem = new NewItemRequest { Name = "amber", UnitLabel = "g" }, Quantity = 2, UnitPrice = 5 });
        await _inv.CreateAsync(req);
        Assert.Single(_db.Items);
        Assert.Equal(3m, await _stock.GetBalanceAsync(_db.Items.Single().Id));
    }

    [Fact]
    public async Task Existing_name_with_a_different_unit_or_inactive_is_refused_with_nothing_saved()
    {
        await _inv.CreateAsync(NewItemPurchase("Oud", "kg"));
        await Assert.ThrowsAsync<BusinessRuleException>(() => _inv.CreateAsync(NewItemPurchase("oud", "bottle")));
        var oud = _db.Items.Single(); oud.IsActive = false; await _db.SaveChangesAsync();
        await Assert.ThrowsAsync<BusinessRuleException>(() => _inv.CreateAsync(NewItemPurchase("Oud", "kg")));
        Assert.Single(_db.Invoices);
    }

    [Fact]
    public async Task New_item_needs_name_and_unit_and_a_free_custom_code()
    {
        // each request gets a fresh context in the real app, so clear the tracker between failed calls here
        foreach (var bad in new[] { NewItemPurchase("  ", "kg"), NewItemPurchase("X", null), NewItemPurchase("X", "  ") })
        { await Assert.ThrowsAsync<BusinessRuleException>(() => _inv.CreateAsync(bad)); _db.ChangeTracker.Clear(); }
        await _inv.CreateAsync(NewItemPurchase("Custom", "kg", code: "MY-1"));
        Assert.Equal("MY-1", _db.Items.Single().Code);
        _db.ChangeTracker.Clear();
        await Assert.ThrowsAsync<BusinessRuleException>(() => _inv.CreateAsync(NewItemPurchase("Other", "kg", code: "MY-1")));
        _db.ChangeTracker.Clear();
        Assert.Single(_db.Items);
    }

    [Fact]
    public async Task Failed_purchase_rolls_back_the_new_item_the_party_and_the_invoice()
    {
        var req = NewItemPurchase("Rollback", "kg", 1, 5);
        req.Lines.Add(new InvoiceLineRequest { ItemId = 9999, Quantity = 1, UnitPrice = 1 });   // unknown item on the second line
        await Assert.ThrowsAsync<NotFoundException>(() => _inv.CreateAsync(req));
        _db.ChangeTracker.Clear();
        Assert.Empty(_db.Items); Assert.Empty(_db.Invoices); Assert.Empty(_db.StockMovements);
    }

    [Fact]
    public async Task Sale_never_creates_an_item_and_an_unknown_item_is_not_found()
    {
        var cust = await Party("عميل", PartyType.Customer);
        var typed = new CreateInvoiceRequest { Type = InvoiceType.Sale, PartyId = cust.Id, InvoiceDate = new DateOnly(2026, 11, 2),
            Lines = { new InvoiceLineRequest { NewItem = new NewItemRequest { Name = "Ghost", UnitLabel = "kg" }, Quantity = 1, UnitPrice = 5 } } };
        await Assert.ThrowsAsync<NotFoundException>(() => _inv.CreateAsync(typed));
        await Assert.ThrowsAsync<NotFoundException>(() => Make(InvoiceType.Sale, cust.Id, "2026-11-02", (12345, 1, 5)));
        _db.ChangeTracker.Clear();
        Assert.Empty(_db.Items); Assert.Empty(_db.Invoices);
    }

    [Fact]
    public async Task Invoice_carries_the_party_phone_for_the_printout()
    {
        var item = await Item("PH1");
        var party = await _parties.CreateAsync(new PartyRequest { Name = "عميل الهاتف", Type = PartyType.Customer, Phone = "+971500000000", Address = "Sharjah, Industrial Area 4" });
        await _inv.CreateAsync(new CreateInvoiceRequest { Type = InvoiceType.Purchase, PartyId = 0, PartyName = "مورد", InvoiceDate = new DateOnly(2026, 11, 1), Lines = { new InvoiceLineRequest { ItemId = item.Id, Quantity = 10, UnitPrice = 1 } } });
        var sale = await _inv.CreateAsync(new CreateInvoiceRequest { Type = InvoiceType.Sale, PartyId = party.Id, InvoiceDate = new DateOnly(2026, 11, 2), Lines = { new InvoiceLineRequest { ItemId = item.Id, Quantity = 1, UnitPrice = 5 } } });
        Assert.Equal("+971500000000", sale.PartyPhone);
        Assert.Equal("Sharjah, Industrial Area 4", sale.PartyAddress);
        Assert.Equal("+971500000000", (await _inv.GetAsync(sale.Id)).PartyPhone);
    }

    [Theory]
    [InlineData("3000", "0.03333333", "100.00", true)]
    [InlineData("7", "14.28571429", "100.00", true)]
    [InlineData("1", "0.005", "0.01", true)]            // midpoint rounds away from zero
    [InlineData("1", "0.004", "0.01", false)]
    [InlineData("0.001", "0.5", "0.00", true)]
    [InlineData("999999999", "1000000", "999999999000000.00", true)]  // max quantity x max price
    [InlineData("3000", "0.03333333", "100.01", false)]
    [InlineData("3000", "0.03333333", "99.99", false)]
    [InlineData("3000", "0.03333333", "100.001", false)]   // more than 2 decimals
    [InlineData("333.333", "0.30000000", "100.00", true)]
    [InlineData("333.333", "0.30000001", "100.01", false)]
    public async Task Expected_line_total_is_enforced_by_server_with_no_side_effects(string q, string p, string expected, bool ok)
    {
        var sup = await Party("S", PartyType.Supplier); var it = await Item("RM-X");
        var qd = decimal.Parse(q, System.Globalization.CultureInfo.InvariantCulture);
        var pd = decimal.Parse(p, System.Globalization.CultureInfo.InvariantCulture);
        var ed = decimal.Parse(expected, System.Globalization.CultureInfo.InvariantCulture);
        if (ok)
        {
            var r = await WithTotal(sup.Id, it.Id, qd, pd, ed);
            Assert.Equal(ed, r.Total);
            Assert.Equal(1, _db.Invoices.Count());
        }
        else
        {
            await Assert.ThrowsAsync<BusinessRuleException>(() => WithTotal(sup.Id, it.Id, qd, pd, ed));
            Assert.Equal(0, _db.Invoices.Count());
            Assert.Equal(0, _db.InvoiceLines.Count());
            Assert.Equal(0, _db.StockMovements.Count());
        }
    }

    [Fact]
    public async Task Type_name_is_display_only_and_finished_good_costing_follows_the_checkbox_not_the_name()
    {
        var sup = await Party("S4", PartyType.Supplier); var cust = await Party("C4", PartyType.Customer);
        // owner types a free name but does NOT tick finished product: Kind stays non-finished, no cost rules
        var a = await _items.CreateAsync(new CreateItemRequest { Code = "TY-1", Name = "a", Kind = ItemKind.RawMaterial, Unit = "pcs", UnitLabel = "علبة", TypeLabel = "منتج جاهز" });
        Assert.Equal("منتج جاهز", a.TypeLabel); Assert.Equal(ItemKind.RawMaterial, a.Kind);
        await _stock.CreateMovementAsync(new CreateMovementRequest { ItemId = a.Id, Type = MovementType.In, Source = MovementSource.Other, Quantity = 3, MovementDate = new DateOnly(2026, 11, 1) }); // no cost needed
        // ticked: Kind FinishedGood, cost required for a direct In, average cost used on sale
        var b = await _items.CreateAsync(new CreateItemRequest { Code = "TY-2", Name = "b", Kind = ItemKind.FinishedGood, Unit = "pcs", UnitLabel = "زجاجة", TypeLabel = "عطر" });
        await Assert.ThrowsAsync<BusinessRuleException>(() => _stock.CreateMovementAsync(new CreateMovementRequest { ItemId = b.Id, Type = MovementType.In, Source = MovementSource.Other, Quantity = 3, MovementDate = new DateOnly(2026, 11, 1) }));
        await Make(InvoiceType.Purchase, sup.Id, "2026-11-01", (b.Id, 4m, 10m));
        await Make(InvoiceType.Sale, cust.Id, "2026-11-02", (b.Id, 1m, 30m));
        Assert.Equal(10m, _db.StockMovements.First(m => m.ItemId == b.Id && m.Source == MovementSource.Sale).UnitCost);
        // old item (no type name) still reports its Kind; renaming the type changes display only
        var old = await Item("TY-OLD", ItemKind.Packaging, "pcs");
        Assert.Null(old.TypeLabel); Assert.Equal(ItemKind.Packaging, old.Kind);
        var upd = await _items.UpdateAsync(old.Id, new UpdateItemRequest { Name = "x", MinStock = 0, IsActive = true, TypeLabel = "علبة هدايا" });
        Assert.Equal("علبة هدايا", upd.TypeLabel); Assert.Equal(ItemKind.Packaging, upd.Kind);
        await Assert.ThrowsAsync<BusinessRuleException>(() => _items.UpdateAsync(old.Id, new UpdateItemRequest { Name = "x", MinStock = 0, IsActive = true, TypeLabel = new string('x', 31) }));
    }

    [Fact]
    public async Task Unit_name_cannot_change_after_it_is_set_and_item_has_movements()
    {
        var sup = await Party("S3", PartyType.Supplier); var it = await Item("PK-L", ItemKind.Packaging, "pcs");
        await _inv.CreateAsync(new CreateInvoiceRequest { Type = InvoiceType.Purchase, PartyId = sup.Id, InvoiceDate = new DateOnly(2026, 11, 1),
            Lines = { new InvoiceLineRequest { ItemId = it.Id, Quantity = 10, UnitPrice = 2, UnitLabel = "عبوة" } } });
        var before = _db.Invoices.Count(); var mv = _db.StockMovements.Count();
        // different name through a new invoice: refused, nothing saved
        await Assert.ThrowsAsync<BusinessRuleException>(() => _inv.CreateAsync(new CreateInvoiceRequest { Type = InvoiceType.Purchase, PartyId = sup.Id, InvoiceDate = new DateOnly(2026, 11, 2),
            Lines = { new InvoiceLineRequest { ItemId = it.Id, Quantity = 1, UnitPrice = 2, UnitLabel = "إزازة" } } }));
        Assert.Equal(before, _db.Invoices.Count()); Assert.Equal(mv, _db.StockMovements.Count());
        // different name through a plain movement: refused
        await Assert.ThrowsAsync<BusinessRuleException>(() => _stock.CreateMovementAsync(new CreateMovementRequest { ItemId = it.Id, Type = MovementType.In, Source = MovementSource.Other, Quantity = 1, MovementDate = new DateOnly(2026, 11, 2), UnitLabel = "علبة" }));
        // different name through item edit: refused
        await Assert.ThrowsAsync<BusinessRuleException>(() => _items.UpdateAsync(it.Id, new UpdateItemRequest { Name = "x", MinStock = 0, IsActive = true, UnitLabel = "علبة" }));
        // clearing is also a change: refused
        await Assert.ThrowsAsync<BusinessRuleException>(() => _items.UpdateAsync(it.Id, new UpdateItemRequest { Name = "x", MinStock = 0, IsActive = true, UnitLabel = null }));
        Assert.Equal("عبوة", (await _items.GetAsync(it.Id)).UnitLabel);
        // legacy item: movements exist, no name yet. Naming it now would relabel its history, so it is refused.
        var legacy = await LegacyPcs("PK-OLD");
        await _stock.CreateMovementAsync(new CreateMovementRequest { ItemId = legacy.Id, Type = MovementType.In, Source = MovementSource.OpeningBalance, Quantity = 4, MovementDate = new DateOnly(2026, 11, 1) });
        await Assert.ThrowsAsync<BusinessRuleException>(() => _items.UpdateAsync(legacy.Id, new UpdateItemRequest { Name = "o", MinStock = 0, IsActive = true, UnitLabel = "عبوة" }));
        await Assert.ThrowsAsync<BusinessRuleException>(() => _stock.CreateMovementAsync(new CreateMovementRequest { ItemId = legacy.Id, Type = MovementType.In, Source = MovementSource.Other, Quantity = 1, MovementDate = new DateOnly(2026, 11, 2), UnitLabel = "عبوة" }));
        Assert.Null((await _items.GetAsync(legacy.Id)).UnitLabel); Assert.True((await _items.GetAsync(legacy.Id)).HasMovements);
        Assert.Equal(4, (await _items.GetAsync(legacy.Id)).Balance);
        // same name again is fine
        await _stock.CreateMovementAsync(new CreateMovementRequest { ItemId = it.Id, Type = MovementType.In, Source = MovementSource.Other, Quantity = 1, MovementDate = new DateOnly(2026, 11, 2), UnitLabel = "عبوة" });
        // an item with no movements can still be renamed
        var fresh = await Item("PK-N", ItemKind.Packaging, "pcs");
        await _items.UpdateAsync(fresh.Id, new UpdateItemRequest { Name = "n", MinStock = 0, IsActive = true, UnitLabel = "علبة" });
        var r = await _items.UpdateAsync(fresh.Id, new UpdateItemRequest { Name = "n", MinStock = 0, IsActive = true, UnitLabel = "كرتونة" });
        Assert.Equal("كرتونة", r.UnitLabel);
    }

    [Fact]
    public async Task Unit_label_is_saved_on_pieces_item_with_movement_and_refused_for_grams()
    {
        var sup = await Party("S2", PartyType.Supplier); var bottle = await Item("PK-B", ItemKind.Packaging, "pcs"); var oil = await Item("RM-G");
        var r = await _inv.CreateAsync(new CreateInvoiceRequest { Type = InvoiceType.Purchase, PartyId = sup.Id, InvoiceDate = new DateOnly(2026, 11, 1),
            Lines = { new InvoiceLineRequest { ItemId = bottle.Id, Quantity = 10, UnitPrice = 2, UnitLabel = "  إزازة   كبيرة " } } });
        Assert.Equal("إزازة كبيرة", r.Lines[0].UnitLabel);
        Assert.Equal("إزازة كبيرة", (await _items.GetAsync(bottle.Id)).UnitLabel);
        // grams item with a label: refused, nothing saved
        var before = _db.Invoices.Count();
        await Assert.ThrowsAsync<BusinessRuleException>(() => _inv.CreateAsync(new CreateInvoiceRequest { Type = InvoiceType.Purchase, PartyId = sup.Id, InvoiceDate = new DateOnly(2026, 11, 1),
            Lines = { new InvoiceLineRequest { ItemId = oil.Id, Quantity = 10, UnitPrice = 2, UnitLabel = "عبوة" } } }));
        Assert.Equal(before, _db.Invoices.Count());
        Assert.Null((await _items.GetAsync(oil.Id)).UnitLabel);
        // too long: refused before anything is saved
        await Assert.ThrowsAsync<BusinessRuleException>(() => _inv.CreateAsync(new CreateInvoiceRequest { Type = InvoiceType.Purchase, PartyId = sup.Id, InvoiceDate = new DateOnly(2026, 11, 1),
            Lines = { new InvoiceLineRequest { ItemId = bottle.Id, Quantity = 1, UnitPrice = 2, UnitLabel = new string('x', 31) } } }));
        Assert.Equal(before, _db.Invoices.Count());
        // item without any label keeps showing the default (null)
        var plain = await LegacyPcs("PK-P");
        Assert.Null(plain.UnitLabel);
        // plain movement with a label renames the pieces item, quantity unchanged
        await _stock.CreateMovementAsync(new CreateMovementRequest { ItemId = plain.Id, Type = MovementType.In, Source = MovementSource.OpeningBalance, Quantity = 5, MovementDate = new DateOnly(2026, 11, 1), UnitLabel = "عبوة" });
        var after = await _items.GetAsync(plain.Id);
        Assert.Equal("عبوة", after.UnitLabel); Assert.Equal("pcs", after.Unit); Assert.Equal(5, after.Balance);
    }

    [Fact]
    public async Task Purchase_adds_stock_and_links_supplier()
    {
        var oil = await Item("RM-OIL"); var s = await Party("Al Noor", PartyType.Supplier);
        var i = await Make(InvoiceType.Purchase, s.Id, "2026-11-10", (oil.Id, 1000, 0.5m), (oil.Id, 10, 2m));
        Assert.Equal("P-2026-0001", i.Number);
        Assert.Equal(520m, i.Total);
        Assert.Equal("Al Noor", i.PartyName);
        Assert.Equal(1010m, (await _items.GetAsync(oil.Id)).Balance);
        Assert.Equal(2, await _db.StockMovements.CountAsync(m => m.InvoiceLineId != null));
    }

    [Fact]
    public async Task Sale_removes_stock_and_numbers_continue()
    {
        var oil = await Item("RM-OIL"); var s = await Party("Sup", PartyType.Supplier); var c = await Party("Cust", PartyType.Customer);
        await Make(InvoiceType.Purchase, s.Id, "2026-11-10", (oil.Id, 500, 1));
        var a = await Make(InvoiceType.Sale, c.Id, "2026-11-11", (oil.Id, 100, 3));
        var b = await Make(InvoiceType.Sale, c.Id, "2026-11-12", (oil.Id, 50, 3));
        Assert.Equal("S-2026-0001", a.Number); Assert.Equal("S-2026-0002", b.Number);
        Assert.Equal(350m, (await _items.GetAsync(oil.Id)).Balance);
    }

    [Fact]
    public async Task Sale_with_not_enough_stock_saves_nothing()
    {
        var oil = await Item("RM-OIL"); var s = await Party("Sup", PartyType.Supplier); var c = await Party("Cust", PartyType.Customer);
        await Make(InvoiceType.Purchase, s.Id, "2026-11-10", (oil.Id, 100, 1));
        var ex = await Assert.ThrowsAsync<BusinessRuleException>(() => Make(InvoiceType.Sale, c.Id, "2026-11-11", (oil.Id, 60, 1), (oil.Id, 60, 1)));
        Assert.Contains("Not enough stock", ex.Message);
        Assert.Equal(1, await _db.Invoices.CountAsync());
        Assert.Equal(100m, (await _items.GetAsync(oil.Id)).Balance);
    }

    [Fact]
    public async Task Wrong_party_kind_is_rejected()
    {
        var oil = await Item("RM-OIL"); var s = await Party("Sup", PartyType.Supplier); var c = await Party("Cust", PartyType.Customer);
        await Assert.ThrowsAsync<BusinessRuleException>(() => Make(InvoiceType.Purchase, c.Id, "2026-11-10", (oil.Id, 1, 1)));
        await Assert.ThrowsAsync<BusinessRuleException>(() => Make(InvoiceType.Sale, s.Id, "2026-11-10", (oil.Id, 1, 1)));
        await Assert.ThrowsAsync<BusinessRuleException>(() => _inv.CreateAsync(new CreateInvoiceRequest { Type = InvoiceType.Purchase, PartyId = s.Id, InvoiceDate = new DateOnly(2026, 11, 1) }));
    }

    [Fact]
    public async Task Both_party_can_be_supplier_and_customer()
    {
        var oil = await Item("RM-OIL"); var p = await Party("Both Co", PartyType.Both);
        await Make(InvoiceType.Purchase, p.Id, "2026-11-10", (oil.Id, 10, 1));
        await Make(InvoiceType.Sale, p.Id, "2026-11-11", (oil.Id, 5, 1));
        Assert.Equal(2, (await _inv.ListAsync(null, p.Id, null, null, 50)).Count);
    }

    [Fact]
    public async Task Ranking_by_value_and_by_count_within_period()
    {
        var oil = await Item("RM-OIL");
        var a = await Party("A", PartyType.Supplier); var b = await Party("B", PartyType.Supplier);
        await Make(InvoiceType.Purchase, a.Id, "2026-10-05", (oil.Id, 1000, 1));      // outside the period
        await Make(InvoiceType.Purchase, a.Id, "2026-11-02", (oil.Id, 100, 1));       // A: 100
        await Make(InvoiceType.Purchase, b.Id, "2026-11-03", (oil.Id, 100, 5));       // B: 500
        await Make(InvoiceType.Purchase, b.Id, "2026-11-04", (oil.Id, 100, 0.5m));    // B: +50
        await Make(InvoiceType.Purchase, a.Id, "2026-11-05", (oil.Id, 100, 1));
        await Make(InvoiceType.Purchase, a.Id, "2026-11-06", (oil.Id, 100, 1));       // A: 3 invoices, 300

        var byValue = await _rank.RankingAsync(InvoiceType.Purchase, new(2026, 11, 1), new(2026, 11, 30), "value", 20);
        Assert.Equal(new[] { "B", "A" }, byValue.Rows.Select(r => r.Name));
        Assert.Equal(550m, byValue.Rows[0].TotalAed); Assert.Equal(2, byValue.Rows[0].InvoiceCount);
        Assert.Equal(850m, byValue.GrandTotalAed);

        var byCount = await _rank.RankingAsync(InvoiceType.Purchase, new(2026, 11, 1), new(2026, 11, 30), "count", 20);
        Assert.Equal(new[] { "A", "B" }, byCount.Rows.Select(r => r.Name));
        Assert.Equal(3, byCount.Rows[0].InvoiceCount); Assert.Equal(1, byCount.Rows[0].Rank);
    }

    [Fact]
    public async Task Ranking_keeps_suppliers_and_customers_apart()
    {
        var oil = await Item("RM-OIL"); var s = await Party("Sup", PartyType.Supplier); var c = await Party("Cust", PartyType.Customer);
        await Make(InvoiceType.Purchase, s.Id, "2026-11-02", (oil.Id, 100, 1));
        await Make(InvoiceType.Sale, c.Id, "2026-11-03", (oil.Id, 10, 4));
        var sales = await _rank.RankingAsync(InvoiceType.Sale, new(2026, 11, 1), new(2026, 11, 30), "value", 20);
        Assert.Single(sales.Rows); Assert.Equal("Cust", sales.Rows[0].Name); Assert.Equal(40m, sales.Rows[0].TotalAed);
        await Assert.ThrowsAsync<BusinessRuleException>(() => _rank.RankingAsync(InvoiceType.Sale, new(2026, 11, 30), new(2026, 11, 1), "value", 5));
        await Assert.ThrowsAsync<BusinessRuleException>(() => _rank.RankingAsync(InvoiceType.Sale, new(2026, 11, 1), new(2026, 11, 30), "x", 5));
    }

    [Fact]
    public async Task Cancel_reverses_stock_and_leaves_ranking()
    {
        var oil = await Item("RM-OIL"); var s = await Party("Sup", PartyType.Supplier); var c = await Party("Cust", PartyType.Customer);
        var p = await Make(InvoiceType.Purchase, s.Id, "2026-11-02", (oil.Id, 100, 1));
        var sale = await Make(InvoiceType.Sale, c.Id, "2026-11-03", (oil.Id, 40, 4));
        // purchase stock was partly sold: cancelling it would make stock negative
        await Assert.ThrowsAsync<BusinessRuleException>(() => _inv.CancelAsync(p.Id));
        var cancelled = await _inv.CancelAsync(sale.Id);
        Assert.Equal(InvoiceStatus.Cancelled, cancelled.Status);
        Assert.Equal(100m, (await _items.GetAsync(oil.Id)).Balance);
        await Assert.ThrowsAsync<BusinessRuleException>(() => _inv.CancelAsync(sale.Id));
        Assert.Empty((await _rank.RankingAsync(InvoiceType.Sale, new(2026, 1, 1), new(2026, 12, 31), "value", 5)).Rows);
        await _inv.CancelAsync(p.Id);
        Assert.Equal(0m, (await _items.GetAsync(oil.Id)).Balance);
    }

    [Fact]
    public async Task Finished_goods_sale_uses_recorded_cost_and_cancel_restores_it()
    {
        var fg = await Item("FG-1", ItemKind.FinishedGood, "pcs"); var c = await Party("Cust", PartyType.Customer);
        await _stock.CreateMovementAsync(new CreateMovementRequest { ItemId = fg.Id, Type = MovementType.In, Source = MovementSource.OpeningBalance, Quantity = 10, UnitCost = 30, MovementDate = new(2026, 11, 1) });
        var sale = await Make(InvoiceType.Sale, c.Id, "2026-11-02", (fg.Id, 4, 80));
        Assert.Equal(320m, sale.Total);
        Assert.Equal(30m, (await _db.StockMovements.SingleAsync(m => m.InvoiceLineId != null)).UnitCost);
        await _inv.CancelAsync(sale.Id);
        Assert.Equal(10m, (await _items.GetAsync(fg.Id)).Balance);
    }

    [Fact]
    public async Task Cancel_is_refused_when_payments_exist()
    {
        var oil = await Item("RM-OIL"); var c = await Party("Cust", PartyType.Both);
        var p = await Make(InvoiceType.Purchase, c.Id, "2026-11-02", (oil.Id, 100, 1));
        _db.Payments.Add(new Payment { Direction = PaymentDirection.Out, Amount = 50, PaymentDate = new(2026, 11, 3), PartyId = c.Id, InvoiceId = p.Id });
        await _db.SaveChangesAsync();
        var ex = await Assert.ThrowsAsync<BusinessRuleException>(() => _inv.CancelAsync(p.Id));
        Assert.Contains("payments", ex.Message);
        Assert.Equal(100m, (await _items.GetAsync(oil.Id)).Balance);
        Assert.Equal(InvoiceStatus.Posted, (await _inv.GetAsync(p.Id)).Status);
    }

    [Fact]
    public async Task Country_is_saved_edited_and_shown_in_ranking()
    {
        var oil = await Item("RM-OIL");
        var p = await _parties.CreateAsync(new PartyRequest { Name = "Gulf Co", Type = PartyType.Supplier, Country = "  Oman " });
        Assert.Equal("Oman", p.Country);
        var inv = await Make(InvoiceType.Purchase, p.Id, "2026-11-02", (oil.Id, 10, 1));
        Assert.Equal("Oman", inv.PartyCountry);
        var rank = await _rank.RankingAsync(InvoiceType.Purchase, new(2026, 11, 1), new(2026, 11, 30), "value", 5);
        Assert.Equal("Oman", rank.Rows[0].Country);
        var upd = await _parties.UpdateAsync(p.Id, new PartyRequest { Name = "Gulf Co", Type = PartyType.Supplier, Country = "" });
        Assert.Null(upd.Country);
    }

    [Fact]
    public async Task Movement_list_shows_invoice_and_party_and_stock_counts_once()
    {
        var oil = await Item("RM-OIL"); var s = await Party("Al Noor", PartyType.Supplier);
        var inv = await Make(InvoiceType.Purchase, s.Id, "2026-11-02", (oil.Id, 100, 2));
        await _stock.CreateMovementAsync(new CreateMovementRequest { ItemId = oil.Id, Type = MovementType.In, Source = MovementSource.OpeningBalance, Quantity = 5, MovementDate = new(2026, 11, 3) });
        var list = await _stock.ListMovementsAsync(oil.Id, null, null, 50);
        Assert.Equal(2, list.Count);
        var linked = list.Single(m => m.InvoiceNumber != null);
        Assert.Equal(inv.Number, linked.InvoiceNumber); Assert.Equal("Al Noor", linked.PartyName);
        Assert.Null(list.Single(m => m.InvoiceNumber == null).PartyName);
        Assert.NotNull(linked.UnitPrice); Assert.Equal(Math.Round(linked.Quantity * linked.UnitPrice!.Value, 2), linked.Total);
        Assert.Null(list.Single(m => m.InvoiceNumber == null).UnitPrice); Assert.Null(list.Single(m => m.InvoiceNumber == null).Total);
        Assert.Equal(105m, await _stock.GetBalanceAsync(oil.Id));
    }

    [Fact]
    public async Task Kilo_price_converted_to_gram_keeps_exact_total_ranking_and_cancel()
    {
        var oil = await Item("RM-OIL"); var s = await Party("Sup", PartyType.Supplier);
        // 2.5 kg at 123.45 AED/kg = 308.625 -> 308.63; per gram 0.12345 (needs more than 4 decimals)
        var a = await Make(InvoiceType.Purchase, s.Id, "2026-11-02", (oil.Id, 2500, 123.45m / 1000));
        // 7 g at 99.99 AED/kg = 0.69993 -> 0.70
        var b = await Make(InvoiceType.Purchase, s.Id, "2026-11-03", (oil.Id, 7, 99.99m / 1000));
        Assert.Equal(308.63m, a.Total); Assert.Equal(0.12345m, (await _inv.GetAsync(a.Id)).Lines[0].UnitPrice);
        Assert.Equal(0.70m, b.Total);
        var rk = await _rank.RankingAsync(InvoiceType.Purchase, new(2026, 11, 1), new(2026, 11, 30), "value", 5);
        Assert.Equal(309.33m, rk.Rows[0].TotalAed); Assert.Equal(2, rk.Rows[0].InvoiceCount);
        Assert.Equal(2507m, (await _items.GetAsync(oil.Id)).Balance);
        await _inv.CancelAsync(b.Id);
        rk = await _rank.RankingAsync(InvoiceType.Purchase, new(2026, 11, 1), new(2026, 11, 30), "value", 5);
        Assert.Equal(308.63m, rk.Rows[0].TotalAed); Assert.Equal(2500m, (await _items.GetAsync(oil.Id)).Balance);
    }

    [Fact]
    public async Task Price_and_quantity_limits_are_rejected_not_rounded()
    {
        var oil = await Item("RM-OIL"); var s = await Party("Sup", PartyType.Supplier);
        await Assert.ThrowsAsync<BusinessRuleException>(() => Make(InvoiceType.Purchase, s.Id, "2026-11-02", (oil.Id, 1, 0.123456789m)));
        await Assert.ThrowsAsync<BusinessRuleException>(() => Make(InvoiceType.Purchase, s.Id, "2026-11-02", (oil.Id, 1, 1_000_001m)));
        await Assert.ThrowsAsync<BusinessRuleException>(() => Make(InvoiceType.Purchase, s.Id, "2026-11-02", (oil.Id, 1.0005m, 1)));
        await Assert.ThrowsAsync<BusinessRuleException>(() => Make(InvoiceType.Purchase, s.Id, "2026-11-02", (oil.Id, 1_000_000_000m, 1)));
        Assert.Equal(0, await _db.Invoices.CountAsync());
        var ok = await Make(InvoiceType.Purchase, s.Id, "2026-11-02", (oil.Id, 999_999_999m, 1_000_000m));   // largest allowed line: 9.99e14 fits DECIMAL(18,2)
        Assert.Equal(999_999_999_000_000m, ok.Total);
    }

    [Fact]
    public async Task Party_rules()
    {
        await Party("X", PartyType.Supplier);
        await Assert.ThrowsAsync<BusinessRuleException>(() => Party("X", PartyType.Supplier));
        await Assert.ThrowsAsync<BusinessRuleException>(() => _parties.CreateAsync(new PartyRequest { Name = "  ", Type = PartyType.Customer }));
        var oil = await Item("RM-OIL"); var s = await Party("Sup", PartyType.Supplier);
        await Make(InvoiceType.Purchase, s.Id, "2026-11-02", (oil.Id, 1, 1));
        await Assert.ThrowsAsync<BusinessRuleException>(() => _parties.UpdateAsync(s.Id, new PartyRequest { Name = "Sup", Type = PartyType.Customer }));
        Assert.Equal(2, (await _parties.ListAsync(PartyType.Supplier, false)).Count);
    }

    [Fact]
    public async Task Typed_unit_is_required_stores_quantities_as_typed_and_rejects_finer_than_3_decimals()
    {
        await Assert.ThrowsAsync<BusinessRuleException>(() => _items.CreateAsync(new CreateItemRequest { Code = "U-0", Name = "u0", Kind = ItemKind.RawMaterial, Unit = "pcs", UnitLabel = "  " }));
        await Assert.ThrowsAsync<BusinessRuleException>(() => _items.CreateAsync(new CreateItemRequest { Code = "U-0", Name = "u0", Kind = ItemKind.RawMaterial, Unit = "pcs", MinStock = 0.0005m, UnitLabel = "كيلو" }));
        Assert.Empty(_db.Items.Where(i => i.Code == "U-0"));
        var kilo = await _items.CreateAsync(new CreateItemRequest { Code = "U-1", Name = "oil", Kind = ItemKind.RawMaterial, Unit = "pcs", UnitLabel = "كيلو" });
        Assert.Equal("كيلو", kilo.UnitLabel);
        await _stock.CreateMovementAsync(new CreateMovementRequest { ItemId = kilo.Id, Type = MovementType.In, Source = MovementSource.Other, Quantity = 2.5m, MovementDate = new DateOnly(2026, 11, 1) });
        Assert.Equal(2.5m, (await _items.GetAsync(kilo.Id)).Balance);   // 2.5 kilo stays 2.5, no x1000
        var moves = _db.StockMovements.Count();
        await Assert.ThrowsAsync<BusinessRuleException>(() => _stock.CreateMovementAsync(new CreateMovementRequest { ItemId = kilo.Id, Type = MovementType.In, Source = MovementSource.Other, Quantity = 0.0005m, MovementDate = new DateOnly(2026, 11, 1) }));
        Assert.Equal(moves, _db.StockMovements.Count());
        Assert.Equal(2.5m, (await _items.GetAsync(kilo.Id)).Balance);
        var bad = await _items.CreateAsync(new CreateItemRequest { Code = "U-2", Name = "b", Kind = ItemKind.RawMaterial, Unit = "pcs", UnitLabel = "عبوة" });
        await Assert.ThrowsAsync<BusinessRuleException>(() => _items.UpdateAsync(bad.Id, new UpdateItemRequest { Name = "b", MinStock = 1.2345m, IsActive = true, UnitLabel = "عبوة" }));
    }

    [Fact]
    public async Task Opening_quantity_is_saved_with_the_item_or_nothing_is_saved()
    {
        var a = await _items.CreateAsync(new CreateItemRequest { Code = "O-1", Name = "o1", Kind = ItemKind.RawMaterial, Unit = "pcs", UnitLabel = "كيلو", OpeningQuantity = 2.5m });
        Assert.Equal(2.5m, a.Balance); Assert.True(a.HasMovements);
        Assert.Equal(2.5m, (await _items.GetAsync(a.Id)).Balance);
        var m = _db.StockMovements.Single(x => x.ItemId == a.Id);
        Assert.Equal(MovementSource.OpeningBalance, m.Source); Assert.Equal(MovementType.In, m.Type);
        // zero = no movement
        var z = await _items.CreateAsync(new CreateItemRequest { Code = "O-0", Name = "o0", Kind = ItemKind.RawMaterial, Unit = "pcs", UnitLabel = "عبوة" });
        Assert.Equal(0, z.Balance); Assert.False(z.HasMovements);
        var items = _db.Items.Count(); var moves = _db.StockMovements.Count();
        // finer than 3 decimals, negative, finished product without cost: refused, nothing saved
        await Assert.ThrowsAsync<BusinessRuleException>(() => _items.CreateAsync(new CreateItemRequest { Code = "O-2", Name = "x", Kind = ItemKind.RawMaterial, Unit = "pcs", UnitLabel = "كيلو", OpeningQuantity = 0.0005m }));
        await Assert.ThrowsAsync<BusinessRuleException>(() => _items.CreateAsync(new CreateItemRequest { Code = "O-3", Name = "x", Kind = ItemKind.RawMaterial, Unit = "pcs", UnitLabel = "كيلو", OpeningQuantity = -1m }));
        await Assert.ThrowsAsync<BusinessRuleException>(() => _items.CreateAsync(new CreateItemRequest { Code = "O-4", Name = "x", Kind = ItemKind.FinishedGood, Unit = "pcs", UnitLabel = "زجاجة", OpeningQuantity = 3m }));
        Assert.Equal(items, _db.Items.Count()); Assert.Equal(moves, _db.StockMovements.Count());
        // finished product with a cost: cost recorded, later sale uses it, later movements still add
        var f = await _items.CreateAsync(new CreateItemRequest { Code = "O-5", Name = "f", Kind = ItemKind.FinishedGood, Unit = "pcs", UnitLabel = "زجاجة", OpeningQuantity = 4m, OpeningUnitCost = 12.5m });
        Assert.Equal(12.5m, _db.StockMovements.Single(x => x.ItemId == f.Id).UnitCost);
        await _stock.CreateMovementAsync(new CreateMovementRequest { ItemId = f.Id, Type = MovementType.In, Source = MovementSource.Other, Quantity = 1, UnitCost = 12.5m, MovementDate = new DateOnly(2026, 11, 2) });
        Assert.Equal(5, (await _items.GetAsync(f.Id)).Balance);
        // the unit name is locked right away because the opening quantity is a movement
        await Assert.ThrowsAsync<BusinessRuleException>(() => _items.UpdateAsync(a.Id, new UpdateItemRequest { Name = "o1", MinStock = 0, IsActive = true, UnitLabel = "جرام" }));
    }

    [Fact]
    public async Task Cost_comes_from_priced_purchase_for_any_item_and_unpriced_stays_unknown()
    {
        var sup = await Party("S", PartyType.Supplier); var cus = await Party("C", PartyType.Customer);
        var it = await Item("RM-C", ItemKind.RawMaterial, "pcs");
        await _stock.CreateMovementAsync(new CreateMovementRequest { ItemId = it.Id, Type = MovementType.In, Source = MovementSource.Other, Quantity = 20, MovementDate = new DateOnly(2026, 11, 1) });
        // no known cost yet: sale works, cost unknown (null, not zero)
        await Make(InvoiceType.Sale, cus.Id, "2026-11-02", (it.Id, 1, 5m));
        Assert.Null(_db.StockMovements.Where(m => m.ItemId == it.Id && m.Type == MovementType.Out).Select(m => m.UnitCost).Single());
        // priced purchase records its unit price as cost; the 20 unpriced stay out of the average
        await Make(InvoiceType.Purchase, sup.Id, "2026-11-03", (it.Id, 5, 10m));
        Assert.Equal(10m, _db.StockMovements.Single(m => m.ItemId == it.Id && m.Source == MovementSource.Purchase).UnitCost);
        Assert.Null(_db.StockMovements.Single(m => m.ItemId == it.Id && m.Source == MovementSource.Other).UnitCost);
        await Make(InvoiceType.Sale, cus.Id, "2026-11-04", (it.Id, 1, 20m));
        Assert.Equal(10m, _db.StockMovements.Where(m => m.ItemId == it.Id && m.Type == MovementType.Out).OrderByDescending(m => m.Id).Select(m => m.UnitCost).First());
        // zero price is unknown, not zero cost
        await Make(InvoiceType.Purchase, sup.Id, "2026-11-05", (it.Id, 1, 0m));
        Assert.Null(_db.StockMovements.OrderByDescending(m => m.Id).Select(m => m.UnitCost).First());
    }
}
