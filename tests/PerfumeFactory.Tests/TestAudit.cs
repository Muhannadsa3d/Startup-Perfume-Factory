using Microsoft.EntityFrameworkCore;
using PerfumeFactory.Data;
using PerfumeFactory.Business.Services;

namespace PerfumeFactory.Tests;

internal static class TestAudit
{
    /// <summary>An audit service that writes through its own context on the same open test connection.</summary>
    public static AuditService For(AppDbContext db) =>
        new(new DbContextOptionsBuilder<AppDbContext>().UseSqlite(db.Database.GetDbConnection()).Options);
}
