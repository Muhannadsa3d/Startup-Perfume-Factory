using System.Text.RegularExpressions;

namespace PerfumeFactory.Business.Services;

/// <summary>Currency rules. AED is the base currency: profit and expenses are only in AED. Other currencies are labels on invoices, never converted.</summary>
public static class Currencies
{
    public const string Base = "AED";
    private static readonly Regex Rx = new("^[A-Z]{3}$", RegexOptions.Compiled);

    /// <summary>Blank means AED. Otherwise 3 letters (case-insensitive), saved in capitals.</summary>
    public static string Normalize(string? code)
    {
        var c = (code ?? "").Trim().ToUpperInvariant();
        if (c.Length == 0) return Base;
        if (!Rx.IsMatch(c)) throw new BusinessRuleException("كود العملة لازم يكون 3 حروف إنجليزي (مثلاً AED أو USD).");
        return c;
    }
}
