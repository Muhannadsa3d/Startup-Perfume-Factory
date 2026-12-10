using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using PerfumeFactory.Data;
using PerfumeFactory.Business.Dtos;
using PerfumeFactory.Data.Entities;
using PerfumeFactory.Business.Services;

namespace PerfumeFactory.Tests;

// Runs on SQLite in memory, not on SQL Server. It checks the business rules, not the SQL Server scripts.
public class StockServiceTests : IDisposable
{
    private static readonly DateOnly Day = new(2026, 11, 10);
    private readonly SqliteConnection _conn;
    private readonly AppDbContext _db;
    private readonly ItemService _items;
    private readonly StockService _stock;

    public StockServiceTests()
    {
        _conn = new SqliteConnection("DataSource=:memory:;Foreign Keys=True");
        _conn.Open();
        _db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>().UseSqlite(_conn).Options);
        _db.Database.EnsureCreated();
        _items = new ItemService(_db, new StockService(_db, TestAudit.For(_db)), TestAudit.For(_db));
        _stock = new StockService(_db, TestAudit.For(_db));
    }

    public void Dispose() { _db.Dispose(); _conn.Dispose(); }

    private Task<ItemResponse> NewItem(string code, ItemKind kind, string unit) =>
        _items.CreateAsync(new CreateItemRequest { Code = code, Name = code, Kind = kind, Unit = unit, UnitLabel = unit == "pcs" ? "قطعة" : null });

    private Task<MovementResponse> Move(int itemId, MovementType type, MovementSource src, decimal qty, decimal? cost = null) =>
        _stock.CreateMovementAsync(new CreateMovementRequest { ItemId = itemId, Type = type, Source = src, Quantity = qty, UnitCost = cost, MovementDate = Day });

    [Fact]
    public async Task Balance_is_sum_of_movements()
    {
        var oil = await NewItem("RM-OIL", ItemKind.RawMaterial, "g");
        await Move(oil.Id, MovementType.In, MovementSource.Purchase, 3000);
        await Move(oil.Id, MovementType.Out, MovementSource.Other, 1000);
        await Move(oil.Id, MovementType.Adjustment, MovementSource.StockCount, -200);
        Assert.Equal(1800m, await _stock.GetBalanceAsync(oil.Id));
        Assert.Equal(1800m, (await _items.GetAsync(oil.Id)).Balance);
    }

    [Fact]
    public async Task Out_more_than_balance_is_rejected_and_nothing_is_saved()
    {
        var box = await NewItem("PK-BOX", ItemKind.Packaging, "pcs");
        await Move(box.Id, MovementType.In, MovementSource.Purchase, 100);
        await Assert.ThrowsAsync<BusinessRuleException>(() => Move(box.Id, MovementType.Out, MovementSource.Other, 101));
        Assert.Equal(100m, await _stock.GetBalanceAsync(box.Id));
        Assert.Single(await _stock.ListMovementsAsync(box.Id, null, null, 100));
    }

    [Fact]
    public async Task Negative_adjustment_cannot_go_below_zero()
    {
        var box = await NewItem("PK-BOX", ItemKind.Packaging, "pcs");
        await Move(box.Id, MovementType.In, MovementSource.Purchase, 10);
        await Assert.ThrowsAsync<BusinessRuleException>(() => Move(box.Id, MovementType.Adjustment, MovementSource.StockCount, -11));
    }

    [Theory]
    [InlineData(MovementType.In, 0)]
    [InlineData(MovementType.Out, -5)]
    [InlineData(MovementType.Adjustment, 0)]
    public async Task Invalid_quantity_is_rejected(MovementType type, decimal qty)
    {
        var box = await NewItem("PK-BOX", ItemKind.Packaging, "pcs");
        var source = type == MovementType.In ? MovementSource.Purchase : type == MovementType.Out ? MovementSource.Other : MovementSource.StockCount;
        await Assert.ThrowsAsync<BusinessRuleException>(() => Move(box.Id, type, source, qty));
    }

    [Fact]
    public async Task Source_must_match_the_type()
    {
        var box = await NewItem("PK-BOX", ItemKind.Packaging, "pcs");
        await Assert.ThrowsAsync<BusinessRuleException>(() => Move(box.Id, MovementType.In, MovementSource.Sale, 5));
    }

    [Fact]
    public async Task Finished_goods_in_needs_a_recorded_cost()
    {
        var fg = await NewItem("FG-OUD50", ItemKind.FinishedGood, "pcs");
        await Assert.ThrowsAsync<BusinessRuleException>(() => Move(fg.Id, MovementType.In, MovementSource.OpeningBalance, 200));
    }

    [Fact]
    public async Task Selling_finished_goods_uses_the_average_recorded_cost()
    {
        var fg = await NewItem("FG-OUD50", ItemKind.FinishedGood, "pcs");
        await Move(fg.Id, MovementType.In, MovementSource.OpeningBalance, 100, 100m);
        await Move(fg.Id, MovementType.In, MovementSource.RecordedProduction, 100, 140m);
        var sale = await Move(fg.Id, MovementType.Out, MovementSource.Sale, 150, cost: 1m); // the passed cost is ignored
        Assert.Equal(120m, sale.UnitCost);
        Assert.Equal(50m, sale.BalanceAfter);
    }

    [Fact]
    public async Task Selling_finished_goods_with_no_recorded_cost_is_rejected()
    {
        var fg = await NewItem("FG-OUD50", ItemKind.FinishedGood, "pcs");
        // Stock added by adjustment has no cost, so a sale has no cost basis.
        await Move(fg.Id, MovementType.Adjustment, MovementSource.StockCount, 10);
        await Assert.ThrowsAsync<BusinessRuleException>(() => Move(fg.Id, MovementType.Out, MovementSource.Sale, 1));
    }

    [Fact]
    public async Task Inactive_item_cannot_move()
    {
        var box = await NewItem("PK-BOX", ItemKind.Packaging, "pcs");
        await _items.UpdateAsync(box.Id, new UpdateItemRequest { Name = "Box", IsActive = false });
        await Assert.ThrowsAsync<BusinessRuleException>(() => Move(box.Id, MovementType.In, MovementSource.Purchase, 5));
    }

    [Fact]
    public async Task Unknown_item_is_not_found()
    {
        await Assert.ThrowsAsync<NotFoundException>(() => Move(999, MovementType.In, MovementSource.Purchase, 5));
    }

    [Fact]
    public async Task Duplicate_code_and_bad_unit_are_rejected()
    {
        await NewItem("RM-OIL", ItemKind.RawMaterial, "g");
        await Assert.ThrowsAsync<BusinessRuleException>(() => NewItem("RM-OIL", ItemKind.RawMaterial, "g"));
        await Assert.ThrowsAsync<BusinessRuleException>(() => NewItem("RM-X", ItemKind.RawMaterial, "kg"));
    }

    [Fact]
    public async Task Stock_status_is_out_at_zero_low_below_five_and_ok_from_five()
    {
        var oil = await NewItem("RM-OIL", ItemKind.RawMaterial, "g");
        var box = await NewItem("PK-BOX", ItemKind.Packaging, "pcs");
        var fine = await NewItem("RM-FINE", ItemKind.RawMaterial, "g");
        await Move(box.Id, MovementType.In, MovementSource.Purchase, 3);
        await Move(fine.Id, MovementType.In, MovementSource.Purchase, 5);
        Assert.Equal("out", (await _items.GetAsync(oil.Id)).StockStatus);
        Assert.Equal("low", (await _items.GetAsync(box.Id)).StockStatus);
        Assert.Equal("ok", (await _items.GetAsync(fine.Id)).StockStatus);
        var low = await _items.ListAsync(false, null, lowOnly: true);
        Assert.Equal(new[] { "PK-BOX", "RM-OIL" }, low.Select(x => x.Code).OrderBy(x => x).ToArray());
    }

    [Fact]
    public async Task Report_shows_opening_in_out_and_closing()
    {
        var oil = await NewItem("RM-OIL", ItemKind.RawMaterial, "g");
        await _stock.CreateMovementAsync(new CreateMovementRequest { ItemId = oil.Id, Type = MovementType.In, Source = MovementSource.Purchase, Quantity = 1000, MovementDate = new DateOnly(2026, 10, 20) });
        await _stock.CreateMovementAsync(new CreateMovementRequest { ItemId = oil.Id, Type = MovementType.In, Source = MovementSource.Purchase, Quantity = 500, MovementDate = new DateOnly(2026, 11, 5) });
        await _stock.CreateMovementAsync(new CreateMovementRequest { ItemId = oil.Id, Type = MovementType.Out, Source = MovementSource.Other, Quantity = 300, MovementDate = new DateOnly(2026, 11, 8) });
        var row = Assert.Single(await _stock.ReportAsync(new DateOnly(2026, 11, 1), new DateOnly(2026, 11, 30)));
        Assert.Equal((1000m, 500m, 300m, 0m, 1200m), (row.Opening, row.In, row.Out, row.Adjustments, row.Closing));
    }

    [Fact]
    public async Task Report_lists_every_active_item_even_without_movements()
    {
        var a = await NewItem("RM-A", ItemKind.RawMaterial, "g");
        var b = await NewItem("RM-B", ItemKind.RawMaterial, "g");
        var rows = await _stock.ReportAsync(new DateOnly(2026, 11, 1), new DateOnly(2026, 11, 30));
        Assert.Equal(2, rows.Count);
        Assert.All(rows, r => Assert.Equal((0m, 0m, 0m, 0m, 0m), (r.Opening, r.In, r.Out, r.Adjustments, r.Closing)));
    }
}
