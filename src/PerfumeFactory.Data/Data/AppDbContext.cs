using Microsoft.EntityFrameworkCore;
using PerfumeFactory.Data.Entities;

namespace PerfumeFactory.Data;

public class AppDbContext : DbContext
{
    public AppDbContext(DbContextOptions<AppDbContext> options) : base(options) { }

    public DbSet<Item> Items => Set<Item>();
    public DbSet<Party> Parties => Set<Party>();
    public DbSet<Invoice> Invoices => Set<Invoice>();
    public DbSet<InvoiceLine> InvoiceLines => Set<InvoiceLine>();
    public DbSet<StockMovement> StockMovements => Set<StockMovement>();
    public DbSet<Payment> Payments => Set<Payment>();
    public DbSet<ExpenseCategory> ExpenseCategories => Set<ExpenseCategory>();
    public DbSet<Expense> Expenses => Set<Expense>();
    public DbSet<Price> Prices => Set<Price>();
    public DbSet<AppUser> Users => Set<AppUser>();
    public DbSet<AuditLog> AuditLogs => Set<AuditLog>();
    public DbSet<ExchangeRate> ExchangeRates => Set<ExchangeRate>();

    protected override void OnModelCreating(ModelBuilder b)
    {
        b.Entity<Item>(e =>
        {
            e.HasIndex(x => x.Code).IsUnique();
            e.Property(x => x.Code).HasMaxLength(30);
            e.Property(x => x.Name).HasMaxLength(200);
            e.Property(x => x.Unit).HasMaxLength(5);
            e.Property(x => x.UnitLabel).HasMaxLength(30);
            e.Property(x => x.Kind).HasConversion<string>().HasMaxLength(20);
            e.Property(x => x.MinStock).HasPrecision(18, 3);
        });
        b.Entity<InvoiceLine>(e => e.Property(x => x.UnitLabel).HasMaxLength(30));
        b.Entity<StockMovement>(e => e.Property(x => x.UnitLabel).HasMaxLength(30));
        b.Entity<Price>(e =>
        {
            e.ToTable("Prices");
            e.Property(x => x.Name).HasMaxLength(200);
            e.Property(x => x.UnitLabel).HasMaxLength(30);
            e.Property(x => x.UnitPrice).HasPrecision(18, 8);
            e.Property(x => x.SetAt).HasColumnType("datetime2(0)");
            e.HasOne(x => x.Item).WithMany().HasForeignKey(x => x.ItemId).OnDelete(DeleteBehavior.NoAction);
            e.HasIndex(x => new { x.ItemId, x.IsActive });
        });
        b.Entity<AuditLog>(e =>
        {
            e.ToTable("AuditLog");
            e.Property(x => x.AtUtc).HasColumnType("datetime2(0)");
            e.Property(x => x.Username).HasMaxLength(60);
            e.Property(x => x.Action).HasMaxLength(30);
            e.Property(x => x.Entity).HasMaxLength(30);
            e.Property(x => x.Note).HasMaxLength(300);
            e.HasIndex(x => x.AtUtc);
        });
        b.Entity<AppUser>(e =>
        {
            e.ToTable("Users");
            e.HasIndex(x => x.Username).IsUnique();
            e.Property(x => x.Username).HasMaxLength(60);
            e.Property(x => x.PasswordHash).HasMaxLength(200);
        });
        b.Entity<Party>(e =>
        {
            e.Property(x => x.Name).HasMaxLength(200);
            e.Property(x => x.Type).HasConversion<string>().HasMaxLength(10);
            e.Property(x => x.Country).HasMaxLength(100);
        });
        b.Entity<Invoice>(e =>
        {
            e.HasIndex(x => x.Number).IsUnique();
            e.Property(x => x.Number).HasMaxLength(30);
            e.Property(x => x.Currency).HasMaxLength(3).HasDefaultValue("AED");
            e.Property(x => x.Type).HasConversion<string>().HasMaxLength(10);
            e.Property(x => x.Status).HasConversion<string>().HasMaxLength(10);
        });
        b.Entity<InvoiceLine>(e =>
        {
            e.Property(x => x.Quantity).HasPrecision(18, 3);
            e.Property(x => x.UnitPrice).HasPrecision(18, 8);
            var lineTotal = e.Property(x => x.LineTotal).HasPrecision(18, 2);
            // Computed in SQL Server only. Other providers (for example SQLite in tests) use a plain column.
            if (Database.IsSqlServer())
                lineTotal.HasComputedColumnSql("CONVERT(DECIMAL(18,2), [Quantity] * [UnitPrice])", stored: true);
            e.HasOne(x => x.Invoice).WithMany(i => i.Lines).HasForeignKey(x => x.InvoiceId).OnDelete(DeleteBehavior.Cascade);
        });
        b.Entity<StockMovement>(e =>
        {
            e.Property(x => x.Type).HasConversion<string>().HasMaxLength(12);
            e.Property(x => x.Source).HasConversion<string>().HasMaxLength(20);
            e.Property(x => x.Quantity).HasPrecision(18, 3);
            e.Property(x => x.UnitCost).HasPrecision(18, 4);
            e.HasIndex(x => new { x.ItemId, x.MovementDate });
            // The database has this foreign key. Declaring it here makes EF delete movements before the invoice lines they point to.
            e.HasOne<InvoiceLine>().WithMany().HasForeignKey(x => x.InvoiceLineId).OnDelete(DeleteBehavior.NoAction);
        });
        b.Entity<Payment>(e =>
        {
            e.Property(x => x.Direction).HasConversion<string>().HasMaxLength(3);
            e.Property(x => x.Method).HasConversion<string>().HasMaxLength(15);
            e.Property(x => x.Amount).HasPrecision(18, 2);
        });
        b.Entity<ExchangeRate>(e =>
        {
            e.HasKey(x => new { x.BaseCode, x.QuoteCode, x.RateDate });
            e.Property(x => x.BaseCode).HasMaxLength(3);
            e.Property(x => x.QuoteCode).HasMaxLength(3);
            e.Property(x => x.Source).HasMaxLength(60);
            e.Property(x => x.Rate).HasPrecision(18, 8);
        });
        b.Entity<ExpenseCategory>(e => e.HasIndex(x => x.Name).IsUnique());
        b.Entity<Expense>(e =>
        {
            e.Property(x => x.Amount).HasPrecision(18, 2);
            e.Property(x => x.Currency).HasMaxLength(3).HasDefaultValue("AED");
        });

        // SQLite (used only by the tests) cannot add up decimal columns in a query, so store them as double there.
        if (Database.ProviderName == "Microsoft.EntityFrameworkCore.Sqlite")
        {
            foreach (var property in b.Model.GetEntityTypes().SelectMany(t => t.GetProperties())
                         .Where(p => p.ClrType == typeof(decimal) || p.ClrType == typeof(decimal?)))
                property.SetProviderClrType(typeof(double));
        }
    }
}
