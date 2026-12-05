namespace PerfumeFactory.Business.Dtos;

/// <summary>One day of exchange rates for one base currency.</summary>
public class RateTable
{
    public string Base { get; set; } = "";
    /// <summary>The day the rates belong to. Every month keeps the day it was computed with.</summary>
    public DateOnly Date { get; set; }
    public DateTime FetchedAt { get; set; }
    public string Source { get; set; } = "";
    /// <summary>True when the source could not be reached and these are the newest rates we already had.</summary>
    public bool Stale { get; set; }
    /// <summary>Quote currency to rate: 1 base = rate quote.</summary>
    public Dictionary<string, decimal> Rates { get; set; } = new();
}
