using System.ComponentModel.DataAnnotations;
using PerfumeFactory.Data.Entities;

namespace PerfumeFactory.Business.Dtos;

public class CreateItemRequest
{
    [Required, StringLength(30)] public string Code { get; set; } = "";
    [Required, StringLength(200)] public string Name { get; set; } = "";
    /// <summary>FinishedGood = the owner marked it as a finished product (costing applies). Any other value = no costing.</summary>
    public ItemKind Kind { get; set; }
    /// <summary>"g" for materials measured by weight, "pcs" for pieces. Cannot be changed later.</summary>
    [Required] public string Unit { get; set; } = "pcs";
    /// <summary>Optional name for a pieces item (bottle, container...). Refused for gram items.</summary>
    [StringLength(30)] public string? UnitLabel { get; set; }
    /// <summary>Stock on hand when the item is created. 0 = none. Saved as an OpeningBalance movement in the same save as the item.</summary>
    [Range(0, double.MaxValue)] public decimal OpeningQuantity { get; set; }
    /// <summary>Required when OpeningQuantity > 0 for a finished product (recorded cost per unit, AED). Ignored otherwise.</summary>
    [Range(0, double.MaxValue)] public decimal? OpeningUnitCost { get; set; }
    /// <summary>Optional total price (AED) of the whole opening quantity. The cost per unit is total / quantity, rounded to 4 decimals. Blank = cost unknown.</summary>
    [Range(0, double.MaxValue)] public decimal? OpeningTotalCost { get; set; }
    /// <summary>Currency of the item's price, 3 letters. Blank = not chosen: the app shows the profit currency.</summary>
    [StringLength(3)] public string? Currency { get; set; }
}

public class UpdateItemRequest
{
    [Required, StringLength(200)] public string Name { get; set; } = "";
    public bool IsActive { get; set; } = true;
    /// <summary>Pieces items only. Null or empty clears the name (shows "قطعة"). Refused for gram items if not empty.</summary>
    [StringLength(30)] public string? UnitLabel { get; set; }
    /// <summary>Optional. Quantity to take out of stock, saved in the same transaction as the edit. Needs DecreaseReason.</summary>
    public decimal? DecreaseQuantity { get; set; }
    /// <summary>Waste = wasted or lost goods (a cost against net profit). Count = stock count correction (not a cost).</summary>
    public string? DecreaseReason { get; set; }
    /// <summary>Currency of the item's price, 3 letters. Blank = not chosen: the app shows the profit currency.</summary>
    [StringLength(3)] public string? Currency { get; set; }
}

public class ItemResponse
{
    public int Id { get; set; }
    public string Code { get; set; } = "";
    public string Name { get; set; } = "";
    public ItemKind Kind { get; set; }
    public string Unit { get; set; } = "";
    public string? UnitLabel { get; set; }
    /// <summary>True when the item has any stock movement. Its unit name is then fixed.</summary>
    public bool HasMovements { get; set; }
    /// <summary>Currency of this item's price. Null = never chosen: the app shows the profit currency.</summary>
    public string? Currency { get; set; }
    /// <summary>The owner's current standing selling price (per item unit, in the item's currency) from the Prices table, or null.</summary>
    public decimal? SellPrice { get; set; }
    public DateTime? SellPriceSetAt { get; set; }
    public bool IsActive { get; set; }
    public decimal Balance { get; set; }
    /// <summary>True when the quantity is below the fixed alert level of 5 (including 0).</summary>
    public bool IsLow { get; set; }
    /// <summary>Stock status from the quantity alone: "out" = 0, "low" = 1 to 4, "ok" = 5 or more.</summary>
    public string StockStatus { get; set; } = "ok";
}

public class PriceRequest
{
    [Required, StringLength(200)] public string Name { get; set; } = "";
    [StringLength(30)] public string? UnitLabel { get; set; }
    /// <summary>AED per unit, more than 0, at most 1,000,000, at most 8 decimals.</summary>
    public decimal UnitPrice { get; set; }
    /// <summary>Optional stock item this price belongs to. One active price per item.</summary>
    public int? ItemId { get; set; }
}

public class CreateItemFromPriceRequest
{
    [StringLength(30)] public string? UnitLabel { get; set; }
}

public class PriceResponse
{
    public int Id { get; set; }
    public string Name { get; set; } = "";
    public string? UnitLabel { get; set; }
    public int? ItemId { get; set; }
    public string? ItemCode { get; set; }
    public decimal UnitPrice { get; set; }
    public DateTime SetAt { get; set; }
    public bool IsActive { get; set; }
    /// <summary>True when the unit was changed on a linked price but the item's unit was kept because the item already has movements.</summary>
    public bool ItemUnitKept { get; set; }
}

public class ItemDeletePreview
{
    public string Code { get; set; } = "";
    public string Name { get; set; } = "";
    public int MovementsCount { get; set; }
    public int InvoiceLinesCount { get; set; }
    public int InvoicesCount { get; set; }
    public int PricesCount { get; set; }
    public decimal Balance { get; set; }
    /// <summary>True when invoices use the item: it is hidden (inactive), not removed.</summary>
    public bool HiddenOnly { get; set; }
}
