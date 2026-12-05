using Microsoft.EntityFrameworkCore;
using PerfumeFactory.Data;
using PerfumeFactory.Business.Dtos;
using PerfumeFactory.Data.Entities;

namespace PerfumeFactory.Business.Services;

/// <summary>Factory operating expenses (salaries, rent, electricity). Inventory purchases are invoices; the list also reports them next to the expenses, by invoice amount, without adding them into the expense total or profit.</summary>
public class ExpenseService
{
    private readonly AppDbContext _db;
    private readonly AuditService _audit;
    public ExpenseService(AppDbContext db, AuditService audit) { _db = db; _audit = audit; }

    public async Task<ExpenseListResponse> ListAsync(DateOnly from, DateOnly to, bool includeCancelled = false)
    {
        var rows = await _db.Expenses.AsNoTracking()
            .Where(e => e.ExpenseDate >= from && e.ExpenseDate <= to && (includeCancelled || e.CancelledAt == null))
            .OrderByDescending(e => e.ExpenseDate).ThenByDescending(e => e.Id)
            .Select(e => new ExpenseRow { Id = e.Id, Category = e.Category!.Name, ExpenseDate = e.ExpenseDate, Amount = e.Amount, Currency = e.Currency, Description = e.Description, Cancelled = e.CancelledAt != null, CancelReason = e.CancelReason, ReplacesExpenseId = e.ReplacesExpenseId })
            .ToListAsync();
        var inv = await _db.Invoices.AsNoTracking().Include(i => i.Lines).Include(i => i.Party).Include(i => i.Payments)
            .Where(i => i.Type == InvoiceType.Purchase && i.Status != InvoiceStatus.Cancelled && i.InvoiceDate >= from && i.InvoiceDate <= to)
            .OrderByDescending(i => i.InvoiceDate).ThenByDescending(i => i.Id).ToListAsync();
        var purchases = inv.Select(i => new PurchaseRow
        {
            InvoiceId = i.Id, Currency = i.Currency, Number = i.Number, InvoiceDate = i.InvoiceDate, PartyName = i.Party?.Name ?? "",
            Amount = i.Lines.Sum(l => InvoiceMapping.Line(l.Quantity, l.UnitPrice)),
            Paid = i.Payments.Where(x => x.CancelledAt == null && x.Direction == PaymentDirection.Out).Sum(x => x.Amount)
        }).ToList();
        var active = rows.Where(r => !r.Cancelled).ToList();
        return new ExpenseListResponse { Rows = rows, Total = active.Where(r => r.Currency == Currencies.Base).Sum(r => r.Amount),
            Totals = active.GroupBy(r => r.Currency).Select(g => new ExpenseTotal { Currency = g.Key, Total = g.Sum(x => x.Amount) })
                .OrderBy(t => t.Currency == Currencies.Base ? 0 : 1).ThenBy(t => t.Currency).ToList(),
            Purchases = purchases, PurchasesTotal = purchases.Where(x => x.Currency == Currencies.Base).Sum(x => x.Amount),
            PurchasesTotals = purchases.GroupBy(x => x.Currency).Select(g => new CurrencyTotal { Currency = g.Key, InvoiceCount = g.Count(), Total = g.Sum(x => x.Amount) }).OrderBy(t => t.Currency == Currencies.Base ? 0 : 1).ThenBy(t => t.Currency).ToList() };
    }

    public async Task<List<string>> CategoriesAsync()
        => await _db.ExpenseCategories.AsNoTracking().OrderBy(c => c.Name).Select(c => c.Name).ToListAsync();

    public async Task<ExpenseRow> CreateAsync(ExpenseRequest r)
    {
        Validate(r);
        var e = new Expense();
        await FillAsync(e, r);
        _db.Expenses.Add(e);
        await _db.SaveChangesAsync();
        return await RowAsync(e.Id);
    }

    /// <summary>Correction: the old expense is cancelled (kept) and a new one replaces it, in one save.</summary>
    public async Task<ExpenseRow> UpdateAsync(int id, ExpenseRequest r)
    {
        Validate(r);
        var old = await _db.Expenses.Include(x => x.Category).FirstOrDefaultAsync(x => x.Id == id) ?? throw new NotFoundException("المصروف مش موجود");
        if (old.CancelledAt != null) throw new BusinessRuleException("المصروف ده ملغي. سجّل مصروف جديد.");
        var before = new { old.Id, Category = old.Category?.Name, old.ExpenseDate, old.Amount, old.Currency, old.Description };
        var e = new Expense { ReplacesExpenseId = id };
        await FillAsync(e, r);
        old.CancelledAt = DateTime.UtcNow; old.CancelReason = "تصحيح";
        _db.Expenses.Add(e);
        await _db.SaveChangesAsync();
        await _audit.RecordAsync("Update", "Expense", id, before, $"Replaced by expense {e.Id}");
        return await RowAsync(e.Id);
    }

    /// <summary>Cancels an expense (kept, not counted). Refused if already cancelled, so it takes effect once.</summary>
    public async Task<ExpenseRow> CancelAsync(int id, CancelExpenseRequest? r)
    {
        var e = await _db.Expenses.FindAsync(id) ?? throw new NotFoundException("المصروف مش موجود");
        if (e.CancelledAt != null) throw new BusinessRuleException("المصروف ده اتلغى قبل كده.");
        var reason = r?.Reason?.Trim();
        if ((reason?.Length ?? 0) > 300) throw new BusinessRuleException("سبب الإلغاء طويل (أقصى 300 حرف)");
        e.CancelledAt = DateTime.UtcNow; e.CancelReason = string.IsNullOrEmpty(reason) ? null : reason;
        await _db.SaveChangesAsync();
        await _audit.RecordAsync("Cancel", "Expense", id, new { e.Id, e.ExpenseDate, e.Amount, e.Currency, e.Description }, reason);
        return await RowAsync(id);
    }

    private static void Validate(ExpenseRequest r)
    {
        if (string.IsNullOrWhiteSpace(r.Category)) throw new BusinessRuleException("اكتب نوع المصروف (مثلاً: رواتب، إيجار، كهرباء)");
        if (r.Category.Trim().Length > 100) throw new BusinessRuleException("نوع المصروف طويل (أقصى 100 حرف)");
        if (r.Amount <= 0) throw new BusinessRuleException("المبلغ لازم يكون أكبر من صفر");
        if (decimal.Round(r.Amount, 2) != r.Amount) throw new BusinessRuleException("المبلغ بخانتين عشريتين على الأكثر");
        if (r.Amount > 9999999999m) throw new BusinessRuleException("المبلغ كبير جداً");
        if (r.ExpenseDate == default) throw new BusinessRuleException("اختار التاريخ");
        if ((r.Description?.Length ?? 0) > 300) throw new BusinessRuleException("الملاحظة طويلة (أقصى 300 حرف)");
    }

    private async Task FillAsync(Expense e, ExpenseRequest r)
    {
        var name = r.Category.Trim();
        var cat = await _db.ExpenseCategories.FirstOrDefaultAsync(c => c.Name == name);
        if (cat == null) { cat = new ExpenseCategory { Name = name }; _db.ExpenseCategories.Add(cat); await _db.SaveChangesAsync(); }
        e.CategoryId = cat.Id;
        e.ExpenseDate = r.ExpenseDate;
        e.Amount = r.Amount;
        e.Currency = Currencies.Normalize(r.Currency);
        e.Description = string.IsNullOrWhiteSpace(r.Description) ? null : r.Description.Trim();
    }

    private Task<ExpenseRow> RowAsync(int id) => _db.Expenses.AsNoTracking().Where(x => x.Id == id)
        .Select(x => new ExpenseRow { Id = x.Id, Category = x.Category!.Name, ExpenseDate = x.ExpenseDate, Amount = x.Amount, Currency = x.Currency, Description = x.Description, Cancelled = x.CancelledAt != null, CancelReason = x.CancelReason, ReplacesExpenseId = x.ReplacesExpenseId })
        .FirstAsync();
}
