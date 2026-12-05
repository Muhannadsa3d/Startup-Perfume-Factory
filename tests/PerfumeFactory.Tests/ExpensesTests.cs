using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using PerfumeFactory.Data;
using PerfumeFactory.Business.Services;
using PerfumeFactory.Business.Dtos;

namespace PerfumeFactory.Tests;

public class ExpensesTests : IDisposable
{
    private readonly SqliteConnection _conn;
    private readonly AppDbContext _db;
    private readonly ExpenseService _c;
    public ExpensesTests()
    {
        _conn = new SqliteConnection("DataSource=:memory:;Foreign Keys=True"); _conn.Open();
        _db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>().UseSqlite(_conn).Options);
        _db.Database.EnsureCreated();
        _c = new ExpenseService(_db, TestAudit.For(_db));
    }
    public void Dispose() { _db.Dispose(); _conn.Dispose(); }
    static ExpenseRequest R(string cat, decimal amt, int day = 5) => new() { Category = cat, Amount = amt, ExpenseDate = new DateOnly(2026, 11, day) };
    static ExpenseRequest RC(string cat, decimal amt, string cur, int day = 5) => new() { Category = cat, Amount = amt, Currency = cur, ExpenseDate = new DateOnly(2026, 11, day) };

    [Fact]
    public async Task Create_list_total_and_reuse_category()
    {
        await _c.CreateAsync(R("إيجار", 30)); await _c.CreateAsync(R(" إيجار ", 10.5m, 6)); await _c.CreateAsync(R("كهرباء", 12.5m, 30)); await _c.CreateAsync(R("x", 99, 1).With(new DateOnly(2026, 12, 1)));
        var r = await _c.ListAsync(new DateOnly(2026, 11, 1), new DateOnly(2026, 11, 30));
        Assert.Equal(53m, r.Total); Assert.Equal(3, r.Rows.Count);
        Assert.Equal(3, (await _c.CategoriesAsync()).Count); // إيجار reused, كهرباء, x
    }
    [Fact]
    public async Task Rejects_bad_input()
    {
        foreach (var bad in new[] { R("", 5), R("a", 0), R("a", -1), R("a", 1.234m), new ExpenseRequest { Category = "a", Amount = 5 } })
            await Assert.ThrowsAsync<BusinessRuleException>(() => _c.CreateAsync(bad));
        Assert.Empty((await _c.ListAsync(new DateOnly(2000, 1, 1), new DateOnly(2100, 1, 1))).Rows);
    }
    [Fact]
    public async Task Each_expense_keeps_its_own_currency_and_the_totals_split_per_currency()
    {
        await _c.CreateAsync(RC("إيجار", 100, ""));               // blank means AED
        await _c.CreateAsync(RC("سفر", 50, "eur"));
        await _c.CreateAsync(RC("سفر", 25.5m, "USD", 6));
        var r = await _c.ListAsync(new DateOnly(2026, 11, 1), new DateOnly(2026, 11, 30));
        Assert.Equal(100m, r.Total);                               // the AED part only, no conversion
        Assert.Equal(3, r.Totals.Count);
        Assert.Equal(100m, r.Totals.Single(t => t.Currency == "AED").Total);
        Assert.Equal(50m, r.Totals.Single(t => t.Currency == "EUR").Total);   // saved in capitals
        Assert.Equal(25.5m, r.Totals.Single(t => t.Currency == "USD").Total);
        Assert.Equal("EUR", r.Rows.Single(x => x.Amount == 50m).Currency);
        Assert.Equal(50m, (await _c.UpdateAsync(r.Rows.Single(x => x.Amount == 50m).Id, RC("سفر", 50, "GBP"))).Amount);
        Assert.Equal("GBP", (await _c.ListAsync(new DateOnly(2026, 11, 1), new DateOnly(2026, 11, 30))).Rows.Single(x => x.Amount == 50m && !x.Cancelled).Currency);
        await Assert.ThrowsAsync<BusinessRuleException>(() => _c.CreateAsync(RC("a", 5, "EURO")));
        await Assert.ThrowsAsync<BusinessRuleException>(() => _c.CreateAsync(RC("a", 5, "E1R")));
    }
    [Fact]
    public async Task Correction_and_cancel_keep_the_trail_and_count_once()
    {
        var m0 = new DateOnly(2026, 11, 1); var m1 = new DateOnly(2026, 11, 30);
        var id = (await _c.CreateAsync(R("a", 5))).Id;
        var id2 = (await _c.UpdateAsync(id, R("b", 7))).Id;   // correction: 5 -> 7
        Assert.NotEqual(id, id2);
        Assert.Equal(7m, (await _c.ListAsync(m0, m1)).Total);                                   // only the new one counts
        var all = await _c.ListAsync(m0, m1, true);
        Assert.Equal(2, all.Rows.Count); Assert.Equal(7m, all.Total);
        var old = all.Rows.Single(x => x.Id == id); Assert.True(old.Cancelled); Assert.Equal(5m, old.Amount);   // original kept untouched
        Assert.Equal(id, all.Rows.Single(x => x.Id == id2).ReplacesExpenseId);
        await Assert.ThrowsAsync<BusinessRuleException>(() => _c.UpdateAsync(id, R("b", 9)));     // cannot correct a cancelled one
        await _c.CancelAsync(id2, new CancelExpenseRequest { Reason = "غلط" });
        Assert.Equal(0m, (await _c.ListAsync(m0, m1)).Total);
        await Assert.ThrowsAsync<BusinessRuleException>(() => _c.CancelAsync(id2, null));        // second cancel refused: effect happens once
        Assert.Equal(0m, (await _c.ListAsync(m0, m1)).Total);
        Assert.Equal(2, (await _c.ListAsync(m0, m1, true)).Rows.Count);                         // nothing was deleted
        await Assert.ThrowsAsync<NotFoundException>(() => _c.CancelAsync(9999, null));
    }
}
static class ExpExt { public static ExpenseRequest With(this ExpenseRequest r, DateOnly d) { r.ExpenseDate = d; return r; } }
