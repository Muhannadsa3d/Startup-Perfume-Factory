using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using PerfumeFactory.Data;
using PerfumeFactory.Data.Entities;

namespace PerfumeFactory.Business.Services;

/// <summary>
/// Writes the audit trail. Each entry is saved with its own short-lived context, after the business change has
/// been committed, so a problem with the trail (for example the table has not been created yet) can never
/// undo or block the change itself. A failed write is logged with the full entry, so nothing is lost silently.
/// </summary>
public class AuditService
{
    private const int MaxOldValuesLength = 20000;
    private static readonly JsonSerializerOptions Json = new()
    {
        Converters = { new JsonStringEnumConverter() },
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,   // keep Arabic readable
        WriteIndented = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };

    private readonly DbContextOptions<AppDbContext> _options;
    private readonly ICurrentUser? _currentUser;
    private readonly ILogger<AuditService>? _log;

    public AuditService(DbContextOptions<AppDbContext> options, ICurrentUser? currentUser = null, ILogger<AuditService>? log = null)
    {
        _options = options; _currentUser = currentUser; _log = log;
    }

    public async Task RecordAsync(string action, string entity, long? entityId, object? oldValues = null, string? note = null)
    {
        var user = _currentUser?.UserName ?? "system";
        var json = oldValues == null ? null : JsonSerializer.Serialize(oldValues, Json);
        if (json is { Length: > MaxOldValuesLength }) json = json[..MaxOldValuesLength];
        _log?.LogInformation("AUDIT {Action} {Entity} {EntityId} by {User} note={Note} old={Old}", action, entity, entityId, user, note, json);
        try
        {
            await using var db = new AppDbContext(_options);
            db.AuditLogs.Add(new AuditLog { Username = Cut(user, 60), Action = action, Entity = entity, EntityId = entityId, Note = note == null ? null : Cut(note, 300), OldValues = json });
            await db.SaveChangesAsync();
        }
        catch (Exception ex)
        {
            _log?.LogError(ex, "Audit entry could not be saved (is dbo.AuditLog created?): {Action} {Entity} {EntityId}", action, entity, entityId);
        }
    }

    private static string Cut(string s, int max) => s.Length <= max ? s : s[..max];
}
