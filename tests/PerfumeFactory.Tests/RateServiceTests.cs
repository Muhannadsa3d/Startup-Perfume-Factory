using System.Net;
using System.Reflection;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using PerfumeFactory.Data;
using PerfumeFactory.Business.Services;

namespace PerfumeFactory.Tests;

public class RateServiceTests : IDisposable
{
    private readonly SqliteConnection _conn;
    private readonly AppDbContext _db;
    public RateServiceTests()
    {
        _conn = new SqliteConnection("DataSource=:memory:;Foreign Keys=True"); _conn.Open();
        _db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>().UseSqlite(_conn).Options);
        _db.Database.EnsureCreated();
    }
    public void Dispose() { _db.Dispose(); _conn.Dispose(); }

    class FakeSource : HttpMessageHandler
    {
        public int Calls; public bool Fail;
        public string Json = "{\"result\":\"success\",\"rates\":{\"AED\":1,\"USD\":0.2723,\"EUR\":0.25,\"EGP\":13.4,\"SAR\":1.02}}";
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage r, CancellationToken c)
        {
            Calls++;
            if (Fail) return Task.FromResult(new HttpResponseMessage(HttpStatusCode.InternalServerError));
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(Json) });
        }
    }
    static void ClearCache()
    {
        var f = typeof(RateService).GetField("Cache", BindingFlags.NonPublic | BindingFlags.Static);
        ((System.Collections.IDictionary)f!.GetValue(null)!).Clear();
    }

    [Fact]
    public async Task Fetches_once_keeps_the_day_and_falls_back_to_the_stored_rate_when_the_source_is_down()
    {
        ClearCache();
        var src = new FakeSource();
        var svc = new RateService(_db, new HttpClient(src));
        var today = DateOnly.FromDateTime(DateTime.UtcNow);

        var a = await svc.GetAsync("aed", false);                       // fetches
        Assert.Equal(1, src.Calls);
        Assert.Equal("AED", a.Base);
        Assert.Equal(today, a.Date);
        Assert.Equal(RateService.SourceName, a.Source);
        Assert.False(a.Stale);
        Assert.Equal(0.2723m, a.Rates["USD"]);
        Assert.Equal(1m, a.Rates["AED"]);
        Assert.Equal(5, await _db.ExchangeRates.CountAsync());          // every fetched code is stored with its day

        await svc.GetAsync("AED", false);                               // memory cache, no second call
        Assert.Equal(1, src.Calls);

        ClearCache();                                                   // fresh process: today's stored rows are reused
        var b = await svc.GetAsync("AED", false);
        Assert.Equal(1, src.Calls);
        Assert.Equal(0.2723m, b.Rates["USD"]);

        var c = await svc.GetAsync("AED", true);                        // the refresh button always asks the source
        Assert.Equal(2, src.Calls);
        Assert.Equal(5, await _db.ExchangeRates.CountAsync());           // today's rows replaced, not duplicated
        Assert.Equal(0.2723m, c.Rates["USD"]);

        ClearCache(); src.Fail = true;                                  // source down: newest stored day, marked stale
        var d = await svc.GetAsync("AED", true);
        Assert.True(d.Stale);
        Assert.Equal(today, d.Date);
        Assert.Equal(0.25m, d.Rates["EUR"]);
    }

    [Fact]
    public async Task Rejects_a_bad_currency_code()
    {
        ClearCache();
        var svc = new RateService(_db, new HttpClient(new FakeSource()));
        await Assert.ThrowsAsync<BusinessRuleException>(() => svc.GetAsync("EURO", false));
        await Assert.ThrowsAsync<BusinessRuleException>(() => svc.GetAsync("E1R", false));
    }
}
