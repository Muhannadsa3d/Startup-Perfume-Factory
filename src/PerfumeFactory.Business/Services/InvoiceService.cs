using System.Data;
using Microsoft.EntityFrameworkCore;
using PerfumeFactory.Data;
using PerfumeFactory.Business.Dtos;
using PerfumeFactory.Data.Entities;

namespace PerfumeFactory.Business.Services;

public class InvoiceService
{
    private readonly AppDbContext _db;
    private readonly StockService _stock;
    private readonly AuditService _audit;
    public InvoiceService(AppDbContext db, StockService stock, AuditService audit) { _db = db; _stock = stock; _audit = audit; }

    

    /// <summary>Saves the invoice (posted) and its stock movements together. If any line fails, nothing is saved.</summary>
    public async Task<InvoiceResponse> CreateAsync(CreateInvoiceRequest req)
    {
        if (!Enum.IsDefined(req.Type)) throw new BusinessRuleException("Type is not valid.");
        if (req.InvoiceDate == default) throw new BusinessRuleException("InvoiceDate is required.");
        if (req.Lines == null || req.Lines.Count == 0) throw new BusinessRuleException("The invoice needs at least one line.");
        ValidateLines(req);

        var invTotal = req.Lines.Sum(l => InvoiceMapping.Line(l.Quantity, l.UnitPrice));
        if (!Enum.IsDefined(req.PaymentMode)) throw new BusinessRuleException("Payment mode is not valid.");
        if (req.PaymentMode == InvoicePaymentMode.Partial)
        {
            if (req.PaidAmount is not decimal pa || pa <= 0) throw new BusinessRuleException("Write the amount paid.");
            if (decimal.Round(pa, 2) != pa) throw new BusinessRuleException("The amount paid has at most 2 decimals.");
            if (pa > invTotal) throw new BusinessRuleException($"The amount paid ({pa}) is more than the invoice total ({invTotal}).");
        }
        await using var tx = await _db.Database.BeginTransactionAsync(IsolationLevel.Serializable);
        var party = await ResolvePartyAsync(req);

        var lineItemIds = await ResolveLineItemsAsync(req);

        var inv = new Invoice
        {
            Number = await NextNumberAsync(req.Type, req.InvoiceDate.Year), Type = req.Type, PartyId = party.Id,
            InvoiceDate = req.InvoiceDate, Status = InvoiceStatus.Posted, Currency = Currencies.Normalize(req.Currency), PaidBasisConfirmed = req.PaymentMode != InvoicePaymentMode.Unrecorded,
            Notes = string.IsNullOrWhiteSpace(req.Notes) ? null : req.Notes.Trim()
        };
        for (var k = 0; k < req.Lines.Count; k++) { var l = req.Lines[k]; inv.Lines.Add(new InvoiceLine { ItemId = lineItemIds[k], Quantity = l.Quantity, UnitPrice = l.UnitPrice, UnitLabel = ItemService.CleanLabel(l.UnitLabel) }); }
        _db.Invoices.Add(inv);
        await _db.SaveChangesAsync();
        var paidNow = req.PaymentMode == InvoicePaymentMode.Full ? invTotal : req.PaymentMode == InvoicePaymentMode.Partial ? req.PaidAmount!.Value : 0m;
        if (paidNow > 0)
        {
            _db.Payments.Add(new Payment
            {
                Direction = req.Type == InvoiceType.Sale ? PaymentDirection.In : PaymentDirection.Out, Amount = paidNow, PaymentDate = inv.InvoiceDate,
                Method = PaymentMethod.Cash, PartyId = party.Id, InvoiceId = inv.Id, Note = "مع الفاتورة " + inv.Number
            });
            await _db.SaveChangesAsync();
        }
        // Second check against what the database really stored (computed column). Mismatch rolls everything back.
        for (var k = 0; k < inv.Lines.Count; k++)
            if (_db.Database.IsSqlServer() && req.Lines[k].ExpectedLineTotal is decimal want && inv.Lines.ElementAt(k).LineTotal != want)
                throw new BusinessRuleException("Stored line total differs from the expected total. Nothing was saved.");

        var li = -1;
        foreach (var l in inv.Lines)
        {
            li++;
            var isPurchase = req.Type == InvoiceType.Purchase;
            var item = await _db.Items.AsNoTracking().FirstOrDefaultAsync(i => i.Id == l.ItemId) ?? throw new NotFoundException($"Item {l.ItemId} not found.");
            await _stock.ApplyAsync(new CreateMovementRequest
            {
                ItemId = l.ItemId, Type = isPurchase ? MovementType.In : MovementType.Out,
                Source = isPurchase ? MovementSource.Purchase : MovementSource.Sale, Quantity = l.Quantity,
                // A priced AED purchase records its unit price as the known cost. A zero price, or a price in another currency, is an unknown cost (never converted).
                UnitCost = isPurchase && l.UnitPrice > 0 && inv.Currency == Currencies.Base ? l.UnitPrice : null,
                MovementDate = inv.InvoiceDate, Note = "فاتورة " + inv.Number,
                UnitLabel = req.Lines[li].UnitLabel
            }, l.Id, false);
        }
        for (var k = 0; k < req.Lines.Count; k++)   // same transaction as the invoice: last saved line of an item wins
            if (req.Lines[k].SaveAsItemPrice) await PriceService.SetForItemAsync(_db, req.Lines[k].ItemId, req.Lines[k].UnitPrice);
        await _db.SaveChangesAsync();
        await tx.CommitAsync();
        await _audit.RecordAsync("Create", "Invoice", inv.Id, null, inv.Number);
        return await GetAsync(inv.Id);
    }

    private static void ValidateLines(CreateInvoiceRequest req)
    {
        if (!Enum.IsDefined(req.Type)) throw new BusinessRuleException("Type is not valid.");
        if (req.InvoiceDate == default) throw new BusinessRuleException("InvoiceDate is required.");
        if (req.Lines == null || req.Lines.Count == 0) throw new BusinessRuleException("The invoice needs at least one line.");
        foreach (var l in req.Lines)
        {
            if (l.Quantity <= 0) throw new BusinessRuleException("Quantity must be more than 0.");
            if (l.UnitPrice < 0) throw new BusinessRuleException("UnitPrice cannot be negative.");
            if (l.Quantity > 999_999_999m || decimal.Round(l.Quantity, 3) != l.Quantity)
                throw new BusinessRuleException("Quantity must be at most 999,999,999 with at most 3 decimals.");
            if (l.UnitPrice > 1_000_000m || decimal.Round(l.UnitPrice, 8) != l.UnitPrice)
                throw new BusinessRuleException("UnitPrice must be at most 1,000,000 with at most 8 decimals.");
            ItemService.CleanLabel(l.UnitLabel);
            if (l.SaveAsItemPrice)
            {
                if (req.Type != InvoiceType.Sale) throw new BusinessRuleException("Saving an item price is only for sale lines. Nothing was saved.");
                ItemService.CheckPrice(l.UnitPrice);
            }
            if (l.ExpectedLineTotal is decimal et && (decimal.Round(et, 2) != et || InvoiceMapping.Line(l.Quantity, l.UnitPrice) != et))
                throw new BusinessRuleException($"Line total mismatch: quantity x price gives {InvoiceMapping.Line(l.Quantity, l.UnitPrice)}, but {et} was expected. Nothing was saved.");
        }

    }

    private async Task<Party> ResolvePartyAsync(CreateInvoiceRequest req)
    {
        Party party;
        if (req.PartyId > 0) party = await _db.Parties.FirstOrDefaultAsync(p => p.Id == req.PartyId) ?? throw new NotFoundException($"Party {req.PartyId} not found.");
        else
        {
            var nm = (req.PartyName ?? "").Trim();
            if (nm.Length == 0 && req.Type == InvoiceType.Sale) throw new BusinessRuleException("Write the customer name.");
            if (nm.Length == 0) nm = "بدون مورد";   // a purchase does not need a supplier: it goes under this default supplier
            var key = nm.ToLower();
            var found = (await _db.Parties.Where(p => p.Name.ToLower() == key).ToListAsync()).OrderByDescending(p => p.IsActive).ThenBy(p => p.Id).FirstOrDefault(p => p.IsActive);
            party = found
                    ?? _db.Parties.Add(new Party { Name = nm, Type = req.Type == InvoiceType.Sale ? PartyType.Customer : PartyType.Supplier, IsActive = true }).Entity;
            var ph = string.IsNullOrWhiteSpace(req.PartyPhone) ? null : req.PartyPhone.Trim();
            var ad = string.IsNullOrWhiteSpace(req.PartyAddress) ? null : req.PartyAddress.Trim();
            if (ph != null) party.Phone = ph;
            if (ad != null) party.Address = ad;
            if (party.Id == 0) await _db.SaveChangesAsync();   // new party: saved in the same transaction as the invoice, undone if the invoice fails
        }
        if (!party.IsActive) throw new BusinessRuleException($"'{party.Name}' is inactive.");
        if (req.Type == InvoiceType.Purchase && party.Type == PartyType.Customer)
            throw new BusinessRuleException($"'{party.Name}' is a customer. A purchase needs a supplier.");
        if (req.Type == InvoiceType.Sale && party.Type == PartyType.Supplier)
            throw new BusinessRuleException($"'{party.Name}' is a supplier. A sale needs a customer.");

        return party;
    }

    private async Task<int[]> ResolveLineItemsAsync(CreateInvoiceRequest req)
    {
        // Purchase lines with a typed new item: create it now, in this same transaction (undone if the invoice fails).
        var lineItemIds = new int[req.Lines.Count];
        for (var k = 0; k < req.Lines.Count; k++)
        {
            var ni = req.Lines[k].NewItem;
            if (ni == null)
            {
                var iid = req.Lines[k].ItemId;
                if (!await _db.Items.AnyAsync(i => i.Id == iid)) throw new NotFoundException($"Item {iid} not found.");
                lineItemIds[k] = iid; continue;
            }
            if (req.Type != InvoiceType.Purchase) throw new NotFoundException("Item 0 not found.");   // a sale never creates items
            lineItemIds[k] = await ResolveNewItemAsync(ni);
        }

        return lineItemIds;
    }

    /// <summary>Finds the item with this name (case-insensitive, same unit) or creates it. Never creates a duplicate name.</summary>
    private async Task<int> ResolveNewItemAsync(NewItemRequest ni)
    {
        var name = string.Join(" ", (ni.Name ?? "").Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        if (name.Length == 0) throw new BusinessRuleException("Write the item name.");
        if (name.Length > 200) throw new BusinessRuleException("Item name is too long (200 characters at most).");
        var label = ItemService.CleanLabel(ni.UnitLabel);
        if (label == null) throw new BusinessRuleException("Unit is required. Type it as you like (for example kg, g, bottle).");
        var key = name.ToLower();
        var same = (await _db.Items.ToListAsync()).FirstOrDefault(i => i.Name.Trim().ToLower() == key);
        if (same != null)
        {
            if (!same.IsActive) throw new BusinessRuleException($"The item '{same.Name}' already exists but is inactive.");
            if (same.Unit != "pcs" || !string.Equals((same.UnitLabel ?? "").Trim(), label, StringComparison.OrdinalIgnoreCase))
                throw new BusinessRuleException($"The item '{same.Name}' already exists with unit '{(same.Unit == "g" ? "g" : same.UnitLabel)}'. Pick it from the list, or use that unit.");
            return same.Id;
        }
        var code = (ni.Code ?? "").Trim();
        if (code.Length > 30) throw new BusinessRuleException("Code is at most 30 characters.");
        if (code.Length > 0)
        {
            if (await _db.Items.AnyAsync(i => i.Code == code)) throw new BusinessRuleException($"An item with code '{code}' already exists.");
        }
        else
        {
            var codes = await _db.Items.Where(i => i.Code.StartsWith("IT-")).Select(i => i.Code).ToListAsync();
            var max = codes.Select(c => int.TryParse(c[3..], out var v) ? v : 0).DefaultIfEmpty(0).Max();
            code = "IT-" + (max + 1).ToString("0000");
            while (await _db.Items.AnyAsync(i => i.Code == code)) code = "IT-" + (++max + 1).ToString("0000");
        }
        var item = new Item { Code = code, Name = name, Kind = ItemKind.RawMaterial, Unit = "pcs", MinStock = 0, UnitLabel = label };
        _db.Items.Add(item);
        await _db.SaveChangesAsync();
        return item.Id;
    }

    private async Task<string> NextNumberAsync(InvoiceType t, int year)
    {
        var prefix = (t == InvoiceType.Sale ? "S-" : "P-") + year + "-";
        var existing = await _db.Invoices.Where(i => i.Number.StartsWith(prefix)).Select(i => i.Number).ToListAsync();
        var max = existing.Select(n => int.TryParse(n[prefix.Length..], out var v) ? v : 0).DefaultIfEmpty(0).Max();
        return prefix + (max + 1).ToString("0000");
    }

    public Task<InvoiceResponse> GetAsync(int id) => InvoiceMapping.LoadAsync(_db, id);

    public async Task<List<InvoiceResponse>> ListAsync(InvoiceType? type, int? partyId, DateOnly? from, DateOnly? to, int take)
    {
        take = Math.Clamp(take, 1, 500);
        var q = _db.Invoices.AsNoTracking().Include(i => i.Party).Include(i => i.Payments).Include(i => i.Lines).ThenInclude(l => l.Item).AsQueryable();
        if (type.HasValue) q = q.Where(i => i.Type == type.Value);
        if (partyId.HasValue) q = q.Where(i => i.PartyId == partyId.Value);
        if (from.HasValue) q = q.Where(i => i.InvoiceDate >= from.Value);
        if (to.HasValue) q = q.Where(i => i.InvoiceDate <= to.Value);
        var rows = await q.OrderByDescending(i => i.InvoiceDate).ThenByDescending(i => i.Id).Take(take).ToListAsync();
        return rows.Select(InvoiceMapping.ToResponse).ToList();
    }

    // ---- edit and delete (3.7.5) ----------------------------------------------------------------


    /// <summary>Edits a posted invoice: the old stock effect is removed and the new one applied, all in one transaction. Payments are not touched (they stay as recorded).</summary>
    public async Task<InvoiceResponse> UpdateAsync(int id, CreateInvoiceRequest req)
    {
        ValidateLines(req);
        await using var tx = await _db.Database.BeginTransactionAsync(IsolationLevel.Serializable);
        var inv = await _db.Invoices.Include(i => i.Lines).Include(i => i.Payments).FirstOrDefaultAsync(i => i.Id == id) ?? throw new NotFoundException($"Invoice {id} not found.");
        if (inv.Status == InvoiceStatus.Cancelled) throw new BusinessRuleException($"Invoice {inv.Number} is cancelled and cannot be edited.");
        if (req.Type != inv.Type) throw new BusinessRuleException("The invoice type cannot be changed.");
        var newTotal = req.Lines.Sum(l => InvoiceMapping.Line(l.Quantity, l.UnitPrice));
        var paid = inv.Payments.Where(p => p.CancelledAt == null).Sum(p => p.Amount);
        if (paid > newTotal) throw new BusinessRuleException($"Recorded payments ({paid}) are more than the new invoice total ({newTotal}). Cancel a payment record first.");
        var party = req.PartyId > 0 && req.PartyId == inv.PartyId
            ? await _db.Parties.FirstAsync(x => x.Id == inv.PartyId)      // unchanged party: kept even if it was deleted from the list since
            : await ResolvePartyAsync(req);
        var itemIds = await ResolveLineItemsAsync(req);
        var before = await InvoiceMapping.SnapshotAsync(_db, inv, inv.Lines.ToList(), inv.Payments.ToList());

        var affected = inv.Lines.Select(l => l.ItemId).Concat(itemIds).Distinct().ToList();
        var oldLineIds = inv.Lines.Select(l => (int?)l.Id).ToList();
        _db.StockMovements.RemoveRange(await _db.StockMovements.Where(m => m.InvoiceLineId != null && oldLineIds.Contains(m.InvoiceLineId)).ToListAsync());
        _db.InvoiceLines.RemoveRange(inv.Lines.ToList());
        inv.Lines.Clear();
        inv.PartyId = party.Id; inv.Party = party; inv.InvoiceDate = req.InvoiceDate;
        inv.Notes = string.IsNullOrWhiteSpace(req.Notes) ? null : req.Notes.Trim();
        for (var k = 0; k < req.Lines.Count; k++) inv.Lines.Add(new InvoiceLine { ItemId = itemIds[k], Quantity = req.Lines[k].Quantity, UnitPrice = req.Lines[k].UnitPrice, UnitLabel = ItemService.CleanLabel(req.Lines[k].UnitLabel) });
        foreach (var p in inv.Payments) p.PartyId = party.Id;
        await _db.SaveChangesAsync();
        for (var k = 0; k < inv.Lines.Count; k++)
            if (_db.Database.IsSqlServer() && req.Lines[k].ExpectedLineTotal is decimal want && inv.Lines.ElementAt(k).LineTotal != want)
                throw new BusinessRuleException("Stored line total differs from the expected total. Nothing was saved.");
        var isPurchase = inv.Type == InvoiceType.Purchase;
        var li = -1;
        foreach (var l in inv.Lines)
        {
            li++;
            try
            {
                await _stock.ApplyAsync(new CreateMovementRequest
                {
                    ItemId = l.ItemId, Type = isPurchase ? MovementType.In : MovementType.Out,
                    Source = isPurchase ? MovementSource.Purchase : MovementSource.Sale, Quantity = l.Quantity,
                    UnitCost = isPurchase && l.UnitPrice > 0 && inv.Currency == Currencies.Base ? l.UnitPrice : null,
                    MovementDate = inv.InvoiceDate, Note = "فاتورة " + inv.Number, UnitLabel = req.Lines[li].UnitLabel
                }, l.Id, false);
            }
            catch (BusinessRuleException ex) when (isPurchase && ex.Message.StartsWith("Not enough stock"))
            {   // the old purchase was taken out first, and the stock it gave was already sold
                var it = await _db.Items.AsNoTracking().FirstAsync(i => i.Id == l.ItemId);
                throw new BusinessRuleException($"Stock for '{it.Code}' would be negative ({await _stock.GetBalanceAsync(l.ItemId) + l.Quantity}). Nothing was saved.");
            }
        }
        for (var k = 0; k < req.Lines.Count; k++)
            if (req.Lines[k].SaveAsItemPrice)
            {
                if (!isPurchase) await PriceService.SetForItemAsync(_db, itemIds[k], req.Lines[k].UnitPrice);
                else throw new BusinessRuleException("Saving an item price is only for sale lines. Nothing was saved.");
            }
        await _db.SaveChangesAsync();
        foreach (var iid in affected)
        {
            var bal = await _stock.GetBalanceAsync(iid);
            if (bal < 0)
            {
                var it = await _db.Items.AsNoTracking().FirstAsync(i => i.Id == iid);
                throw new BusinessRuleException($"Stock for '{it.Code}' would be negative ({bal}). Nothing was saved.");
            }
        }
        await tx.CommitAsync();
        await _audit.RecordAsync("Update", "Invoice", id, before, inv.Number);
        return await GetAsync(id);
    }

    /// <summary>Cancels a posted invoice and reverses its stock. A cancelled purchase is refused if the stock was already used.</summary>
    public async Task<InvoiceResponse> CancelAsync(int id)
    {
        await using var tx = await _db.Database.BeginTransactionAsync(IsolationLevel.Serializable);
        var inv = await _db.Invoices.Include(i => i.Lines).FirstOrDefaultAsync(i => i.Id == id) ?? throw new NotFoundException($"Invoice {id} not found.");
        if (inv.Status == InvoiceStatus.Cancelled) throw new BusinessRuleException($"Invoice {inv.Number} is already cancelled.");
        // Recorded payments must be corrected first (each is cancelled with its own trail). Cancelling an invoice does not mean money was returned.
        if (await _db.Payments.AnyAsync(p => p.InvoiceId == id && p.CancelledAt == null))
            throw new BusinessRuleException($"Invoice {inv.Number} has payments recorded against it. Cancel those payment records first (this only corrects the record, it does not return money).");
        var today = DateOnly.FromDateTime(DateTime.Now);
        foreach (var l in inv.Lines)
        {
            var original = await _db.StockMovements.AsNoTracking().FirstOrDefaultAsync(m => m.InvoiceLineId == l.Id);
            var back = inv.Type == InvoiceType.Sale;     // a cancelled sale puts the goods back, a cancelled purchase takes them out
            await _stock.ApplyAsync(new CreateMovementRequest
            {
                ItemId = l.ItemId, Type = back ? MovementType.In : MovementType.Out, Source = MovementSource.Other, Quantity = l.Quantity,
                UnitCost = back ? original?.UnitCost : null, MovementDate = today, Note = InvoiceMapping.CancelPrefix + inv.Number
            }, null, true);
        }
        inv.Status = InvoiceStatus.Cancelled;
        await _db.SaveChangesAsync();
        await tx.CommitAsync();
        await _audit.RecordAsync("Cancel", "Invoice", id, null, inv.Number);
        return await GetAsync(id);
    }
}
