using System.Data;
using Microsoft.EntityFrameworkCore;
using PerfumeFactory.Data;
using PerfumeFactory.Business.Dtos;
using PerfumeFactory.Data.Entities;

namespace PerfumeFactory.Business.Services;

/// <summary>Shared helpers for the invoice services: line maths, the response model and the audit snapshot.</summary>
public static class InvoiceMapping
{
    public const string CancelPrefix = "إلغاء فاتورة ";

    public static decimal Line(decimal q, decimal p) => Math.Round(q * p, 2, MidpointRounding.AwayFromZero);

    public static async Task<InvoiceResponse> LoadAsync(AppDbContext db, int id)
    {
        var inv = await db.Invoices.AsNoTracking().Include(i => i.Party).Include(i => i.Payments).Include(i => i.Lines).ThenInclude(l => l.Item)
                      .FirstOrDefaultAsync(i => i.Id == id) ?? throw new NotFoundException($"Invoice {id} not found.");
        return ToResponse(inv);
    }

    /// <summary>The invoice as it is now, in a form that is readable in the audit trail (item codes instead of ids).</summary>
    public static async Task<object> SnapshotAsync(AppDbContext _db, Invoice inv, IEnumerable<InvoiceLine> lines, IEnumerable<Payment> payments)
    {
        var lineList = lines.ToList();
        var ids = lineList.Select(l => l.ItemId).Distinct().ToList();
        var codes = await _db.Items.AsNoTracking().Where(i => ids.Contains(i.Id)).ToDictionaryAsync(i => i.Id, i => i.Code);
        var partyName = await _db.Parties.AsNoTracking().Where(p => p.Id == inv.PartyId).Select(p => p.Name).FirstOrDefaultAsync();
        return new
        {
            inv.Number, inv.Type, inv.Status, inv.Currency, Party = partyName, inv.InvoiceDate, inv.Notes,
            Lines = lineList.Select(l => new { Item = codes.GetValueOrDefault(l.ItemId), l.Quantity, l.UnitPrice }),
            Payments = payments.Select(p => new { p.Amount, p.PaymentDate, p.Note, Cancelled = p.CancelledAt != null })
        };
    }

    /// <summary>The one rule for payment state: nothing recorded = Unpaid, the recorded payments cover the total = Paid, anything in between = Partial.</summary>
    public static InvoicePaymentStatus PaymentStatusOf(decimal total, decimal paid)
        => paid <= 0 ? InvoicePaymentStatus.Unpaid : paid >= total ? InvoicePaymentStatus.Paid : InvoicePaymentStatus.Partial;

    /// <summary>What is still owed on the invoice: the total minus the recorded payments, never negative.</summary>
    public static decimal RemainingOf(decimal total, decimal paid) => total - paid > 0 ? total - paid : 0m;

    public static InvoiceResponse ToResponse(Invoice i)
    {
        var lines = i.Lines.OrderBy(l => l.Id).Select(l => new InvoiceLineResponse
        {
            ItemId = l.ItemId, ItemCode = l.Item?.Code ?? "", ItemName = l.Item?.Name ?? "", Unit = l.Item?.Unit ?? "", UnitLabel = l.UnitLabel ?? l.Item?.UnitLabel,
            Quantity = l.Quantity, UnitPrice = l.UnitPrice, LineTotal = Line(l.Quantity, l.UnitPrice)
        }).ToList();
        var total = lines.Sum(l => l.LineTotal);
        var paid = i.Payments.Where(p => p.CancelledAt == null).Sum(p => p.Amount);
        return new InvoiceResponse
        {
            Id = i.Id, Number = i.Number, Type = i.Type, PartyId = i.PartyId, PartyName = i.Party?.Name ?? "", PartyCountry = i.Party?.Country, PartyPhone = i.Party?.Phone, PartyAddress = i.Party?.Address, InvoiceDate = i.InvoiceDate,
            Status = i.Status, Currency = i.Currency, Notes = i.Notes, Total = total, Lines = lines,
            PaidRecorded = paid, PaymentStatus = PaymentStatusOf(total, paid), Remaining = RemainingOf(total, paid),
            Payments = i.Payments.OrderBy(p => p.Id).Select(p => new PaymentRow { Id = p.Id, Amount = p.Amount, PaymentDate = p.PaymentDate, Note = p.Note, Cancelled = p.CancelledAt != null, CancelReason = p.CancelReason }).ToList()
        };
    }
}
