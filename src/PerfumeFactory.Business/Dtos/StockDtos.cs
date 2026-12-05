using System.ComponentModel.DataAnnotations;
using PerfumeFactory.Data.Entities;

namespace PerfumeFactory.Business.Dtos;

public class CreateMovementRequest
{
    public int ItemId { get; set; }
    public MovementType Type { get; set; }
    public MovementSource Source { get; set; }
    /// <summary>In and Out: more than 0. Adjustment: positive or negative, not 0.</summary>
    public decimal Quantity { get; set; }
    /// <summary>Cost per unit. Required for finished goods coming In (recorded cost). Ignored for finished goods sold: the app uses the average recorded cost.</summary>
    [Range(0, double.MaxValue)] public decimal? UnitCost { get; set; }
    public DateOnly MovementDate { get; set; }
    [StringLength(300)] public string? Note { get; set; }
    /// <summary>Optional name for a pieces item (bottle, container...). Saved on the item. Refused for gram items.</summary>
    [StringLength(30)] public string? UnitLabel { get; set; }
}

public class MovementResponse
{
    public long Id { get; set; }
    public int ItemId { get; set; }
    public string ItemCode { get; set; } = "";
    public MovementType Type { get; set; }
    public MovementSource Source { get; set; }
    public decimal Quantity { get; set; }
    public decimal? UnitCost { get; set; }
    public DateOnly MovementDate { get; set; }
    public string? Note { get; set; }
    public decimal BalanceAfter { get; set; }
    /// <summary>True for a movement typed by hand (can be edited or deleted here). False for invoice movements.</summary>
    public bool Manual { get; set; }
    /// <summary>Set when the movement came from an invoice (purchase or sale).</summary>
    public string? InvoiceNumber { get; set; }
    public string? PartyName { get; set; }
    /// <summary>Currency of the invoice behind this movement (null for a movement with no invoice: its cost is in AED).</summary>
    public string? Currency { get; set; }
    /// <summary>Price per unit: the invoice line price for invoice movements, otherwise the recorded cost.</summary>
    public decimal? UnitPrice { get; set; }
    public decimal? Total => UnitPrice is null ? null : Math.Round(Math.Abs(Quantity) * UnitPrice.Value, 2);
}

public class StockReportRow
{
    public int ItemId { get; set; }
    public string Code { get; set; } = "";
    public string Name { get; set; } = "";
    public string Unit { get; set; } = "";
    public string? UnitLabel { get; set; }
    public string? TypeLabel { get; set; }
    public decimal Opening { get; set; }
    public decimal In { get; set; }
    public decimal Out { get; set; }
    public decimal Adjustments { get; set; }
    public decimal Closing { get; set; }
}

public class UpdateMovementRequest
{
    public decimal Quantity { get; set; }
    public DateOnly MovementDate { get; set; }
    [System.ComponentModel.DataAnnotations.StringLength(300)] public string? Note { get; set; }
    public decimal? UnitCost { get; set; }
}
