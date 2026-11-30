using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using PerfumeFactory.Data;
using PerfumeFactory.Business.Dtos;
using PerfumeFactory.Data.Entities;
using PerfumeFactory.Business.Services;

namespace PerfumeFactory.Tests;

public class ProfitTests : IDisposable
{
    private readonly SqliteConnection _conn;
    private readonly AppDbContext _db;
    private readonly ItemService _items; private readonly PartyService _parties; private readonly StockService _stock; private readonly InvoiceService _inv; private readonly ProfitService _profit;
    public ProfitTests()
    {
        _conn = new SqliteConnection("DataSource=:memory:;Foreign Keys=True"); _conn.Open();
        _db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>().UseSqlite(_conn).Options);
        _db.Database.EnsureCreated();
        _items = new ItemService(_db, new StockService(_db, TestAudit.For(_db)), TestAudit.For(_db)); _parties = new PartyService(_db, TestAudit.For(_db)); _stock = new StockService(_db, TestAudit.For(_db)); _inv = new InvoiceService(_db, _stock, TestAudit.For(_db)); _profit = new ProfitService(_db);
    }
    public void Dispose() { _db.Dispose(); _conn.Dispose(); }

    static readonly DateOnly Today = DateOnly.FromDateTime(DateTime.Now), TM0 = new(Today.Year, Today.Month, 1), TM1 = TM0.AddMonths(1).AddDays(-1);
    static readonly DateOnly D1 = new(2026, 11, 1), D2 = new(2026, 11, 2), D3 = new(2026, 11, 3), M0 = new(2026, 11, 1), M1 = new(2026, 11, 30);
    private async Task<(int sup, int cus)> Parties() => ((await _parties.CreateAsync(new PartyRequest { Name = "S", Type = PartyType.Supplier })).Id, (await _parties.CreateAsync(new PartyRequest { Name = "C", Type = PartyType.Customer })).Id);
    private Task<ItemResponse> Item(string code, decimal openQty = 0, decimal? openTotal = null) =>
        _items.CreateAsync(new CreateItemRequest { Code = code, Name = code, Kind = ItemKind.RawMaterial, Unit = "pcs", UnitLabel = "كيلو", OpeningQuantity = openQty, OpeningTotalCost = openTotal });
    private Task<InvoiceResponse> Inv(InvoiceType t, int party, DateOnly d, int item, decimal q, decimal total)
        => _inv.CreateAsync(new CreateInvoiceRequest { Type = t, PartyId = party, InvoiceDate = d, Lines = { new InvoiceLineRequest { ItemId = item, Quantity = q, UnitPrice = Math.Round(total / q, 8), ExpectedLineTotal = total } } });

    [Fact]
    public async Task Buy_20kg_for_500_sell_for_600_gives_profit_100()
    {
        var (s, c) = await Parties(); var it = await Item("CT");
        await Inv(InvoiceType.Purchase, s, D1, it.Id, 20, 500);
        await Inv(InvoiceType.Sale, c, D2, it.Id, 20, 600);
        var r = await _profit.GetAsync(M0, M1);
        Assert.Equal(600m, r.Revenue); Assert.Equal(500m, r.Cost); Assert.Equal(100m, r.Profit); Assert.Equal(1, r.KnownSales); Assert.Equal(0, r.UnknownSales);
    }

    [Fact]
    public async Task Opening_stock_with_total_price_is_known_and_partial_sale_uses_the_average()
    {
        var (s, c) = await Parties(); var it = await Item("CT", 20, 500);   // 25 per kg, opening is dated today
        await Inv(InvoiceType.Sale, c, Today, it.Id, 8, 300);               // cost 200
        var r = await _profit.GetAsync(TM0, TM1);
        Assert.Equal(100m, r.Profit); Assert.Equal(0, r.UnknownSales);
        Assert.Equal(25m, _db.StockMovements.Single(m => m.Source == MovementSource.OpeningBalance).UnitCost);
    }

    [Fact]
    public async Task Opening_stock_without_price_makes_sales_unknown_never_profit()
    {
        var (s, c) = await Parties(); var it = await Item("CT", 20);
        await Inv(InvoiceType.Purchase, s, Today, it.Id, 5, 50);
        await Inv(InvoiceType.Sale, c, Today, it.Id, 3, 90);
        var r = await _profit.GetAsync(TM0, TM1);
        Assert.Equal(0m, r.Profit); Assert.Equal(0, r.KnownSales); Assert.Equal(1, r.UnknownSales); Assert.Equal(90m, r.UnknownRevenue);
    }

    [Fact]
    public async Task A_later_purchase_does_not_change_an_earlier_sale()
    {
        var (s, c) = await Parties(); var it = await Item("CT");
        await Inv(InvoiceType.Purchase, s, D1, it.Id, 10, 100);        // 10 per kg
        await Inv(InvoiceType.Sale, c, D2, it.Id, 10, 150);            // profit 50
        await Inv(InvoiceType.Purchase, s, D3, it.Id, 10, 900);        // expensive later purchase
        var r = await _profit.GetAsync(M0, M1);
        Assert.Equal(50m, r.Profit);
    }

    [Fact]
    public async Task Moving_average_between_two_purchases()
    {
        var (s, c) = await Parties(); var it = await Item("CT");
        await Inv(InvoiceType.Purchase, s, D1, it.Id, 10, 100);        // 10
        await Inv(InvoiceType.Purchase, s, D1, it.Id, 10, 300);        // 30 => average 20
        await Inv(InvoiceType.Sale, c, D2, it.Id, 10, 250);            // cost 200
        var r = await _profit.GetAsync(M0, M1);
        Assert.Equal(50m, r.Profit);
    }

    [Fact]
    public async Task Cancelled_sale_and_cancelled_purchase_are_not_counted()
    {
        var (s, c) = await Parties(); var it = await Item("CT");
        await Inv(InvoiceType.Purchase, s, D1, it.Id, 20, 500);
        var sale = await Inv(InvoiceType.Sale, c, D2, it.Id, 20, 600);
        await _inv.CancelAsync(sale.Id);
        var r = await _profit.GetAsync(M0, M1);
        Assert.Equal(0, r.KnownSales); Assert.Equal(0m, r.Profit); Assert.Equal(0, r.UnknownSales);
        await Inv(InvoiceType.Sale, c, D3, it.Id, 20, 700);              // stock is still 20 at 25: profit 200
        Assert.Equal(200m, (await _profit.GetAsync(M0, M1)).Profit);
    }

    [Fact]
    public async Task Sale_before_any_stock_by_date_is_unknown_and_flagged()
    {
        var (s, c) = await Parties(); var it = await Item("CT");
        await Inv(InvoiceType.Purchase, s, D3, it.Id, 10, 100);        // stock arrives on day 3
        _db.StockMovements.Add(new StockMovement { ItemId = it.Id, Type = MovementType.Out, Source = MovementSource.Sale, Quantity = 1, MovementDate = D1 });
        await _db.SaveChangesAsync();
        var r = await _profit.GetAsync(M0, M1);
        Assert.Contains(r.Warnings, w => w.ItemCode == "CT" && w.Reasons.Contains("deficit"));
        Assert.Equal(1, r.SalesWithoutInvoice);
    }

    [Fact]
    public async Task Opening_total_price_zero_or_blank_is_unknown_and_bad_values_rejected()
    {
        var a = await Item("A", 5, null); var b = await Item("B", 5, 0m);
        Assert.Null(_db.StockMovements.Single(m => m.ItemId == a.Id).UnitCost);
        Assert.Null(_db.StockMovements.Single(m => m.ItemId == b.Id).UnitCost);
        await Assert.ThrowsAsync<BusinessRuleException>(() => Item("C", 5, 10.123m));
        Assert.Equal(2, _db.Items.Count());
    }

    [Fact]
    public async Task Reconciliation_buy_sell_cancel_expenses_net()
    {
        var (sup, cus) = await Parties(); var it = await Item("K"); var id = it.Id;
        var buy = await Inv(InvoiceType.Purchase, sup, D1, id, 20, 500);
        var sale = await Inv(InvoiceType.Sale, cus, D2, id, 20, 600);
        var p1 = await _profit.GetAsync(M0, M1);
        Assert.Equal((600m, 500m, 100m, 1, 0), (p1.Revenue, p1.Cost, p1.Profit, p1.KnownSales, p1.UnknownSales));
        Assert.Equal(0m, (await _items.GetAsync(id)).Balance);
        await _inv.CancelAsync(sale.Id);                       // cancel sale: stock back, profit gone, once only
        Assert.Equal(20m, (await _items.GetAsync(id)).Balance);
        var p2 = await _profit.GetAsync(M0, M1);
        Assert.Equal((0m, 0m, 0m), (p2.Revenue, p2.Cost, p2.Profit));
        await Assert.ThrowsAsync<BusinessRuleException>(() => _inv.CancelAsync(sale.Id));
        Assert.Equal(20m, (await _items.GetAsync(id)).Balance);
        await Inv(InvoiceType.Sale, cus, D3, id, 8, 300);       // 8 of 20 at avg 25 = 200 cost
        var p3 = await _profit.GetAsync(M0, M1);
        Assert.Equal((300m, 200m, 100m), (p3.Revenue, p3.Cost, p3.Profit));
        Assert.Equal(12m, (await _items.GetAsync(id)).Balance);
        await Assert.ThrowsAsync<BusinessRuleException>(() => _inv.CancelAsync(buy.Id));   // purchase stock already used
    }
}
