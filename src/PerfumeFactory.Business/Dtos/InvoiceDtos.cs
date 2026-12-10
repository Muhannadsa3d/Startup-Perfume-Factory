using System.ComponentModel.DataAnnotations;
using PerfumeFactory.Data.Entities;

namespace PerfumeFactory.Business.Dtos;

public class PartyRequest
{
    [Required, StringLength(200)] public string Name { get; set; } = "";
    public PartyType Type { get; set; }
    [StringLength(30)] public string? Phone { get; set; }
    [StringLength(300)] public string? Address { get; set; }
    [StringLength(100)] public string? Country { get; set; }
    public bool IsActive { get; set; } = true;
}

public class PartyResponse
{
    public int Id { get; set; }
    public string Name { get; set; } = "";
    public PartyType Type { get; set; }
    public string? Phone { get; set; }
    public string? Address { get; set; }
    public string? Country { get; set; }
    public bool IsActive { get; set; }
}

/// <summary>Purchase lines only: an item that is not in الأصناف yet. It is created in the same save as the invoice (unit pieces, opening quantity 0, not added to the price list).</summary>
public class NewItemRequest
{
    [StringLength(200)] public string Name { get; set; } = "";
    /// <summary>Required. The unit as the owner types it (kg, bottle...).</summary>
    [StringLength(30)] public string? UnitLabel { get; set; }
    /// <summary>Optional. Blank = the next free IT-0001 style code.</summary>
    [StringLength(30)] public string? Code { get; set; }
}

public class InvoiceLineRequest
{
    public int ItemId { get; set; }
    /// <summary>Purchase only. When set, ItemId is ignored and the item is created (or an existing item with the same name is reused).</summary>
    public NewItemRequest? NewItem { get; set; }
    public decimal Quantity { get; set; }
    public decimal UnitPrice { get; set; }
    /// <summary>Optional. The line total the user typed. If set, the server refuses the invoice unless Quantity x UnitPrice rounds to exactly this (2 decimals).</summary>
    public decimal? ExpectedLineTotal { get; set; }
    /// <summary>Sale lines only. True = also save this line's unit price as the item's standing selling price (same save as the invoice).</summary>
    public bool SaveAsItemPrice { get; set; }
    /// <summary>Optional name for a pieces item (bottle, container...). Saved on the item with the invoice. Refused for gram items.</summary>
    [StringLength(30)] public string? UnitLabel { get; set; }
}

/// <summary>What was paid when the invoice was created. Full (the default) records the whole total as one payment; Partial records PaidAmount; None records nothing.</summary>
public enum InvoicePaymentMode { Full, Partial, None }

/// <summary>The payment state of an invoice, computed from its recorded payments against its total.</summary>
public enum InvoicePaymentStatus { Unpaid, Partial, Paid }

public class CreateInvoiceRequest
{
    public InvoiceType Type { get; set; }
    /// <summary>Existing party id, or 0 when PartyName is given.</summary>
    public int PartyId { get; set; }
    /// <summary>Typed customer (sale) or supplier (purchase) name. An existing name is reused (case-insensitive); a new name creates the party in the same save.</summary>
    [StringLength(200)] public string? PartyName { get; set; }
    /// <summary>Optional phone/address typed with PartyName. Saved on the party (new: set; existing: replaced only when non-blank).</summary>
    [StringLength(30)] public string? PartyPhone { get; set; }
    [StringLength(300)] public string? PartyAddress { get; set; }
    /// <summary>Full: the whole total is recorded as paid with the invoice. Partial: PaidAmount is recorded. None (the default here): nothing is recorded, so the invoice starts unpaid. The app's form sends Full unless the owner picks otherwise.</summary>
    public InvoicePaymentMode PaymentMode { get; set; } = InvoicePaymentMode.None;
    /// <summary>3-letter currency code for the whole invoice. Blank = AED. Fixed at creation (an edit keeps the invoice's currency).</summary>
    [StringLength(3)] public string? Currency { get; set; }
    public decimal? PaidAmount { get; set; }
    public DateOnly InvoiceDate { get; set; }
    [StringLength(500)] public string? Notes { get; set; }
    public List<InvoiceLineRequest> Lines { get; set; } = new();
}

public class InvoiceLineResponse
{
    public int ItemId { get; set; }
    public string ItemCode { get; set; } = "";
    public string ItemName { get; set; } = "";
    public string Unit { get; set; } = "";
    public string? UnitLabel { get; set; }
    public decimal Quantity { get; set; }
    public decimal UnitPrice { get; set; }
    public decimal LineTotal { get; set; }
}

public class InvoiceResponse
{
    public int Id { get; set; }
    public string Number { get; set; } = "";
    public InvoiceType Type { get; set; }
    public int PartyId { get; set; }
    public string PartyName { get; set; } = "";
    public string? PartyCountry { get; set; }
    public string? PartyPhone { get; set; }
    public string? PartyAddress { get; set; }
    public DateOnly InvoiceDate { get; set; }
    public InvoiceStatus Status { get; set; }
    public string? Notes { get; set; }
    /// <summary>The invoice's currency code. Total, payments and remaining are in this currency.</summary>
    public string Currency { get; set; } = "AED";
    /// <summary>Invoice total in its own currency.</summary>
    public decimal Total { get; set; }
    /// <summary>Sum of active (not cancelled) recorded payments.</summary>
    public decimal PaidRecorded { get; set; }
    /// <summary>Computed from the recorded payments against the total: Unpaid when nothing is recorded, Paid when they cover the total, Partial in between.</summary>
    public InvoicePaymentStatus PaymentStatus { get; set; }
    /// <summary>Total minus the recorded payments. Always known, never negative.</summary>
    public decimal Remaining { get; set; }
    public List<PaymentRow> Payments { get; set; } = new();
    public List<InvoiceLineResponse> Lines { get; set; } = new();
}

public class PaymentRow
{
    public int Id { get; set; }
    public decimal Amount { get; set; }
    public DateOnly PaymentDate { get; set; }
    public string? Note { get; set; }
    public bool Cancelled { get; set; }
    public string? CancelReason { get; set; }
}

public class AddPaymentRequest
{
    public decimal Amount { get; set; }
    public DateOnly PaymentDate { get; set; }
    [StringLength(300)] public string? Note { get; set; }
}

public class CancelPaymentRequest { [StringLength(300)] public string? Reason { get; set; } }

public class PartyRankingRow
{
    public int Rank { get; set; }
    public int PartyId { get; set; }
    public string Name { get; set; } = "";
    public string? Country { get; set; }
    public int InvoiceCount { get; set; }
    public decimal TotalAed { get; set; }
}

public class PartyRankingResponse
{
    public DateOnly From { get; set; }
    public DateOnly To { get; set; }
    public string By { get; set; } = "value";
    public decimal GrandTotalAed { get; set; }
    /// <summary>The currency of the rows and of GrandTotalAed (the ranking is per currency, never mixed).</summary>
    public string Currency { get; set; } = "AED";
    /// <summary>The period total of every currency (all posted invoices of the type), one line each. No conversion.</summary>
    public List<CurrencyTotal> Totals { get; set; } = new();
    public List<PartyRankingRow> Rows { get; set; } = new();
}

public class CurrencyTotal { public string Currency { get; set; } = ""; public decimal Total { get; set; } public int InvoiceCount { get; set; } }

public class ProfitWarning { public string ItemCode { get; set; } = ""; public List<string> Reasons { get; set; } = new(); }

public class ProfitResponse
{
    public DateOnly From { get; set; }
    public DateOnly To { get; set; }
    /// <summary>Sales whose cost is fully known: their revenue, cost and profit (AED).</summary>
    public decimal Revenue { get; set; }
    public decimal Cost { get; set; }
    public decimal Profit { get; set; }
    public int KnownSales { get; set; }
    /// <summary>Sales invoiced in a currency other than AED: left out of revenue and profit (no conversion).</summary>
    public int OtherCurrencySales { get; set; }
    /// <summary>Sales that used stock with no known price (or more stock than was recorded): not counted in profit.</summary>
    public decimal UnknownRevenue { get; set; }
    public int UnknownSales { get; set; }
    public int SalesWithoutInvoice { get; set; }
    public int LegacyPricedLayers { get; set; }
    /// <summary>Cost of stock written off as wasted or lost (known cost only). Counted against net profit.</summary>
    public decimal WasteCost { get; set; }
    /// <summary>Waste or loss entries whose cost is not known (not in WasteCost).</summary>
    public int WasteUnknown { get; set; }
    public List<ProfitWarning> Warnings { get; set; } = new();
    /// <summary>Currency of Revenue, Cost, Profit and WasteCost (AED unless the owner chose another).</summary>
    public string ReportCurrency { get; set; } = "AED";
    /// <summary>Currencies that were needed but had no rate: their sales are left out and their costs are unknown.</summary>
    public List<string> MissingRates { get; set; } = new();
    /// <summary>Rate of AED into the reporting currency (to convert the AED expenses), null when none was given or the reporting currency is AED.</summary>
    public decimal? BaseRate { get; set; }
}

public class InvoiceDeleteNegative
{
    public string ItemCode { get; set; } = "";
    public string ItemName { get; set; } = "";
    public decimal BalanceAfter { get; set; }
}

/// <summary>What deleting an invoice removes (preview) or removed (result).</summary>
public class InvoiceDeletePreview
{
    public string Number { get; set; } = "";
    public InvoiceType Type { get; set; }
    public InvoiceStatus Status { get; set; }
    public int PaymentsCount { get; set; }
    public int MovementsCount { get; set; }
    public List<string> RemovedItems { get; set; } = new();
    public string? RemovedParty { get; set; }
    /// <summary>Items whose stock would drop below zero. When not empty the delete is refused.</summary>
    public List<InvoiceDeleteNegative> Negative { get; set; } = new();
}

public class PartyDeleteResult
{
    public string Name { get; set; } = "";
    /// <summary>True = the row was removed. False = it has invoices, so it is hidden and the invoices keep the name.</summary>
    public bool Removed { get; set; }
}

/// <summary>Body of the profit call. The rates travel here, not in the URL: the map of every currency made the
/// query string longer than the server accepts, so the request was refused before it ever reached the app.</summary>
public class ProfitRequest
{
    public DateOnly From { get; set; }
    public DateOnly To { get; set; }
    /// <summary>Reporting currency. Blank = AED.</summary>
    public string? Currency { get; set; }
    /// <summary>How many units of the reporting currency one unit of each code is worth. A missing code means no rate: never guessed.</summary>
    public Dictionary<string, decimal>? Rates { get; set; }
}
