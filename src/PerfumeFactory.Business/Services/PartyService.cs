using Microsoft.EntityFrameworkCore;
using PerfumeFactory.Data;
using PerfumeFactory.Business.Dtos;
using PerfumeFactory.Data.Entities;

namespace PerfumeFactory.Business.Services;

public class PartyService
{
    private readonly AppDbContext _db;
    private readonly AuditService _audit;
    public PartyService(AppDbContext db, AuditService audit) { _db = db; _audit = audit; }

    public async Task<List<PartyResponse>> ListAsync(PartyType? kind, bool includeInactive)
    {
        var q = _db.Parties.AsNoTracking().AsQueryable();
        if (!includeInactive) q = q.Where(p => p.IsActive);
        // A "Supplier" list also shows parties marked Both, and the same for "Customer".
        if (kind.HasValue && kind != PartyType.Both) q = q.Where(p => p.Type == kind.Value || p.Type == PartyType.Both);
        return (await q.OrderBy(p => p.Name).ToListAsync()).Select(ToResponse).ToList();
    }

    public async Task<PartyResponse> CreateAsync(PartyRequest req)
    {
        var name = Clean(req);
        if (await _db.Parties.AnyAsync(p => p.IsActive && p.Name == name && p.Type == req.Type))
            throw new BusinessRuleException($"A party named '{name}' with the same type already exists.");
        var p = new Party { Name = name, Type = req.Type, Phone = Blank(req.Phone), Address = Blank(req.Address), Country = Blank(req.Country), IsActive = true };
        _db.Parties.Add(p);
        await _db.SaveChangesAsync();
        return ToResponse(p);
    }

    public async Task<PartyResponse> UpdateAsync(int id, PartyRequest req)
    {
        var p = await _db.Parties.FirstOrDefaultAsync(x => x.Id == id) ?? throw new NotFoundException($"Party {id} not found.");
        var name = Clean(req);
        if (p.Type != req.Type)
        {
            // Changing the type must not strand existing invoices (a supplier that has purchases cannot stop being one).
            var hasPurchase = await _db.Invoices.AnyAsync(i => i.PartyId == id && i.Type == InvoiceType.Purchase);
            var hasSale = await _db.Invoices.AnyAsync(i => i.PartyId == id && i.Type == InvoiceType.Sale);
            if ((hasPurchase && req.Type == PartyType.Customer) || (hasSale && req.Type == PartyType.Supplier))
                throw new BusinessRuleException("This party already has invoices of the other kind. Use type 'Both'.");
        }
        var before = new { p.Name, p.Type, p.Phone, p.Address, p.Country, p.IsActive };
        p.Name = name; p.Type = req.Type; p.Phone = Blank(req.Phone); p.Address = Blank(req.Address); p.Country = Blank(req.Country); p.IsActive = req.IsActive;
        await _db.SaveChangesAsync();
        await _audit.RecordAsync("Update", "Party", id, before, name);
        return ToResponse(p);
    }

    /// <summary>Deletes a supplier or customer. With no invoices or payments the row is removed. With any, the row is hidden (inactive) and the old invoices keep showing the name.</summary>
    public async Task<PartyDeleteResult> DeleteAsync(int id)
    {
        var p = await _db.Parties.FirstOrDefaultAsync(x => x.Id == id) ?? throw new NotFoundException($"Party {id} not found.");
        var used = await _db.Invoices.AnyAsync(i => i.PartyId == id) || await _db.Payments.AnyAsync(x => x.PartyId == id);
        var before = new { p.Name, p.Type, p.Phone, p.Address, p.Country, p.IsActive };
        if (!used) _db.Parties.Remove(p);
        else p.IsActive = false;
        await _db.SaveChangesAsync();
        await _audit.RecordAsync(used ? "Hide" : "Delete", "Party", id, before, p.Name);
        return new PartyDeleteResult { Name = p.Name, Removed = !used };
    }

    private static string Clean(PartyRequest req)
    {
        var name = (req.Name ?? "").Trim();
        if (name.Length == 0) throw new BusinessRuleException("Name is required.");
        if (!Enum.IsDefined(req.Type)) throw new BusinessRuleException("Type is not valid.");
        return name;
    }
    private static string? Blank(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();
    private static PartyResponse ToResponse(Party p) => new() { Id = p.Id, Name = p.Name, Type = p.Type, Phone = p.Phone, Address = p.Address, Country = p.Country, IsActive = p.IsActive };
}
