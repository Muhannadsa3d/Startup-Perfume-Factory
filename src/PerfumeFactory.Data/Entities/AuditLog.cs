namespace PerfumeFactory.Data.Entities;

/// <summary>One row per edit or delete: who did it, when, and what the record looked like before.</summary>
public class AuditLog
{
    public long Id { get; set; }
    public DateTime AtUtc { get; set; } = DateTime.UtcNow;
    public string Username { get; set; } = "";
    /// <summary>Create, Update, Delete, Hide or Cancel.</summary>
    public string Action { get; set; } = "";
    public string Entity { get; set; } = "";
    public long? EntityId { get; set; }
    public string? Note { get; set; }
    /// <summary>JSON of the record as it was before the change.</summary>
    public string? OldValues { get; set; }
}
