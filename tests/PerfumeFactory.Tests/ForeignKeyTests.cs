using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using System.Text.RegularExpressions;
using PerfumeFactory.Data;
using Xunit;

namespace PerfumeFactory.Tests;

/// <summary>
/// SQL Server enforces every foreign key in the setup script. EF only orders deletes correctly for the keys it knows about,
/// so a key that exists in the script but not in the model fails on the real database and passes on a test database.
/// These tests keep the two in step, and run the tests with foreign keys switched on.
/// </summary>
public class ForeignKeyTests : IDisposable
{
    private readonly SqliteConnection _conn;
    private readonly AppDbContext _db;

    public ForeignKeyTests()
    {
        _conn = new SqliteConnection("DataSource=:memory:;Foreign Keys=True");
        _conn.Open();
        _db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>().UseSqlite(_conn).Options);
        _db.Database.EnsureCreated();
    }
    public void Dispose() { _db.Dispose(); _conn.Dispose(); }

    private static string ScriptPath()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "database", "12_clean_setup_hosting.sql"))) dir = dir.Parent;
        Assert.NotNull(dir);
        return Path.Combine(dir!.FullName, "database", "12_clean_setup_hosting.sql");
    }

    [Fact]
    public void Every_foreign_key_in_the_setup_script_is_declared_in_the_model()
    {
        var table = "";
        var inScript = new HashSet<string>();
        foreach (var line in File.ReadAllLines(ScriptPath()))
        {
            var t = Regex.Match(line, @"CREATE TABLE dbo\.(\w+)");
            if (t.Success) table = t.Groups[1].Value;
            var fk = Regex.Match(line, @"^\s*(\w+)\s+\w+(?:\(\w+\))?\s+(?:NOT NULL|NULL)?\s*CONSTRAINT\s+\w+\s+REFERENCES\s+dbo\.(\w+)\((\w+)\)");
            if (fk.Success) inScript.Add($"{table}.{fk.Groups[1].Value}->{fk.Groups[2].Value}");
        }
        Assert.NotEmpty(inScript);

        var inModel = _db.Model.GetEntityTypes()
            .SelectMany(e => e.GetForeignKeys())
            .Select(k => $"{k.DeclaringEntityType.GetTableName()}.{k.Properties[0].GetColumnName()}->{k.PrincipalEntityType.GetTableName()}")
            .ToHashSet();

        var missing = inScript.Where(x => !inModel.Contains(x)).ToList();
        Assert.True(missing.Count == 0, "Foreign keys in the SQL script but not in the EF model: " + string.Join(", ", missing));
    }

    [Fact]
    public void The_test_database_enforces_foreign_keys()
    {
        using var cmd = _conn.CreateCommand();
        cmd.CommandText = "PRAGMA foreign_keys";
        Assert.Equal(1L, cmd.ExecuteScalar());
    }
}
