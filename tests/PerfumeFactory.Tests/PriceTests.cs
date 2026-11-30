using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using PerfumeFactory.Data;
using PerfumeFactory.Business.Dtos;
using PerfumeFactory.Data.Entities;
using PerfumeFactory.Business.Services;

namespace PerfumeFactory.Tests;

public class PriceTests : IDisposable
{
    private readonly SqliteConnection _conn;
    private readonly AppDbContext _db;
    private readonly ItemService _items;
    private readonly PriceService _prices;
    private readonly StockService _stock;
    private readonly InvoiceService _inv;

    public PriceTests()
    {
        _conn = new SqliteConnection("DataSource=:memory:;Foreign Keys=True");
        _conn.Open();
        _db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>().UseSqlite(_conn).Options);
        _db.Database.EnsureCreated();
        _items = new ItemService(_db, new StockService(_db, TestAudit.For(_db)), TestAudit.For(_db)); _prices = new PriceService(_db, _items, TestAudit.For(_db)); _stock = new StockService(_db, TestAudit.For(_db));
        _inv = new InvoiceService(_db, _stock, TestAudit.For(_db));
    }
    public void Dispose() { _db.Dispose(); _conn.Dispose(); }

    private Task<ItemResponse> Bottle(string code = "B1") => _items.CreateAsync(new CreateItemRequest { Code = code, Name = "Bottle " + code, Kind = ItemKind.RawMaterial, Unit = "pcs", UnitLabel = "bottle" });
    private Task<InvoiceResponse> Buy(int item, decimal q, decimal p, bool save = false) => _inv.CreateAsync(new CreateInvoiceRequest
    { Type = InvoiceType.Purchase, PartyId = 0, PartyName = "Supplier", InvoiceDate = new DateOnly(2026, 11, 1), Lines = { new InvoiceLineRequest { ItemId = item, Quantity = q, UnitPrice = p, SaveAsItemPrice = save } } });
    private Task<InvoiceResponse> Sell(int item, decimal q, decimal p, bool save = false) => _inv.CreateAsync(new CreateInvoiceRequest
    { Type = InvoiceType.Sale, PartyId = 0, PartyName = "Customer", InvoiceDate = new DateOnly(2026, 11, 2), Lines = { new InvoiceLineRequest { ItemId = item, Quantity = q, UnitPrice = p, SaveAsItemPrice = save } } });

    [Fact]
    public async Task Create_item_from_price_uses_the_chosen_type_and_unit()
    {
        var pr = await _prices.CreateAsync(new PriceRequest { Name = "Royal", UnitLabel = "bottle", UnitPrice = 200 });
        await _prices.CreateItemAsync(pr.Id, new CreateItemFromPriceRequest { TypeLabel = "Finished", UnitLabel = "box" });
        var it = await _db.Items.SingleAsync(x => x.Name == "Royal");
        Assert.Equal("Finished", it.TypeLabel); Assert.Equal("box", it.UnitLabel);
        Assert.Equal("box", (await _db.Prices.SingleAsync(x => x.Id == pr.Id)).UnitLabel);
        var pr2 = await _prices.CreateAsync(new PriceRequest { Name = "Plain", UnitLabel = "kg", UnitPrice = 5 });
        await _prices.CreateItemAsync(pr2.Id);
        Assert.Null((await _db.Items.SingleAsync(x => x.Name == "Plain")).TypeLabel);
    }

    [Fact]
    public async Task Editing_a_linked_price_updates_item_type_and_unit_when_no_movements()
    {
        var b = await Bottle();
        var pr = await _prices.CreateAsync(new PriceRequest { Name = "Oud", UnitLabel = "bottle", UnitPrice = 50, ItemId = b.Id });
        var r = await _prices.UpdateAsync(pr.Id, new PriceRequest { Name = "Oud", UnitLabel = "3 packs", UnitPrice = 50, ItemId = b.Id, TypeLabel = "Raw" });
        Assert.False(r.ItemUnitKept);
        var it = await _db.Items.AsNoTracking().SingleAsync(x => x.Id == b.Id);
        Assert.Equal("3 packs", it.UnitLabel); Assert.Equal("Raw", it.TypeLabel);
    }

    [Fact]
    public async Task Linked_price_unit_edit_keeps_item_unit_when_item_has_movements()
    {
        var b = await Bottle(); await Buy(b.Id, 10, 20);
        var pr = await _prices.CreateAsync(new PriceRequest { Name = "Oud", UnitLabel = "bottle", UnitPrice = 50, ItemId = b.Id });
        var before = (await _db.Items.AsNoTracking().SingleAsync(x => x.Id == b.Id)).UnitLabel;
        var r = await _prices.UpdateAsync(pr.Id, new PriceRequest { Name = "Oud", UnitLabel = "3 packs", UnitPrice = 50, ItemId = b.Id, TypeLabel = "Raw" });
        Assert.True(r.ItemUnitKept);
        var it = await _db.Items.AsNoTracking().SingleAsync(x => x.Id == b.Id);
        Assert.Equal(before, it.UnitLabel); Assert.Equal("Raw", it.TypeLabel);
    }

    [Fact]
    public async Task Typed_customer_is_saved_with_phone_and_address_and_reused_later()
    {
        var b = await Bottle(); await Buy(b.Id, 50, 100);
        CreateInvoiceRequest Req(string? ph, string? ad) => new() { Type = InvoiceType.Sale, PartyId = 0, PartyName = "Ahmed", PartyPhone = ph, PartyAddress = ad, InvoiceDate = new DateOnly(2026, 11, 3), Lines = { new InvoiceLineRequest { ItemId = b.Id, Quantity = 1, UnitPrice = 5 } } };
        var r = await _inv.CreateAsync(Req("+971 50 1", "Sharjah"));
        var p = await _db.Parties.SingleAsync(x => x.Name == "Ahmed");
        Assert.Equal(PartyType.Customer, p.Type); Assert.Equal("+971 50 1", p.Phone); Assert.Equal("Sharjah", p.Address);
        await _inv.CreateAsync(Req(null, null));
        Assert.Equal("Sharjah", (await _db.Parties.SingleAsync(x => x.Name == "Ahmed")).Address);
        await _inv.CreateAsync(Req("+971 50 2", "Dubai"));
        p = await _db.Parties.SingleAsync(x => x.Name == "Ahmed");
        Assert.Equal("+971 50 2", p.Phone); Assert.Equal("Dubai", p.Address);
    }

    [Fact]
    public async Task Linked_price_shows_on_the_item_and_a_change_keeps_history()
    {
        var b = await Bottle();
        var p = await _prices.CreateAsync(new PriceRequest { Name = "Oud bottle", UnitLabel = "bottle", UnitPrice = 50, ItemId = b.Id });
        Assert.Equal(50m, (await _items.GetAsync(b.Id)).SellPrice);
        await _prices.UpdateAsync(p.Id, new PriceRequest { Name = "Oud bottle", UnitLabel = "bottle", UnitPrice = 55, ItemId = b.Id });
        Assert.Equal(55m, (await _items.GetAsync(b.Id)).SellPrice);
        var active = await _prices.ListAsync();
        Assert.Single(active);
        var hist = await _prices.HistoryAsync(active[0].Id);
        Assert.Equal(new[] { 55m, 50m }, hist.Select(h => h.UnitPrice).ToArray());
        Assert.Equal(new[] { true, false }, hist.Select(h => h.IsActive).ToArray());
    }

    [Fact]
    public async Task One_active_price_per_item_and_unique_names_and_bad_values_are_refused()
    {
        var b = await Bottle();
        await _prices.CreateAsync(new PriceRequest { Name = "A", UnitPrice = 1, ItemId = b.Id });
        await Assert.ThrowsAsync<BusinessRuleException>(() => _prices.CreateAsync(new PriceRequest { Name = "B", UnitPrice = 2, ItemId = b.Id }));
        await Assert.ThrowsAsync<BusinessRuleException>(() => _prices.CreateAsync(new PriceRequest { Name = " a ", UnitPrice = 2 }));
        await Assert.ThrowsAsync<BusinessRuleException>(() => _prices.CreateAsync(new PriceRequest { Name = "C", UnitPrice = 0 }));
        await Assert.ThrowsAsync<BusinessRuleException>(() => _prices.CreateAsync(new PriceRequest { Name = "C", UnitPrice = -1 }));
        await Assert.ThrowsAsync<BusinessRuleException>(() => _prices.CreateAsync(new PriceRequest { Name = "C", UnitPrice = 1.123456789m }));
        Assert.Single(await _prices.ListAsync());
    }

    [Fact]
    public async Task Create_item_from_an_unlinked_entry_links_it_with_no_stock_and_no_cost()
    {
        var p = await _prices.CreateAsync(new PriceRequest { Name = "Rose water", UnitLabel = "bottle", UnitPrice = 30 });
        Assert.Null(p.ItemId);
        var linked = await _prices.CreateItemAsync(p.Id);
        Assert.NotNull(linked.ItemId);
        var item = await _items.GetAsync(linked.ItemId!.Value);
        Assert.Equal("Rose water", item.Name);
        Assert.Equal(0m, item.Balance);
        Assert.Equal(30m, item.SellPrice);
        Assert.Equal(0, await _db.StockMovements.CountAsync());
        await Assert.ThrowsAsync<BusinessRuleException>(() => _prices.CreateItemAsync(p.Id));
        var noUnit = await _prices.CreateAsync(new PriceRequest { Name = "No unit", UnitPrice = 5 });
        await Assert.ThrowsAsync<BusinessRuleException>(() => _prices.CreateItemAsync(noUnit.Id));
    }

    [Fact]
    public async Task A_price_is_only_a_suggestion_an_invoice_without_the_checkbox_never_changes_it_or_the_cost()
    {
        var b = await Bottle();
        await _prices.CreateAsync(new PriceRequest { Name = "Oud bottle", UnitLabel = "bottle", UnitPrice = 50, ItemId = b.Id });
        var buy = await Buy(b.Id, 20, 12);                       // typed cost 12, list price 50: cost is what was typed
        Assert.Equal(240m, buy.Total);
        Assert.Equal(12m, (await _db.StockMovements.SingleAsync(m => m.Source == MovementSource.Purchase)).UnitCost);
        await Sell(b.Id, 5, 40);                                 // sold below the list price
        Assert.Equal(50m, (await _items.GetAsync(b.Id)).SellPrice);
        Assert.Equal(1, await _db.Prices.CountAsync());
    }

    [Fact]
    public async Task Sale_line_checkbox_saves_the_line_unit_price_in_the_same_save()
    {
        var b = await Bottle();
        await Buy(b.Id, 20, 12);
        await Sell(b.Id, 5, 60, save: true);                     // no entry yet: one is created for the item
        Assert.Equal(60m, (await _items.GetAsync(b.Id)).SellPrice);
        await Sell(b.Id, 5, 65, save: true);
        Assert.Equal(65m, (await _items.GetAsync(b.Id)).SellPrice);
        Assert.Equal(2, await _db.Prices.CountAsync());          // old version kept
        Assert.Equal(1, await _db.Prices.CountAsync(p => p.IsActive));
    }

    [Fact]
    public async Task Saving_a_price_on_a_purchase_line_is_refused_and_nothing_is_saved()
    {
        var b = await Bottle();
        await Assert.ThrowsAsync<BusinessRuleException>(() => Buy(b.Id, 10, 12, save: true));
        Assert.Equal(0, await _db.Invoices.CountAsync());
        Assert.Equal(0, await _db.Prices.CountAsync());
        Assert.Equal(0, await _db.StockMovements.CountAsync());
    }

    [Fact]
    public async Task Failed_sale_does_not_save_the_price()
    {
        var b = await Bottle();                                  // no stock: the sale is refused
        await Assert.ThrowsAnyAsync<Exception>(() => Sell(b.Id, 5, 60, save: true));
        Assert.Equal(0, await _db.Prices.CountAsync());
    }
}
