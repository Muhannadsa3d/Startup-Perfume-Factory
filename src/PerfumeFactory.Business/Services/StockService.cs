using System.Data;
using Microsoft.EntityFrameworkCore;
using PerfumeFactory.Data;
using PerfumeFactory.Business.Dtos;
using PerfumeFactory.Data.Entities;

namespace PerfumeFactory.Business.Services;

public class StockService
{
    private readonly AppDbContext _db;
    private readonly AuditService _audit;

    public StockService(AppDbContext db, AuditService audit) { _db = db; _audit = audit; }

    // Which sources make sense for each movement type.
    private static readonly Dictionary<MovementType, MovementSource[]> AllowedSources = new()
    {
        [MovementType.In] = new[] { MovementSource.Purchase, MovementSource.OpeningBalance, MovementSource.RecordedProduction, MovementSource.Other },
        [MovementType.Out] = new[] { MovementSource.Sale, MovementSource.Other },
        [MovementType.Adjustment] = new[] { MovementSource.StockCount, MovementSource.Other },
    };

    public async Task<MovementResponse> CreateMovementAsync(CreateMovementRequest req)
    {
        ValidateRequest(req);
        // The balance check and the insert must happen together, so no one can overdraw in between.
        await using var tx = await _db.Database.BeginTransactionAsync(IsolationLevel.Serializable);
        var result = await ApplyAsync(req, null, false);
        await tx.CommitAsync();
        return result;
    }

    private static void ValidateRequest(CreateMovementRequest req)
    {
        // Basic validation first, no database needed.
        if (!Enum.IsDefined(req.Type)) throw new BusinessRuleException("Type is not valid.");
        if (!Enum.IsDefined(req.Source)) throw new BusinessRuleException("Source is not valid.");
        if (!AllowedSources[req.Type].Contains(req.Source))
            throw new BusinessRuleException($"Source '{req.Source}' is not allowed for type '{req.Type}'. Allowed: {string.Join(", ", AllowedSources[req.Type])}.");
        if (req.Type == MovementType.Adjustment && req.Quantity == 0)
            throw new BusinessRuleException("Adjustment quantity cannot be 0.");
        if (req.Type != MovementType.Adjustment && req.Quantity <= 0)
            throw new BusinessRuleException("Quantity must be more than 0.");
        if (req.MovementDate == default)
            throw new BusinessRuleException("MovementDate is required.");
        if (decimal.Round(req.Quantity, 3) != req.Quantity || Math.Abs(req.Quantity) > 999_999_999m)
            throw new BusinessRuleException("Quantity must have at most 3 decimals. Nothing was saved.");
        if (req.UnitCost is < 0) throw new BusinessRuleException("UnitCost cannot be negative.");
    }

    /// <summary>Checks and saves one movement. The caller owns the transaction (invoices post many lines in one).</summary>
    internal async Task<MovementResponse> ApplyAsync(CreateMovementRequest req, int? invoiceLineId, bool allowInactive)
    {
        ValidateRequest(req);
        var item = await _db.Items.FirstOrDefaultAsync(i => i.Id == req.ItemId)
                   ?? throw new NotFoundException($"Item {req.ItemId} not found.");
        if (!item.IsActive && !allowInactive) throw new BusinessRuleException($"Item '{item.Code}' is inactive.");

        if (req.UnitLabel != null)
        {
            var label = ItemService.CleanLabel(req.UnitLabel);
            if (label != null)
            {
                if (item.Unit != "pcs") throw new BusinessRuleException($"'{item.Code}' is measured in grams. A unit name is only for pieces items.");
                // The name can only be set or changed while the item has no movements. Old invoices and reports keep the unit they were made with.
                if (item.UnitLabel != label && await _db.StockMovements.AnyAsync(m => m.ItemId == item.Id))
                    throw new BusinessRuleException(ItemService.LabelLockedMessage);
                item.UnitLabel = label;   // saved together with the movement, same transaction; the item stays pieces, no conversion
            }
        }
        var balance = await GetBalanceAsync(item.Id);
        var delta = req.Type == MovementType.Out ? -req.Quantity : req.Quantity;
        if (balance + delta < 0)
            throw new BusinessRuleException(
                $"Not enough stock for '{item.Code}'. Balance is {balance} {item.Unit}, change is {delta} {item.Unit}.");

        decimal? unitCost = req.UnitCost;
        if (item.Kind == ItemKind.FinishedGood && req.Type == MovementType.In)
        {
            // Finished goods come in with a recorded cost entered by the owner or accountant.
            if (req.UnitCost is null)
                throw new BusinessRuleException("UnitCost is required when finished goods come in (recorded cost per unit).");
        }
        else if (item.Kind == ItemKind.FinishedGood && req.Type == MovementType.Out && req.Source == MovementSource.Sale)
        {
            // Cost of goods sold uses the average of the recorded costs. Not taken from the request.
            unitCost = await GetAverageRecordedCostAsync(item.Id)
                       ?? throw new BusinessRuleException($"No recorded cost for '{item.Code}'. Record finished goods In with a UnitCost first.");
        }
        else if (req.Type == MovementType.Out && req.Source == MovementSource.Sale)
        {
            // Other items: known purchase-price average if any, otherwise unknown (null, never zero). The sale is never blocked.
            unitCost = await GetAverageRecordedCostAsync(item.Id);
        }

        var movement = new StockMovement
        {
            ItemId = item.Id, Type = req.Type, Source = req.Source, Quantity = req.Quantity,
            UnitCost = unitCost, MovementDate = req.MovementDate, Note = req.Note?.Trim(), InvoiceLineId = invoiceLineId
        };
        _db.StockMovements.Add(movement);
        await _db.SaveChangesAsync();

        return new MovementResponse
        {
            Id = movement.Id, ItemId = item.Id, ItemCode = item.Code, Type = movement.Type, Source = movement.Source,
            Quantity = movement.Quantity, UnitCost = movement.UnitCost, MovementDate = movement.MovementDate,
            Note = movement.Note, BalanceAfter = balance + delta
        };
    }

    private const string CancelNotePrefix = "إلغاء فاتورة ";
    private static bool IsManual(StockMovement m) => m.InvoiceLineId == null && !(m.Note != null && m.Note.StartsWith(CancelNotePrefix));

    /// <summary>Edits a manual movement (quantity, date, note, cost). Movements that came from an invoice are changed from the invoice. Item, type and reason stay as they were.</summary>
    public async Task<MovementResponse> UpdateMovementAsync(long id, UpdateMovementRequest req)
    {
        await using var tx = await _db.Database.BeginTransactionAsync(IsolationLevel.Serializable);
        var old = await _db.StockMovements.FirstOrDefaultAsync(m => m.Id == id) ?? throw new NotFoundException($"Movement {id} not found.");
        if (!IsManual(old)) throw new BusinessRuleException("This movement came from an invoice. Change it from the invoice.");
        var before = new { old.ItemId, old.Type, old.Source, old.Quantity, old.UnitCost, old.MovementDate, old.Note };
        var create = new CreateMovementRequest
        {
            ItemId = old.ItemId, Type = old.Type, Source = old.Source, Quantity = req.Quantity, UnitCost = req.UnitCost ?? (old.Type == MovementType.In ? old.UnitCost : null),
            MovementDate = req.MovementDate, Note = req.Note
        };
        ValidateRequest(create);
        _db.StockMovements.Remove(old);
        await _db.SaveChangesAsync();
        var res = await ApplyAsync(create, null, true);
        var bal = await GetBalanceAsync(old.ItemId);
        if (bal < 0) throw new BusinessRuleException($"Stock for this item would be negative ({bal}). Nothing was saved.");
        await tx.CommitAsync();
        await _audit.RecordAsync("Update", "StockMovement", id, before);
        return res;
    }

    /// <summary>Deletes a manual movement. Refused if the item's balance would go below zero.</summary>
    public async Task DeleteMovementAsync(long id)
    {
        await using var tx = await _db.Database.BeginTransactionAsync(IsolationLevel.Serializable);
        var m = await _db.StockMovements.FirstOrDefaultAsync(x => x.Id == id) ?? throw new NotFoundException($"Movement {id} not found.");
        if (!IsManual(m)) throw new BusinessRuleException("This movement came from an invoice. Delete or change the invoice instead.");
        _db.StockMovements.Remove(m);
        await _db.SaveChangesAsync();
        var bal = await GetBalanceAsync(m.ItemId);
        if (bal < 0)
        {
            var it = await _db.Items.AsNoTracking().FirstAsync(i => i.Id == m.ItemId);
            throw new BusinessRuleException($"Stock for '{it.Code}' would be negative ({bal}). Nothing was deleted.");
        }
        await tx.CommitAsync();
        await _audit.RecordAsync("Delete", "StockMovement", id, new { m.ItemId, m.Type, m.Source, m.Quantity, m.UnitCost, m.MovementDate, m.Note });
    }

    public async Task<decimal> GetBalanceAsync(int itemId) =>
        await _db.StockMovements.Where(m => m.ItemId == itemId)
            .SumAsync(m => m.Type == MovementType.Out ? -m.Quantity : m.Quantity);

    /// <summary>Weighted average of the unit costs recorded on In movements. Null when none is recorded.</summary>
    public async Task<decimal?> GetAverageRecordedCostAsync(int itemId)
    {
        var costed = await _db.StockMovements
            .Where(m => m.ItemId == itemId && m.Type == MovementType.In && m.UnitCost != null)
            .Select(m => new { m.Quantity, UnitCost = m.UnitCost!.Value })
            .ToListAsync();
        var totalQty = costed.Sum(c => c.Quantity);
        if (totalQty <= 0) return null;
        return Math.Round(costed.Sum(c => c.Quantity * c.UnitCost) / totalQty, 4);
    }

    public async Task<List<MovementResponse>> ListMovementsAsync(int? itemId, DateOnly? from, DateOnly? to, int take)
    {
        take = Math.Clamp(take, 1, 500);
        var query = _db.StockMovements.AsNoTracking().Include(m => m.Item).AsQueryable();
        if (itemId.HasValue) query = query.Where(m => m.ItemId == itemId.Value);
        if (from.HasValue) query = query.Where(m => m.MovementDate >= from.Value);
        if (to.HasValue) query = query.Where(m => m.MovementDate <= to.Value);

        var rows = await query.OrderByDescending(m => m.MovementDate).ThenByDescending(m => m.Id).Take(take).ToListAsync();
        // Movements that came from an invoice show the invoice number and the supplier or customer.
        var lineIds = rows.Where(m => m.InvoiceLineId != null).Select(m => m.InvoiceLineId!.Value).Distinct().ToList();
        var links = lineIds.Count == 0 ? new Dictionary<int, (string Number, string Party, decimal Price, string Cur)>()
            : (await (from l in _db.InvoiceLines.AsNoTracking()
                      where lineIds.Contains(l.Id)
                      join i in _db.Invoices on l.InvoiceId equals i.Id
                      join p in _db.Parties on i.PartyId equals p.Id
                      select new { l.Id, i.Number, PartyName = p.Name, l.UnitPrice, i.Currency }).ToListAsync())
              .ToDictionary(x => x.Id, x => (x.Number, x.PartyName, x.UnitPrice, x.Currency));
        return rows.Select(m => new MovementResponse
        {
            Id = m.Id, ItemId = m.ItemId, ItemCode = m.Item!.Code, Type = m.Type, Source = m.Source, Manual = IsManual(m),
            Quantity = m.Quantity, UnitCost = m.UnitCost, MovementDate = m.MovementDate, Note = m.Note,
            InvoiceNumber = m.InvoiceLineId != null && links.TryGetValue(m.InvoiceLineId.Value, out var lk) ? lk.Item1 : null,
            PartyName = m.InvoiceLineId != null && links.TryGetValue(m.InvoiceLineId.Value, out var lk2) ? lk2.Item2 : null,
            Currency = m.InvoiceLineId != null && links.TryGetValue(m.InvoiceLineId.Value, out var lk4) ? lk4.Item4 : null,
            UnitPrice = m.InvoiceLineId != null && links.TryGetValue(m.InvoiceLineId.Value, out var lk3) ? lk3.Item3 : m.UnitCost
        }).ToList();
    }

    /// <summary>In, out and adjustments per item between two dates, with opening and closing balance.</summary>
    public async Task<List<StockReportRow>> ReportAsync(DateOnly from, DateOnly to)
    {
        if (to < from) throw new BusinessRuleException("'to' must not be before 'from'.");

        var items = await _db.Items.AsNoTracking().OrderBy(i => i.Code).ToListAsync();
        // Add up inside the database, one row per item. (Loading every movement into memory is too slow with many movements.)
        var sums = await _db.StockMovements.AsNoTracking()
            .Where(m => m.MovementDate <= to)
            .GroupBy(m => m.ItemId)
            .Select(g => new
            {
                ItemId = g.Key,
                Opening = g.Where(m => m.MovementDate < from).Sum(m => m.Type == MovementType.Out ? -m.Quantity : m.Quantity),
                In = g.Where(m => m.MovementDate >= from && m.Type == MovementType.In).Sum(m => m.Quantity),
                Out = g.Where(m => m.MovementDate >= from && m.Type == MovementType.Out).Sum(m => m.Quantity),
                Adj = g.Where(m => m.MovementDate >= from && m.Type == MovementType.Adjustment).Sum(m => m.Quantity)
            })
            .ToDictionaryAsync(x => x.ItemId);

        var rows = new List<StockReportRow>();
        foreach (var item in items)
        {
            // every active item is listed (zeros included). A hidden (deleted) item is not listed at all; its movements stay in the ledger.
            if (!item.IsActive) continue;
            var has = sums.TryGetValue(item.Id, out var x);
            if (!has) x = new { ItemId = item.Id, Opening = 0m, In = 0m, Out = 0m, Adj = 0m };
            rows.Add(new StockReportRow
            {
                ItemId = item.Id, Code = item.Code, Name = item.Name, Unit = item.Unit, UnitLabel = item.UnitLabel, TypeLabel = item.TypeLabel,
                Opening = x.Opening, In = x.In, Out = x.Out, Adjustments = x.Adj, Closing = x.Opening + x.In - x.Out + x.Adj
            });
        }
        return rows;
    }
}
