using System.Data;
using Microsoft.EntityFrameworkCore;
using PerfumeFactory.Data;
using PerfumeFactory.Business.Dtos;
using PerfumeFactory.Data.Entities;

namespace PerfumeFactory.Business.Services;

/// <summary>Supplier and customer rankings.</summary>
public class PartyRankingService
{
    private readonly AppDbContext _db;
    public PartyRankingService(AppDbContext db) { _db = db; }

    /// <summary>Suppliers (Purchase) or customers (Sale) ranked between two dates by AED value or by invoice count. Posted invoices only.</summary>
    public async Task<PartyRankingResponse> RankingAsync(InvoiceType type, DateOnly from, DateOnly to, string by, int take)
    {
        if (to < from) throw new BusinessRuleException("'to' must not be before 'from'.");
        by = (by ?? "value").ToLowerInvariant();
        if (by != "value" && by != "count") throw new BusinessRuleException("'by' must be 'value' or 'count'.");
        take = Math.Clamp(take, 1, 200);

        var dFrom = from; var dTo = to; var kind = type;
        // Only the columns needed, no full objects: much faster with many invoices.
        var rowsRaw = await (from i in _db.Invoices.AsNoTracking()
                             where i.Type == kind && i.Status == InvoiceStatus.Posted && i.InvoiceDate >= dFrom && i.InvoiceDate <= dTo
                             join l in _db.InvoiceLines on i.Id equals l.InvoiceId
                             select new { i.PartyId, InvoiceId = i.Id, l.Quantity, l.UnitPrice }).ToListAsync();
        var names = await _db.Parties.AsNoTracking().Select(p => new { p.Id, p.Name, p.Country, p.IsActive }).ToDictionaryAsync(p => p.Id);
        
        var groups = rowsRaw.GroupBy(r => r.PartyId).Select(g => new PartyRankingRow
        {
            PartyId = g.Key, Name = names[g.Key].Name, Country = names[g.Key].Country,
            InvoiceCount = g.Select(r => r.InvoiceId).Distinct().Count(),
            TotalAed = g.Sum(r => InvoiceMapping.Line(r.Quantity, r.UnitPrice))
        }).ToList();
        var grand = groups.Sum(r => r.TotalAed);   // the period total counts every posted invoice, hidden parties included
        groups = groups.Where(r => names[r.PartyId].IsActive).ToList();   // a hidden (deleted) party is only left out of the rows
        var ordered = (by == "count"
            ? groups.OrderByDescending(r => r.InvoiceCount).ThenByDescending(r => r.TotalAed)
            : groups.OrderByDescending(r => r.TotalAed).ThenByDescending(r => r.InvoiceCount)).ThenBy(r => r.Name).ToList();
        for (var i = 0; i < ordered.Count; i++) ordered[i].Rank = i + 1;
        return new PartyRankingResponse { From = from, To = to, By = by, GrandTotalAed = grand, Rows = ordered.Take(take).ToList() };
    }
}
