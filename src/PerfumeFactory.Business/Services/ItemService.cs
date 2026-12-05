using Microsoft.EntityFrameworkCore;
using PerfumeFactory.Data;
using PerfumeFactory.Business.Dtos;
using PerfumeFactory.Data.Entities;

namespace PerfumeFactory.Business.Services;

public class ItemService
{
    private static readonly string[] AllowedUnits = { "g", "pcs" };
    private readonly AppDbContext _db;
    private readonly StockService _stock;
    private readonly AuditService _audit;

    public ItemService(AppDbContext db, StockService stock, AuditService audit) { _db = db; _stock = stock; _audit = audit; }

    public async Task<List<ItemResponse>> ListAsync(bool includeInactive, ItemKind? kind, bool lowOnly)
    {
        var query = _db.Items.AsNoTracking().AsQueryable();
        if (!includeInactive) query = query.Where(i => i.IsActive);
        if (kind.HasValue) query = query.Where(i => i.Kind == kind.Value);

        var items = await query.OrderBy(i => i.Code).ToListAsync();
        var balances = await _db.StockMovements
            .GroupBy(m => m.ItemId)
            .Select(g => new { ItemId = g.Key, Balance = g.Sum(m => m.Type == MovementType.Out ? -m.Quantity : m.Quantity) })
            .ToDictionaryAsync(x => x.ItemId, x => x.Balance);

        var prices = await CurrentPricesAsync(_db);
        var result = items.Select(i => ToResponse(i, balances.GetValueOrDefault(i.Id), balances.ContainsKey(i.Id), prices.GetValueOrDefault(i.Id))).ToList();
        return lowOnly ? result.Where(r => r.IsLow).ToList() : result;
    }

    public async Task<ItemResponse> GetAsync(int id)
    {
        var item = await _db.Items.AsNoTracking().FirstOrDefaultAsync(i => i.Id == id)
                   ?? throw new NotFoundException($"Item {id} not found.");
        var balance = await _db.StockMovements.Where(m => m.ItemId == id)
            .SumAsync(m => m.Type == MovementType.Out ? -m.Quantity : m.Quantity);
        return ToResponse(item, balance, await _db.StockMovements.AnyAsync(m => m.ItemId == id), (await CurrentPricesAsync(_db)).GetValueOrDefault(id));
    }

    public const string LabelLockedMessage = "The unit name of this item can only be set or changed while the item has no movements. Nothing was saved.";

    /// <summary>Trim, collapse spaces, max 30 characters, no control characters. Empty = no label.</summary>
    internal static string? CleanLabel(string? raw)
    {
        var t = string.Join(" ", (raw ?? "").Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        if (t.Length == 0) return null;
        if (t.Length > 30 || t.Any(char.IsControl)) throw new BusinessRuleException("Unit name must be at most 30 characters, no control characters.");
        return t;
    }

    /// <summary>Blank = the owner chose no currency (null, never a fixed one). Otherwise exactly 3 letters, saved in capitals.</summary>
    internal static string? CleanCurrency(string? raw)
    {
        var c = (raw ?? "").Trim().ToUpperInvariant();
        if (c.Length == 0) return null;
        if (!System.Text.RegularExpressions.Regex.IsMatch(c, "^[A-Z]{3}$"))
            throw new BusinessRuleException("Currency code must be 3 English letters (for example AED or USD).");
        return c;
    }

    public async Task<ItemResponse> CreateAsync(CreateItemRequest req)
    {
        var code = req.Code.Trim();
        var name = req.Name.Trim();
        var unit = req.Unit.Trim();
        if (code.Length == 0) throw new BusinessRuleException("Code is required.");
        if (name.Length == 0) throw new BusinessRuleException("Name is required.");
        if (!AllowedUnits.Contains(unit)) throw new BusinessRuleException("Unit must be 'g' or 'pcs'.");
        if (!Enum.IsDefined(req.Kind)) throw new BusinessRuleException("Kind is not valid.");
        if (await _db.Items.AnyAsync(i => i.Code == code))
            throw new BusinessRuleException($"An item with code '{code}' already exists.");

        var label = CleanLabel(req.UnitLabel);
        if (unit == "pcs" && label == null) throw new BusinessRuleException("Unit is required. Type it as you like (for example kg, g, bottle).");
        if (req.MinStock > 999_999_999m || decimal.Round(req.MinStock, 3) != req.MinStock) throw new BusinessRuleException("Minimum stock must have at most 3 decimals.");
        if (label != null && unit != "pcs") throw new BusinessRuleException("A unit name is only for pieces items.");
        var qty = req.OpeningQuantity;
        if (qty < 0 || qty > 999_999_999m || decimal.Round(qty, 3) != qty)
            throw new BusinessRuleException("Opening quantity must be 0 or more, with at most 3 decimals. Nothing was saved.");
        decimal? cost = null;
        if (qty > 0)
        {
            cost = req.OpeningUnitCost;
            if (req.OpeningTotalCost is decimal tc)
            {
                if (tc < 0 || tc > 999_999_999m || decimal.Round(tc, 2) != tc) throw new BusinessRuleException("Opening total price must be 0 or more, with at most 2 decimals. Nothing was saved.");
                cost = tc > 0 ? decimal.Round(tc / qty, 4, MidpointRounding.AwayFromZero) : null;   // blank or 0 = unknown, never a zero cost
                if (cost is 0m) throw new BusinessRuleException("Opening total price is too small for this quantity. Nothing was saved.");
            }
            if (cost is < 0 || cost > 1_000_000m || (cost is decimal c && decimal.Round(c, 4) != c))
                throw new BusinessRuleException("Opening unit cost must be 0 or more, with at most 4 decimals. Nothing was saved.");
            if (req.Kind == ItemKind.FinishedGood && cost is null)
                throw new BusinessRuleException("Opening unit cost is required for a finished product with opening quantity. Nothing was saved.");
        }
        var item = new Item { Code = code, Name = name, Kind = req.Kind, Unit = unit, MinStock = req.MinStock, UnitLabel = label, Currency = CleanCurrency(req.Currency) };
        _db.Items.Add(item);
        if (qty > 0)   // same SaveChanges as the item: either both are saved or neither
            _db.StockMovements.Add(new StockMovement { Item = item, Type = MovementType.In, Source = MovementSource.OpeningBalance, Quantity = qty, UnitCost = cost, MovementDate = DateOnly.FromDateTime(DateTime.Now), Note = "Opening quantity" });
        await _db.SaveChangesAsync();
        return ToResponse(item, qty, qty > 0);
    }

    private async Task<ItemDeletePreview> PreviewCoreAsync(Item item)
    {
        var lines = await _db.InvoiceLines.Where(l => l.ItemId == item.Id).Select(l => l.InvoiceId).ToListAsync();
        return new ItemDeletePreview
        {
            Code = item.Code, Name = item.Name,
            MovementsCount = await _db.StockMovements.CountAsync(m => m.ItemId == item.Id),
            InvoiceLinesCount = lines.Count, InvoicesCount = lines.Distinct().Count(),
            PricesCount = await _db.Prices.CountAsync(p => p.ItemId == item.Id),
            Balance = await _db.StockMovements.Where(m => m.ItemId == item.Id).SumAsync(m => m.Type == MovementType.Out ? -m.Quantity : m.Quantity),
            HiddenOnly = lines.Count > 0
        };
    }

    public async Task<ItemDeletePreview> DeletePreviewAsync(int id)
        => await PreviewCoreAsync(await _db.Items.FirstOrDefaultAsync(i => i.Id == id) ?? throw new NotFoundException($"Item {id} not found."));

    /// <summary>An item with no invoice lines is removed with its movements and price entries. An item used by invoices is only hidden (inactive): the invoices, stock history and profit stay exactly as they were.</summary>
    public async Task<ItemDeletePreview> DeleteAsync(int id)
    {
        await using var tx = await _db.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable);
        var item = await _db.Items.FirstOrDefaultAsync(i => i.Id == id) ?? throw new NotFoundException($"Item {id} not found.");
        var pv = await PreviewCoreAsync(item);
        var before = new { item.Code, item.Name, item.Kind, item.Unit, item.UnitLabel, item.MinStock, item.IsActive, Movements = pv.MovementsCount, Invoices = pv.InvoicesCount };
        if (pv.HiddenOnly) item.IsActive = false;
        else
        {
            _db.StockMovements.RemoveRange(await _db.StockMovements.Where(m => m.ItemId == id).ToListAsync());
            _db.Prices.RemoveRange(await _db.Prices.Where(p => p.ItemId == id).ToListAsync());
            await _db.SaveChangesAsync();
            _db.Items.Remove(item);
        }
        await _db.SaveChangesAsync();
        await tx.CommitAsync();
        await _audit.RecordAsync(pv.HiddenOnly ? "Hide" : "Delete", "Item", id, before, item.Code);
        return pv;
    }

    public async Task<ItemResponse> UpdateAsync(int id, UpdateItemRequest req)
    {
        var item = await _db.Items.FirstOrDefaultAsync(i => i.Id == id)
                   ?? throw new NotFoundException($"Item {id} not found.");
        var name = req.Name.Trim();
        if (name.Length == 0) throw new BusinessRuleException("Name is required.");
        var newLabel = CleanLabel(req.UnitLabel);
        if (newLabel != null && item.Unit != "pcs") throw new BusinessRuleException("A unit name is only for pieces items.");
        if (req.MinStock > 999_999_999m || decimal.Round(req.MinStock, 3) != req.MinStock) throw new BusinessRuleException("Minimum stock must have at most 3 decimals.");
        var before = new { item.Code, item.Name, item.UnitLabel, item.MinStock, item.IsActive, item.Currency };
        var target = item.Unit == "pcs" ? newLabel : null;
        if (target != item.UnitLabel && await _db.StockMovements.AnyAsync(m => m.ItemId == id))
            throw new BusinessRuleException(LabelLockedMessage);
        var dec = req.DecreaseQuantity ?? 0m;
        var why = req.DecreaseReason?.Trim();
        if (dec != 0)
        {
            if (dec < 0 || decimal.Round(dec, 3) != dec || dec > 999_999_999m) throw new BusinessRuleException("The quantity to remove must be more than 0 with at most 3 decimals.");
            if (why != "Waste" && why != "Count") throw new BusinessRuleException("Choose the reason for the decrease: Waste or Count.");
        }
        // the decrease and the edit are one transaction: if either fails, nothing is saved (no half edit, no repeated reduction on retry)
        await using var tx = await _db.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable);
        if (dec > 0)
        {
            await _stock.ApplyAsync(new CreateMovementRequest
            {
                ItemId = id, Type = MovementType.Adjustment, Source = why == "Waste" ? MovementSource.Other : MovementSource.StockCount, Quantity = -dec,
                MovementDate = DateOnly.FromDateTime(DateTime.Now), Note = why == "Waste" ? "تقليل من الأصناف: تالف / فاقد" : "تقليل من الأصناف: تصحيح جرد"
            }, null, false);
        }
        item.UnitLabel = target;
        item.Name = name;
        item.MinStock = req.MinStock;
        item.IsActive = req.IsActive;
        item.Currency = CleanCurrency(req.Currency);
        await _db.SaveChangesAsync();
        await tx.CommitAsync();
        await _audit.RecordAsync("Update", "Item", id, before, item.Code);

        var balance = await _db.StockMovements.Where(m => m.ItemId == id)
            .SumAsync(m => m.Type == MovementType.Out ? -m.Quantity : m.Quantity);
        return ToResponse(item, balance, await _db.StockMovements.AnyAsync(m => m.ItemId == id), (await CurrentPricesAsync(_db)).GetValueOrDefault(id));
    }

    /// <summary>Every unit name he has used: the items' own unit names, plus the unit word kept on invoice lines and stock movements. Most used first.</summary>
    public async Task<List<string>> GetUnitsAsync()
    {
        var itemUnits = await _db.Items.AsNoTracking().Where(i => i.UnitLabel != null && i.UnitLabel != "").Select(i => i.UnitLabel!).ToListAsync();
        var lineUnits = await _db.InvoiceLines.AsNoTracking().Where(l => l.UnitLabel != null && l.UnitLabel != "").Select(l => l.UnitLabel!).ToListAsync();
        var moveUnits = await _db.StockMovements.AsNoTracking().Where(m => m.UnitLabel != null && m.UnitLabel != "").Select(m => m.UnitLabel!).ToListAsync();
        return itemUnits.Concat(lineUnits).Concat(moveUnits)
            .Select(x => x.Trim()).Where(x => x.Length > 0 && x.Length <= 30)
            .GroupBy(x => x, StringComparer.OrdinalIgnoreCase)
            .OrderByDescending(g => g.Count()).ThenBy(g => g.Key)
            .Select(g => g.First()).Take(60).ToList();
    }

    /// <summary>Current price per stock item: the active Prices row linked to it.</summary>
    internal static async Task<Dictionary<int, Price>> CurrentPricesAsync(AppDbContext db) =>
        (await db.Prices.AsNoTracking().Where(p => p.IsActive && p.ItemId != null).OrderBy(p => p.Id).ToListAsync()).GroupBy(p => p.ItemId!.Value).ToDictionary(g => g.Key, g => g.Last());

    internal static decimal CheckPrice(decimal p)
    {
        if (p <= 0 || p > 1_000_000m || decimal.Round(p, 8) != p) throw new BusinessRuleException("The price must be more than 0, at most 1,000,000, with at most 8 decimals. Nothing was saved.");
        return p;
    }

    private static ItemResponse ToResponse(Item i, decimal balance, bool hasMovements = false, Price? price = null) => new()
    {
        Id = i.Id, Code = i.Code, Name = i.Name, Kind = i.Kind, Unit = i.Unit, UnitLabel = i.UnitLabel, HasMovements = hasMovements,
        SellPrice = price?.UnitPrice, SellPriceSetAt = price?.SetAt, MinStock = i.MinStock, Currency = i.Currency, IsActive = i.IsActive, Balance = balance, IsLow = balance < i.MinStock
    };
}
