using System.Globalization;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using PerfumeFactory.Data;
using PerfumeFactory.Business.Dtos;
using PerfumeFactory.Data.Entities;

namespace PerfumeFactory.Business.Services;

/// <summary>Daily exchange rates from a free source that needs no key (open.er-api.com, updated once a day).
/// A fetched rate is stored per base currency, quote currency and date, so a month keeps the rate it was computed with.
/// The owner's own typed rate always wins; this only fills the gaps.</summary>
public class RateService
{
    private readonly AppDbContext _db;
    private readonly HttpClient _http;
    public const string SourceName = "open.er-api.com";
    private const string Endpoint = "https://open.er-api.com/v6/latest/";
    private static readonly SemaphoreSlim Gate = new(1, 1);
    // memory cache so the app does not ask the source more than once per 10 minutes per base currency
    private static readonly Dictionary<string, (RateTable Table, DateTime At)> Cache = new();

    public RateService(AppDbContext db, HttpClient http) { _db = db; _http = http; }

    /// <summary>Why the last fetch failed, for the log. Null when the last fetch worked.</summary>
    public string? LastError { get; private set; }

    public async Task<RateTable> GetAsync(string baseCode, bool force)
    {
        var baseCur = Currencies.Normalize(baseCode);
        if (!force && Cache.TryGetValue(baseCur, out var hit) && DateTime.UtcNow - hit.At < TimeSpan.FromMinutes(10))
            return hit.Table;

        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        var stored = await StoredAsync(baseCur, today);
        if (!force && stored != null) { Cache[baseCur] = (stored, DateTime.UtcNow); return stored; }

        await Gate.WaitAsync();
        try
        {
            if (!force && Cache.TryGetValue(baseCur, out hit) && DateTime.UtcNow - hit.At < TimeSpan.FromMinutes(10)) return hit.Table;
            var fresh = await FetchAsync(baseCur, today);
            if (fresh != null) { Cache[baseCur] = (fresh, DateTime.UtcNow); return fresh; }
            // the source is unreachable: give back the newest day we have, marked stale
            var last = await StoredAsync(baseCur, null);
            if (last != null) { last.Stale = true; return last; }
            throw new BusinessRuleException("مش قادر أجيب أسعار العملات دلوقتي. اكتب السعر بإيدك، أو جرّب زرار التحديث بعد شوية.");
        }
        finally { Gate.Release(); }
    }

    private async Task<RateTable?> StoredAsync(string baseCur, DateOnly? day)
    {
        if (day == null)
        {
            var newest = await _db.ExchangeRates.Where(x => x.BaseCode == baseCur).MaxAsync(x => (DateOnly?)x.RateDate);
            if (newest == null) return null;
            day = newest;
        }
        var rows = await _db.ExchangeRates.AsNoTracking().Where(r => r.BaseCode == baseCur && r.RateDate == day).ToListAsync();
        if (rows.Count == 0) return null;
        return new RateTable
        {
            Base = baseCur,
            Date = rows[0].RateDate,
            FetchedAt = rows.Max(r => r.FetchedAt),
            Source = rows[0].Source,
            Rates = rows.ToDictionary(r => r.QuoteCode, r => r.Rate)
        };
    }

    private async Task<RateTable?> FetchAsync(string baseCur, DateOnly today)
    {
        try
        {
            using var res = await _http.GetAsync(Endpoint + Uri.EscapeDataString(baseCur));
            if (!res.IsSuccessStatusCode) { LastError = "HTTP " + (int)res.StatusCode; return null; }
            using var doc = JsonDocument.Parse(await res.Content.ReadAsStringAsync());
            var root = doc.RootElement;
            if (!root.TryGetProperty("result", out var result) || result.GetString() != "success") { LastError = "source said: not success"; return null; }
            if (!root.TryGetProperty("rates", out var ratesEl)) return null;
            var fetchedAt = DateTime.UtcNow;
            var rates = new Dictionary<string, decimal>();
            foreach (var p in ratesEl.EnumerateObject())
            {
                if (p.Value.ValueKind != JsonValueKind.Number) continue;
                var v = p.Value.GetDecimal();
                if (v <= 0) continue;
                rates[p.Name.ToUpperInvariant()] = v;
            }
            if (rates.Count == 0) return null;

            // replace today's rows for this base with what we just fetched
            var old = await _db.ExchangeRates.Where(r => r.BaseCode == baseCur && r.RateDate == today).ToListAsync();
            if (old.Count > 0) _db.ExchangeRates.RemoveRange(old);
            foreach (var kv in rates)
                _db.ExchangeRates.Add(new ExchangeRate { BaseCode = baseCur, QuoteCode = kv.Key, RateDate = today, Rate = kv.Value, Source = SourceName, FetchedAt = fetchedAt });
            await _db.SaveChangesAsync();

            return new RateTable { Base = baseCur, Date = today, FetchedAt = fetchedAt, Source = SourceName, Rates = rates };
        }
        catch (Exception ex) { LastError = ex.GetType().Name + ": " + ex.Message; return null; }
    }
}
