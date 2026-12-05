using System.Data;
using Microsoft.EntityFrameworkCore;
using PerfumeFactory.Data;
using PerfumeFactory.Business.Dtos;
using PerfumeFactory.Data.Entities;

namespace PerfumeFactory.Business.Services;

/// <summary>Payments recorded against invoices.</summary>
public class PaymentService
{
    private readonly AppDbContext _db;
    private readonly AuditService _audit;
    public PaymentService(AppDbContext db, AuditService audit) { _db = db; _audit = audit; }

    /// <summary>Records a payment against a posted invoice. The sum of active payments can never pass the invoice total.</summary>
    public async Task<InvoiceResponse> AddPaymentAsync(int invoiceId, AddPaymentRequest req)
    {
        if (req.Amount <= 0 || decimal.Round(req.Amount, 2) != req.Amount) throw new BusinessRuleException("The payment must be more than 0 with at most 2 decimals.");
        if (req.PaymentDate == default) throw new BusinessRuleException("Payment date is required.");
        await using var tx = await _db.Database.BeginTransactionAsync(IsolationLevel.Serializable);
        var inv = await _db.Invoices.Include(i => i.Lines).Include(i => i.Payments).FirstOrDefaultAsync(i => i.Id == invoiceId) ?? throw new NotFoundException($"Invoice {invoiceId} not found.");
        if (inv.Status != InvoiceStatus.Posted) throw new BusinessRuleException($"Invoice {inv.Number} is cancelled. Payments cannot be added.");
        var total = inv.Lines.Sum(l => InvoiceMapping.Line(l.Quantity, l.UnitPrice));
        var paid = inv.Payments.Where(p => p.CancelledAt == null).Sum(p => p.Amount);
        if (paid + req.Amount > total) throw new BusinessRuleException($"Recorded payments ({paid}) plus {req.Amount} would be more than the invoice total ({total}).");
        _db.Payments.Add(new Payment
        {
            Direction = inv.Type == InvoiceType.Sale ? PaymentDirection.In : PaymentDirection.Out, Amount = req.Amount, PaymentDate = req.PaymentDate,
            Method = PaymentMethod.Cash, PartyId = inv.PartyId, InvoiceId = inv.Id, Note = string.IsNullOrWhiteSpace(req.Note) ? null : req.Note.Trim()
        });
        if (req.ConfirmsBalance) inv.PaidBasisConfirmed = true;
        await _db.SaveChangesAsync();
        await tx.CommitAsync();
        return await InvoiceMapping.LoadAsync(_db, invoiceId);
    }

    /// <summary>Changes the amount, date or note of an active payment on a posted invoice. The sum of active payments still cannot pass the invoice total.</summary>
    public async Task<InvoiceResponse> UpdatePaymentAsync(int paymentId, AddPaymentRequest req)
    {
        if (req.Amount <= 0 || decimal.Round(req.Amount, 2) != req.Amount) throw new BusinessRuleException("The payment must be more than 0 with at most 2 decimals.");
        if (req.PaymentDate == default) throw new BusinessRuleException("Payment date is required.");
        var note = string.IsNullOrWhiteSpace(req.Note) ? null : req.Note.Trim();
        if ((note?.Length ?? 0) > 300) throw new BusinessRuleException("The note is too long (300 characters at most).");
        await using var tx = await _db.Database.BeginTransactionAsync(IsolationLevel.Serializable);
        var p = await _db.Payments.FirstOrDefaultAsync(x => x.Id == paymentId) ?? throw new NotFoundException($"Payment {paymentId} not found.");
        if (p.InvoiceId == null) throw new BusinessRuleException("This payment is not linked to an invoice.");
        if (p.CancelledAt != null) throw new BusinessRuleException("This payment record was cancelled and cannot be edited.");
        var inv = await _db.Invoices.Include(i => i.Lines).Include(i => i.Payments).FirstAsync(i => i.Id == p.InvoiceId);
        if (inv.Status != InvoiceStatus.Posted) throw new BusinessRuleException($"Invoice {inv.Number} is cancelled. Payments cannot be edited.");
        var total = inv.Lines.Sum(l => InvoiceMapping.Line(l.Quantity, l.UnitPrice));
        var others = inv.Payments.Where(x => x.CancelledAt == null && x.Id != paymentId).Sum(x => x.Amount);
        if (others + req.Amount > total) throw new BusinessRuleException($"Other payments ({others}) plus {req.Amount} would be more than the invoice total ({total}).");
        var before = new { inv.Number, p.Amount, p.PaymentDate, p.Note };
        p.Amount = req.Amount; p.PaymentDate = req.PaymentDate; p.Note = note;
        await _db.SaveChangesAsync();
        await tx.CommitAsync();
        await _audit.RecordAsync("Update", "Payment", paymentId, before, $"{req.Amount}");
        return await InvoiceMapping.LoadAsync(_db, p.InvoiceId.Value);
    }

    /// <summary>Marks a payment record as cancelled (entered wrongly). Kept for the trail, not counted. It does not record a refund. Once only.</summary>
    public async Task<InvoiceResponse> CancelPaymentAsync(int paymentId, string? reason)
    {
        await using var tx = await _db.Database.BeginTransactionAsync(IsolationLevel.Serializable);
        var p = await _db.Payments.FirstOrDefaultAsync(x => x.Id == paymentId) ?? throw new NotFoundException($"Payment {paymentId} not found.");
        if (p.InvoiceId == null) throw new BusinessRuleException("This payment is not linked to an invoice.");
        if (p.CancelledAt != null) throw new BusinessRuleException("This payment record was already cancelled.");
        reason = reason?.Trim();
        if ((reason?.Length ?? 0) > 300) throw new BusinessRuleException("The reason is too long (300 characters at most).");
        p.CancelledAt = DateTime.UtcNow; p.CancelReason = string.IsNullOrEmpty(reason) ? null : reason;
        // The record was wrong, so what was really paid is no longer known. The remaining balance becomes "not confirmed" until the owner confirms it again.
        var inv = await _db.Invoices.FirstAsync(i => i.Id == p.InvoiceId);
        inv.PaidBasisConfirmed = false;
        await _db.SaveChangesAsync();
        await tx.CommitAsync();
        await _audit.RecordAsync("Cancel", "Payment", paymentId, new { inv.Number, p.Amount, p.PaymentDate, p.Note }, p.CancelReason);
        return await InvoiceMapping.LoadAsync(_db, p.InvoiceId.Value);
    }

    /// <summary>The owner states that the active recorded payments are all the payments made (zero included). Makes the remaining balance definite.</summary>
    public async Task<InvoiceResponse> ConfirmPaymentsAsync(int invoiceId)
    {
        await using var tx = await _db.Database.BeginTransactionAsync(IsolationLevel.Serializable);
        var inv = await _db.Invoices.FirstOrDefaultAsync(i => i.Id == invoiceId) ?? throw new NotFoundException($"Invoice {invoiceId} not found.");
        if (inv.Status != InvoiceStatus.Posted) throw new BusinessRuleException($"Invoice {inv.Number} is cancelled.");
        if (inv.PaidBasisConfirmed) throw new BusinessRuleException("The payments of this invoice are already confirmed.");
        inv.PaidBasisConfirmed = true;
        await _db.SaveChangesAsync();
        await tx.CommitAsync();
        return await InvoiceMapping.LoadAsync(_db, invoiceId);
    }
}
