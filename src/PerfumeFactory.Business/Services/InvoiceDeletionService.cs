using System.Data;
using Microsoft.EntityFrameworkCore;
using PerfumeFactory.Data;
using PerfumeFactory.Business.Dtos;
using PerfumeFactory.Data.Entities;

namespace PerfumeFactory.Business.Services;

/// <summary>Deleting an invoice together with its lines, payments and stock movements.</summary>
public class InvoiceDeletionService
{
    private static readonly TimeSpan CreatedTogether = TimeSpan.FromSeconds(120);
    private readonly AppDbContext _db;
    private readonly StockService _stock;
    private readonly AuditService _audit;
    public InvoiceDeletionService(AppDbContext db, StockService stock, AuditService audit) { _db = db; _stock = stock; _audit = audit; }

    private sealed class DeletePlan
    {
        public Invoice Invoice = null!;
        public List<StockMovement> Movements = new();
        public List<Payment> Payments = new();
        public List<Item> ItemsToRemove = new();
        public Party? PartyToRemove;
        public List<InvoiceDeleteNegative> Negative = new();
    }

    private async Task<DeletePlan> PlanDeleteAsync(int id)
    {
        var inv = await _db.Invoices.Include(i => i.Lines).Include(i => i.Party).FirstOrDefaultAsync(i => i.Id == id) ?? throw new NotFoundException($"Invoice {id} not found.");
        var plan = new DeletePlan { Invoice = inv };
        var lineIds = inv.Lines.Select(l => (int?)l.Id).ToList();
        var cancelNote = InvoiceMapping.CancelPrefix + inv.Number;
        plan.Movements = await _db.StockMovements.Where(m => (m.InvoiceLineId != null && lineIds.Contains(m.InvoiceLineId)) || (m.InvoiceLineId == null && m.Note == cancelNote)).ToListAsync();
        plan.Payments = await _db.Payments.Where(p => p.InvoiceId == id).ToListAsync();
        var removedIds = plan.Movements.Select(m => m.Id).ToHashSet();
        var itemIds = inv.Lines.Select(l => l.ItemId).Distinct().ToList();
        foreach (var iid in itemIds)
        {
            var item = await _db.Items.FirstAsync(i => i.Id == iid);
            var bal = await _stock.GetBalanceAsync(iid);
            var removed = plan.Movements.Where(m => m.ItemId == iid).Sum(m => m.Type == MovementType.Out ? -m.Quantity : m.Quantity);
            var after = bal - removed;
            if (after < 0) plan.Negative.Add(new InvoiceDeleteNegative { ItemCode = item.Code, ItemName = item.Name, BalanceAfter = after });
            // A typed new item that only this purchase used goes away with it.
            if (inv.Type == InvoiceType.Purchase)
            {
                var together = inv.CreatedAt - item.CreatedAt;
                if (together >= TimeSpan.FromSeconds(-2) && together <= CreatedTogether
                    && !await _db.StockMovements.AnyAsync(m => m.ItemId == iid && !removedIds.Contains(m.Id))
                    && !await _db.InvoiceLines.AnyAsync(l => l.ItemId == iid && l.InvoiceId != id)
                    && !await _db.Prices.AnyAsync(p => p.ItemId == iid))
                    plan.ItemsToRemove.Add(item);
            }
        }
        if (inv.Type == InvoiceType.Purchase && inv.Party != null)
        {
            var together = inv.CreatedAt - inv.Party.CreatedAt;
            if (together >= TimeSpan.FromSeconds(-2) && together <= CreatedTogether
                && !await _db.Invoices.AnyAsync(i => i.PartyId == inv.PartyId && i.Id != id)
                && !await _db.Payments.AnyAsync(p => p.PartyId == inv.PartyId && (p.InvoiceId == null || p.InvoiceId != id)))
                plan.PartyToRemove = inv.Party;
        }
        return plan;
    }

    private static InvoiceDeletePreview ToPreview(DeletePlan p) => new()
    {
        Number = p.Invoice.Number, Type = p.Invoice.Type, Status = p.Invoice.Status,
        PaymentsCount = p.Payments.Count(x => x.CancelledAt == null), MovementsCount = p.Movements.Count,
        RemovedItems = p.ItemsToRemove.Select(i => i.Name).ToList(), RemovedParty = p.PartyToRemove?.Name, Negative = p.Negative
    };

    /// <summary>What deleting would do, without doing it.</summary>
    public async Task<InvoiceDeletePreview> DeletePreviewAsync(int id) => ToPreview(await PlanDeleteAsync(id));

    /// <summary>Deletes the invoice, its lines, its payments and its stock movements in one transaction. Refused if a stock balance would go below zero.</summary>
    public async Task<InvoiceDeletePreview> DeleteAsync(int id)
    {
        await using var tx = await _db.Database.BeginTransactionAsync(IsolationLevel.Serializable);
        var plan = await PlanDeleteAsync(id);
        if (plan.Negative.Count > 0)
        {
            var n = plan.Negative[0];
            throw new BusinessRuleException($"Stock for '{n.ItemCode}' would be negative ({n.BalanceAfter}). Nothing was deleted.");
        }
        var result = ToPreview(plan);
        var before = await InvoiceMapping.SnapshotAsync(_db, plan.Invoice, plan.Invoice.Lines.ToList(), plan.Payments);
        var removedWith = new { Items = result.RemovedItems, Party = result.RemovedParty, Movements = plan.Movements.Count };
        _db.StockMovements.RemoveRange(plan.Movements);
        _db.Payments.RemoveRange(plan.Payments);
        _db.InvoiceLines.RemoveRange(plan.Invoice.Lines.ToList());
        _db.Invoices.Remove(plan.Invoice);
        await _db.SaveChangesAsync();
        if (plan.ItemsToRemove.Count > 0) _db.Items.RemoveRange(plan.ItemsToRemove);
        if (plan.PartyToRemove != null) _db.Parties.Remove(plan.PartyToRemove);
        await _db.SaveChangesAsync();
        await tx.CommitAsync();
        await _audit.RecordAsync("Delete", "Invoice", id, new { Invoice = before, AlsoRemoved = removedWith }, result.Number);
        return result;
    }
}
