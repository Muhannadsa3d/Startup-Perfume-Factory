using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using PerfumeFactory.Data;
using PerfumeFactory.Business.Services;

namespace PerfumeFactory.Tests;

public class AuthServiceTests : IDisposable
{
    private const string Good = "Correct-horse-42";
    private readonly SqliteConnection _conn;
    private readonly AppDbContext _db;
    private readonly AuthService _auth;

    public AuthServiceTests()
    {
        _conn = new SqliteConnection("DataSource=:memory:;Foreign Keys=True");
        _conn.Open();
        _db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>().UseSqlite(_conn).Options);
        _db.Database.EnsureCreated();
        _auth = new AuthService(_db);
    }

    [Fact]
    public async Task Reset_sets_a_new_password_clears_lockout_and_old_password_stops_working()
    {
        await _auth.CreateOwnerAsync("owner", Good);
        for (var i = 0; i < 5; i++) await _auth.LoginAsync("owner", "11111111");
        await Assert.ThrowsAsync<BusinessRuleException>(() => _auth.LoginAsync("owner", Good));
        await _auth.ResetPasswordAsync(null, "90817263");
        Assert.NotNull(await _auth.LoginAsync("owner", "90817263"));
        Assert.Null(await _auth.LoginAsync("owner", Good));
    }

    [Theory]
    [InlineData("12345678")]
    [InlineData("abcd1234")]
    [InlineData("P@ss#w0rd!")]
    [InlineData("مفتاح$%^&*(كلمة")]
    public async Task Eight_characters_letters_or_digits_are_accepted(string password)
    {
        var user = await _auth.CreateOwnerAsync("owner", password);
        Assert.NotNull(await _auth.LoginAsync("owner", password));
        Assert.NotNull(user);
    }

    [Fact]
    public async Task Reset_rejects_weak_password_unknown_user_and_missing_account()
    {
        await Assert.ThrowsAsync<BusinessRuleException>(() => _auth.ResetPasswordAsync(null, "90817263"));
        await _auth.CreateOwnerAsync("owner", Good);
        await Assert.ThrowsAsync<BusinessRuleException>(() => _auth.ResetPasswordAsync(null, "short"));
        await Assert.ThrowsAsync<BusinessRuleException>(() => _auth.ResetPasswordAsync("nobody", "90817263"));
        Assert.NotNull(await _auth.LoginAsync("owner", Good));
    }

    public void Dispose() { _db.Dispose(); _conn.Dispose(); }

    [Fact]
    public async Task Owner_can_be_created_only_once_and_password_is_not_stored_as_text()
    {
        var user = await _auth.CreateOwnerAsync("owner", Good);
        Assert.DoesNotContain(Good, user.PasswordHash);
        await Assert.ThrowsAsync<BusinessRuleException>(() => _auth.CreateOwnerAsync("someone", Good));
    }

    [Theory]
    [InlineData("short")]
    [InlineData("1234567")]
    [InlineData("")]
    public async Task Weak_password_is_rejected(string password) =>
        await Assert.ThrowsAsync<BusinessRuleException>(() => _auth.CreateOwnerAsync("owner", password));

    [Fact]
    public async Task Login_works_with_right_password_and_fails_otherwise()
    {
        await _auth.CreateOwnerAsync("owner", Good);
        Assert.NotNull(await _auth.LoginAsync("owner", Good));
        Assert.Null(await _auth.LoginAsync("owner", "wrong-password"));
        Assert.Null(await _auth.LoginAsync("nobody", Good));
    }

    [Fact]
    public async Task Account_locks_after_five_wrong_attempts_even_with_the_right_password()
    {
        await _auth.CreateOwnerAsync("owner", Good);
        for (var i = 0; i < 5; i++) Assert.Null(await _auth.LoginAsync("owner", "wrong-password"));
        await Assert.ThrowsAsync<BusinessRuleException>(() => _auth.LoginAsync("owner", Good));
    }

    [Fact]
    public async Task Change_password_needs_the_current_one()
    {
        var user = await _auth.CreateOwnerAsync("owner", Good);
        await Assert.ThrowsAsync<BusinessRuleException>(() => _auth.ChangePasswordAsync(user.Id, "00000000", "55667788"));
        await _auth.ChangePasswordAsync(user.Id, Good, "55667788");
        Assert.Null(await _auth.LoginAsync("owner", Good));
        Assert.NotNull(await _auth.LoginAsync("owner", "55667788"));
    }
}
