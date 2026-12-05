namespace PerfumeFactory.Business.Dtos;

public class ExpenseRequest
{
    /// <summary>Category name typed by the owner (for example Salaries, Rent). Created if new.</summary>
    public string Category { get; set; } = "";
    public DateOnly ExpenseDate { get; set; }
    /// <summary>Amount in AED, greater than zero, at most 2 decimals.</summary>
    public decimal Amount { get; set; }
    public string? Description { get; set; }
}

public class ExpenseRow
{
    public int Id { get; set; }
    public string Category { get; set; } = "";
    public DateOnly ExpenseDate { get; set; }
    public decimal Amount { get; set; }
    public string? Description { get; set; }
    public bool Cancelled { get; set; }
    public string? CancelReason { get; set; }
    public int? ReplacesExpenseId { get; set; }
}

public class CancelExpenseRequest { public string? Reason { get; set; } }

public class ExpenseListResponse
{
    public List<ExpenseRow> Rows { get; set; } = new();
    /// <summary>Total of active (not cancelled) expenses only.</summary>
    public decimal Total { get; set; }
    /// <summary>Purchase invoices dated in the period (cancelled ones excluded), by invoice amount. Shown next to expenses, never added into Total.</summary>
    public List<PurchaseRow> Purchases { get; set; } = new();
    /// <summary>Purchases in AED only (the same currency as expenses).</summary>
    public decimal PurchasesTotal { get; set; }
    /// <summary>Purchases per currency, no conversion.</summary>
    public List<CurrencyTotal> PurchasesTotals { get; set; } = new();
}

public class PurchaseRow
{
    public int InvoiceId { get; set; }
    public string Number { get; set; } = "";
    public DateOnly InvoiceDate { get; set; }
    public string PartyName { get; set; } = "";
    public decimal Amount { get; set; }
    public decimal Paid { get; set; }
    public string Currency { get; set; } = "AED";
}
