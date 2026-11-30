using Microsoft.EntityFrameworkCore;
using PerfumeFactory.Data;
using PerfumeFactory.Business.Dtos;
using PerfumeFactory.Data.Entities;

namespace PerfumeFactory.Business.Services;

/// <summary>The owner's price list (الأسعار). A price never changes an invoice, stock or cost by itself: it is only a suggestion the owner confirms on a form.</summary>
public class PriceService
{
    private readonly AppDbContext _db;
    private readonly ItemService _items;
    private readonly AuditService _audit;
    public PriceService(AppDbContext db, ItemService items, AuditService audit) { _db = db; _items = items; _audit = audit; }

    private static string CleanName(string? raw)
    {
        var t = string.Join(" ", (raw ?? "").Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        if (t.Length == 0) throw new BusinessRuleException("Write the product name. Nothing was saved.");
        if (t.Length > 200 || t.Any(char.IsControl)) throw new BusinessRuleException("The name must be at most 200 characters. Nothing was saved.");
        return t;
    }

    private static PriceResponse Map(Price p, string? code) => new() { Id = p.Id, Name = p.Name, UnitLabel = p.UnitLabel, ItemId = p.ItemId, ItemCode = code, UnitPrice = p.UnitPrice, SetAt = p.SetAt, IsActive = p.IsActive };

    public async Task<List<PriceResponse>> ListAsync()
    {
        var rows = await _db.Prices.AsNoTracking().Where(p => p.IsActive).OrderBy(p => p.Name).ToListAsync();
        var codes = await _db.Items.AsNoTracking().ToDictionaryAsync(i => i.Id, i => i.Code);
        return rows.Select(p => Map(p, p.ItemId is int id ? codes.GetValueOrDefault(id) : null)).ToList();
    }

    /// <summary>All versions of one entry, newest first (same stock item, or same name when not linked).</summary>
    public async Task<List<PriceResponse>> HistoryAsync(int id)
    {
        var p = await _db.Prices.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id) ?? throw new NotFoundException($"Price {id} not found.");
        var q = _db.Prices.AsNoTracking().AsQueryable();
        var rows = p.ItemId is int iid ? await q.Where(x => x.ItemId == iid).ToListAsync()
            : (await q.Where(x => x.ItemId == null).ToListAsync()).Where(x => string.Equals(x.Name, p.Name, StringComparison.OrdinalIgnoreCase)).ToList();
        return rows.OrderByDescending(x => x.Id).Select(x => Map(x, null)).ToList();
    }

    private async Task Validate(PriceRequest r, int? exceptId)
    {
        ItemService.CheckPrice(r.UnitPrice);
        if (r.ItemId is int iid)
        {
            if (!await _db.Items.AnyAsync(i => i.Id == iid)) throw new NotFoundException($"Item {iid} not found.");
            if (await _db.Prices.AnyAsync(p => p.IsActive && p.ItemId == iid && p.Id != exceptId))
                throw new BusinessRuleException("This stock item already has a price. Change that one instead. Nothing was saved.");
        }
        var key = CleanName(r.Name).ToLower();
        var same = (await _db.Prices.Where(p => p.IsActive && p.Id != exceptId).Select(p => p.Name).ToListAsync()).Any(n => n.ToLower() == key);
        if (same) throw new BusinessRuleException("A price with this name already exists. Nothing was saved.");
    }

    public async Task<PriceResponse> CreateAsync(PriceRequest r)
    {
        await Validate(r, null);
        var p = new Price { Name = CleanName(r.Name), UnitLabel = ItemService.CleanLabel(r.UnitLabel), ItemId = r.ItemId, UnitPrice = r.UnitPrice, SetAt = DateTime.Now, IsActive = true };
        _db.Prices.Add(p);
        await _db.SaveChangesAsync();
        return Map(p, null);
    }

    /// <summary>A change makes a new active version; the old row stays as history.</summary>
    public async Task<PriceResponse> UpdateAsync(int id, PriceRequest r)
    {
        var old = await _db.Prices.FirstOrDefaultAsync(p => p.Id == id && p.IsActive) ?? throw new NotFoundException($"Price {id} not found.");
        await Validate(r, id);
        var name = CleanName(r.Name); var label = ItemService.CleanLabel(r.UnitLabel);
        var typeLabel = r.TypeLabel == null ? null : ItemService.CleanLabel(r.TypeLabel);
        var before = new { old.Name, old.UnitLabel, old.ItemId, old.UnitPrice, old.SetAt };
        var sameCore = old.Name == name && old.UnitLabel == label && old.ItemId == r.ItemId && old.UnitPrice == r.UnitPrice;
        await using var tx = await _db.Database.BeginTransactionAsync();
        var kept = false;
        if (r.ItemId is int iid)
        {
            var item = await _db.Items.FirstOrDefaultAsync(i => i.Id == iid);
            if (item != null)
            {
                if (r.TypeLabel != null) item.TypeLabel = typeLabel;
                // unit follows the price only for the same linked item, pieces items, and only while the item has no movements
                if (old.ItemId == iid && label != old.UnitLabel && item.Unit == "pcs" && label != item.UnitLabel)
                {
                    if (await _db.StockMovements.AnyAsync(m => m.ItemId == iid)) kept = true;
                    else item.UnitLabel = label;
                }
            }
        }
        if (sameCore) { await _db.SaveChangesAsync(); await tx.CommitAsync(); var same = Map(old, null); same.ItemUnitKept = kept; return same; }
        old.IsActive = false;
        var p = new Price { Name = name, UnitLabel = label, ItemId = r.ItemId, UnitPrice = r.UnitPrice, SetAt = DateTime.Now, IsActive = true };
        _db.Prices.Add(p);
        await _db.SaveChangesAsync();
        await tx.CommitAsync();
        await _audit.RecordAsync("Update", "Price", id, before, name);
        var res = Map(p, null); res.ItemUnitKept = kept;
        return res;
    }

    public async Task RemoveAsync(int id)
    {
        var p = await _db.Prices.FirstOrDefaultAsync(x => x.Id == id && x.IsActive) ?? throw new NotFoundException($"Price {id} not found.");
        p.IsActive = false;
        await _db.SaveChangesAsync();
        await _audit.RecordAsync("Delete", "Price", id, new { p.Name, p.UnitLabel, p.ItemId, p.UnitPrice, p.SetAt });
    }

    /// <summary>One click: makes a stock item (no quantity, no cost) from an unlinked entry and links the entry to it.</summary>
    public async Task<PriceResponse> CreateItemAsync(int id, CreateItemFromPriceRequest? req = null)
    {
        var p = await _db.Prices.FirstOrDefaultAsync(x => x.Id == id && x.IsActive) ?? throw new NotFoundException($"Price {id} not found.");
        if (p.ItemId != null) throw new BusinessRuleException("This price is already linked to a stock item. Nothing was saved.");
        var unit = req?.UnitLabel == null ? p.UnitLabel : ItemService.CleanLabel(req.UnitLabel);
        if (unit == null) throw new BusinessRuleException("Write the unit (for example kg or bottle) on the price first. Nothing was saved.");
        var code = "PR-" + p.Id.ToString("0000");
        for (var n = 1; await _db.Items.AnyAsync(i => i.Code == code); n++) code = "PR-" + p.Id.ToString("0000") + "-" + n;
        await using var tx = await _db.Database.BeginTransactionAsync();
        var item = await _items.CreateAsync(new CreateItemRequest { Code = code, Name = p.Name, Kind = ItemKind.RawMaterial, Unit = "pcs", UnitLabel = unit, TypeLabel = req?.TypeLabel });
        p.ItemId = item.Id;
        if (p.UnitLabel != unit) p.UnitLabel = unit;
        await _db.SaveChangesAsync();
        await tx.CommitAsync();
        return Map(p, code);
    }

    /// <summary>Used by the sale-line checkbox. Same transaction as the invoice, caller saves. Creates the entry if the item has none.</summary>
    internal static async Task SetForItemAsync(AppDbContext db, int itemId, decimal unitPrice)
    {
        ItemService.CheckPrice(unitPrice);
        var item = await db.Items.AsNoTracking().FirstOrDefaultAsync(i => i.Id == itemId) ?? throw new NotFoundException($"Item {itemId} not found.");
        var old = await db.Prices.Where(p => p.IsActive && p.ItemId == itemId).ToListAsync();
        var name = old.FirstOrDefault()?.Name ?? item.Name;
        var label = old.FirstOrDefault()?.UnitLabel ?? item.UnitLabel;
        if (old.Count == 0 && (await db.Prices.Where(p => p.IsActive).Select(p => p.Name).ToListAsync()).Any(n => n.ToLower() == name.ToLower()))
            name = item.Name + " (" + item.Code + ")";
        foreach (var o in old) o.IsActive = false;
        db.Prices.Add(new Price { Name = name, UnitLabel = label, ItemId = itemId, UnitPrice = unitPrice, SetAt = DateTime.Now, IsActive = true });
    }
}
