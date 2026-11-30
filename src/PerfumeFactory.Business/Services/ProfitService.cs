using Microsoft.EntityFrameworkCore;
using PerfumeFactory.Data;
using PerfumeFactory.Business.Dtos;
using PerfumeFactory.Data.Entities;

namespace PerfumeFactory.Business.Services;

/// <summary>
/// Profit = sale revenue minus the cost of the goods sold, using a moving weighted average cost.
/// Nothing is stored: it is replayed from the stock movements on every call, in date order, so a sale only sees purchases made up to its own date.
/// The average is valid only while every unit in stock has a known price. If any unpriced quantity is in stock, the cost of a sale is unknown
/// (never counted as profit, never as zero cost) until the stock goes back to zero.
/// </summary>
public class ProfitService
{
    private readonly AppDbContext _db;
    public ProfitService(AppDbContext db) => _db = db;
    internal static decimal Line(decimal q, decimal p) => Math.Round(q * p, 2, MidpointRounding.AwayFromZero);
    private const string CancelPrefix = "إلغاء فاتورة ";


    public async Task<ProfitResponse> GetAsync(DateOnly from, DateOnly to)
    {
        if (to < from) throw new BusinessRuleException("'to' must not be before 'from'.");
        var movs = await _db.StockMovements.AsNoTracking()
            .Where(m => m.MovementDate <= to)
            .Select(m => new { m.Id, m.ItemId, m.Type, m.Source, m.Quantity, m.UnitCost, m.MovementDate, m.InvoiceLineId, m.Note }).ToListAsync();
        var lines = await (from l in _db.InvoiceLines.AsNoTracking() join i in _db.Invoices.AsNoTracking() on l.InvoiceId equals i.Id
                           select new { LineId = l.Id, i.Type, i.Status, i.Number, i.InvoiceDate, l.Quantity, l.UnitPrice }).ToListAsync();
        var lineById = lines.ToDictionary(l => l.LineId);
        var cancelled = lines.Where(l => l.Status == InvoiceStatus.Cancelled).Select(l => l.Number).ToHashSet();
        var items = await _db.Items.AsNoTracking().Select(i => new { i.Id, i.Code }).ToDictionaryAsync(i => i.Id, i => i.Code);

        var r = new ProfitResponse { From = from, To = to };
        var warn = new Dictionary<int, HashSet<string>>();
        void W(int item, string msg) { if (!warn.TryGetValue(item, out var s)) warn[item] = s = new(); s.Add(msg); }

        foreach (var g in movs.GroupBy(m => m.ItemId))
        {
            decimal total = 0, unknownQty = 0, knownQty = 0, knownCost = 0;   // stock now: all units, units without a price, units with a price and their total cost
            var ordered = g.Where(m =>
                    !(m.InvoiceLineId is int li && lineById.TryGetValue(li, out var ln) && ln.Status == InvoiceStatus.Cancelled)
                    && !(m.Note != null && m.Note.StartsWith(CancelPrefix) && cancelled.Contains(m.Note.Substring(CancelPrefix.Length).Trim())))
                .Select(m => new { m, Inbound = m.Type == MovementType.In || (m.Type == MovementType.Adjustment && m.Quantity >= 0) })
                .OrderBy(x => x.m.MovementDate).ThenBy(x => x.Inbound ? 0 : 1).ThenBy(x => x.m.Id);
            foreach (var x in ordered)
            {
                var m = x.m; var q = Math.Abs(m.Quantity);
                if (x.Inbound)
                {
                    decimal? cost = m.UnitCost > 0 ? m.UnitCost : null;
                    if (m.Source == MovementSource.Purchase && m.InvoiceLineId is int pl && lineById.TryGetValue(pl, out var pline) && pline.UnitPrice > 0)
                    {   // the invoice line holds the exact price (8 decimals); also covers older lines saved without a cost
                        if (cost is null) r.LegacyPricedLayers++;
                        cost = pline.UnitPrice;
                    }
                    if (q > 0)
                    {
                        total += q;
                        if (cost is null) unknownQty += q; else { knownQty += q; knownCost += q * cost.Value; }
                    }
                    continue;
                }
                // every stock out takes from the pool at the current average
                var known = true; decimal costSum = 0;
                if (q > total) { known = false; W(m.ItemId, "deficit"); total = 0; unknownQty = 0; knownQty = 0; knownCost = 0; }   // more went out than came in by that date: not offset by later stock
                else if (unknownQty > 0) { known = false; var fk = knownQty > 0 ? q * knownQty / total : 0; knownCost -= knownQty > 0 ? knownCost * fk / knownQty : 0; knownQty -= fk; unknownQty -= q - fk; total -= q; }
                else { var avg = knownCost / knownQty; costSum = q * avg; knownQty -= q; knownCost -= costSum; total -= q; }
                if (total == 0) { unknownQty = 0; knownQty = 0; knownCost = 0; }
                var isWaste = m.Type == MovementType.Adjustment && m.Source == MovementSource.Other;   // stock written off as wasted/lost (a stock count correction uses StockCount and is not a cost)
                if (isWaste && m.MovementDate >= from && m.MovementDate <= to)
                {
                    if (known) r.WasteCost += Math.Round(costSum, 2, MidpointRounding.AwayFromZero);
                    else { r.WasteUnknown++; W(m.ItemId, "waste-unknown-cost"); }
                    continue;
                }
                var isSale = m.Source == MovementSource.Sale;
                if (!isSale || m.MovementDate < from || m.MovementDate > to) continue;
                if (m.InvoiceLineId is not int sl || !lineById.TryGetValue(sl, out var sline) || sline.Type != InvoiceType.Sale || sline.Status != InvoiceStatus.Posted)
                {   // a stock-out marked sale with no invoice: no revenue to match, so no profit
                    r.SalesWithoutInvoice++; W(m.ItemId, "no-invoice"); continue;
                }
                var revenue = Line(sline.Quantity, sline.UnitPrice);
                if (known) { r.Revenue += revenue; r.Cost += Math.Round(costSum, 2, MidpointRounding.AwayFromZero); r.KnownSales++; }
                else { r.UnknownRevenue += revenue; r.UnknownSales++; W(m.ItemId, "unknown-cost"); }
            }
        }
        r.Profit = r.Revenue - r.Cost;
        r.Warnings = warn.Select(w => new ProfitWarning { ItemCode = items.GetValueOrDefault(w.Key, "?"), Reasons = w.Value.OrderBy(s => s).ToList() }).OrderBy(w => w.ItemCode).ToList();
        return r;
    }
}
