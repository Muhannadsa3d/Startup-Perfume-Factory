namespace PerfumeFactory.Data.Entities;

public class Item
{
    public int Id { get; set; }
    public string Code { get; set; } = "";
    public string Name { get; set; } = "";
    public ItemKind Kind { get; set; }          // drives costing: FinishedGood = recorded cost + average cost on sale. Fixed after creation.
    public string Unit { get; set; } = "pcs";          // "g" or "pcs", fixed per item
    /// <summary>Name the owner types for a pieces item (bottle, container...). Display only: no conversion. Null = "قطعة".</summary>
    public string? UnitLabel { get; set; }
    public decimal MinStock { get; set; }
    /// <summary>Currency of this item's price (the price list entry). Null = the owner never chose one: the app shows the profit currency, it is never stamped with a fixed one.</summary>
    public string? Currency { get; set; }
    public bool IsActive { get; set; } = true;
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public List<StockMovement> Movements { get; set; } = new();
}

public class Party
{
    public int Id { get; set; }
    public string Name { get; set; } = "";
    public PartyType Type { get; set; }
    public string? Phone { get; set; }
    public string? Address { get; set; }
    public string? Country { get; set; }
    public bool IsActive { get; set; } = true;
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}

public class Invoice
{
    public int Id { get; set; }
    public string Number { get; set; } = "";
    public InvoiceType Type { get; set; }
    public int PartyId { get; set; }
    public Party? Party { get; set; }
    public DateOnly InvoiceDate { get; set; }
    public InvoiceStatus Status { get; set; } = InvoiceStatus.Draft;
    /// <summary>3-letter currency code of every amount on this invoice and its payments. AED = the base currency. No conversion anywhere.</summary>
    public string Currency { get; set; } = "AED";
    public string? Notes { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    /// <summary>True when the owner stated the payment position (full, part or none) so Remaining can be shown. False = payments not confirmed (old invoices, or "not recorded").</summary>
    public bool PaidBasisConfirmed { get; set; }
    public List<InvoiceLine> Lines { get; set; } = new();
    public List<Payment> Payments { get; set; } = new();
}

public class InvoiceLine
{
    public int Id { get; set; }
    public int InvoiceId { get; set; }
    public Invoice? Invoice { get; set; }
    public int ItemId { get; set; }
    public Item? Item { get; set; }
    public decimal Quantity { get; set; }
    public decimal UnitPrice { get; set; }
    /// <summary>The unit word typed with the quantity on this line, kept exactly as typed (null when he typed a bare number).</summary>
    public string? UnitLabel { get; set; }
    public decimal LineTotal { get; private set; }     // computed column in the database
}

public class StockMovement
{
    public long Id { get; set; }
    public int ItemId { get; set; }
    public Item? Item { get; set; }
    public MovementType Type { get; set; }
    public MovementSource Source { get; set; }
    public decimal Quantity { get; set; }               // In/Out > 0; Adjustment may be negative
    /// <summary>The unit word typed with the quantity, kept exactly as typed (null when he typed a bare number).</summary>
    public string? UnitLabel { get; set; }
    public decimal? UnitCost { get; set; }              // recorded cost, not derived from purchase price in v1
    public DateOnly MovementDate { get; set; }
    public int? InvoiceLineId { get; set; }
    public string? Note { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}

public class Payment
{
    public int Id { get; set; }
    public PaymentDirection Direction { get; set; }
    public decimal Amount { get; set; }
    public DateOnly PaymentDate { get; set; }
    public PaymentMethod Method { get; set; } = PaymentMethod.Cash;
    public int PartyId { get; set; }
    public Party? Party { get; set; }
    public int? InvoiceId { get; set; }
    public Invoice? Invoice { get; set; }
    public string? Note { get; set; }
    /// <summary>A cancelled payment is a corrected record (it was entered wrongly). It does not mean money was returned.</summary>
    public DateTime? CancelledAt { get; set; }
    public string? CancelReason { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}

public class ExpenseCategory
{
    public int Id { get; set; }
    public string Name { get; set; } = "";
}

public class Expense
{
    public int Id { get; set; }
    public int CategoryId { get; set; }
    public ExpenseCategory? Category { get; set; }
    public DateOnly ExpenseDate { get; set; }
    public decimal Amount { get; set; }
    /// <summary>The currency the amount was paid in (3 letters). Amount is kept exactly as entered, no conversion.</summary>
    public string Currency { get; set; } = "AED";
    public string? Description { get; set; }
    /// <summary>Set when the expense is cancelled. The row is kept; it is just not counted.</summary>
    public DateTime? CancelledAt { get; set; }
    public string? CancelReason { get; set; }
    /// <summary>A correction is a new row that points to the cancelled one it replaces.</summary>
    public int? ReplacesExpenseId { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}

public class AppUser
{
    public int Id { get; set; }
    public string Username { get; set; } = "";
    public string PasswordHash { get; set; } = "";
    public int FailedLogins { get; set; }
    public DateTime? LockedUntilUtc { get; set; }
    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
}

/// <summary>One line of the owner's price list (الأسعار): a product name, its unit and its price (AED per unit). ItemId links it to a stock item; unlinked entries are reference only. The current price is the active row; older versions stay as history (IsActive = false).</summary>
public class Price
{
    public int Id { get; set; }
    public string Name { get; set; } = "";
    public string? UnitLabel { get; set; }
    public int? ItemId { get; set; }
    public Item? Item { get; set; }
    public decimal UnitPrice { get; set; }
    public DateTime SetAt { get; set; } = DateTime.Now;
    public bool IsActive { get; set; } = true;
}

/// <summary>One fetched exchange rate: 1 BaseCode = Rate QuoteCode, on RateDate, from Source.</summary>
public class ExchangeRate
{
    public string BaseCode { get; set; } = "";
    public string QuoteCode { get; set; } = "";
    public DateOnly RateDate { get; set; }
    public decimal Rate { get; set; }
    public string Source { get; set; } = "";
    public DateTime FetchedAt { get; set; } = DateTime.UtcNow;
}
