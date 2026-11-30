using System.Security.Cryptography;
using Microsoft.EntityFrameworkCore;
using PerfumeFactory.Data;
using PerfumeFactory.Data.Entities;

namespace PerfumeFactory.Business.Services;

public class AuthService
{
    public const int MinPasswordLength = 8;
    public const int MaxPasswordLength = 128;
    private const int MaxFailedLogins = 5;
    private static readonly TimeSpan LockTime = TimeSpan.FromMinutes(5);
    private const int Iterations = 600_000;
    private const int SaltSize = 16;
    private const int HashSize = 32;

    private readonly AppDbContext _db;

    public AuthService(AppDbContext db) => _db = db;

    public Task<bool> HasUsersAsync() => _db.Users.AnyAsync();

    /// <summary>Creates the first (owner) account. Works only while no account exists.</summary>
    public async Task<AppUser> CreateOwnerAsync(string username, string password)
    {
        if (await HasUsersAsync()) throw new BusinessRuleException("The owner account already exists.");
        username = (username ?? "").Trim();
        if (username.Length < 3 || username.Length > 60) throw new BusinessRuleException("Username must be 3 to 60 characters.");
        CheckPassword(username, password);

        var user = new AppUser { Username = username, PasswordHash = Hash(password) };
        _db.Users.Add(user);
        await _db.SaveChangesAsync();
        return user;
    }

    /// <summary>Returns the user when the password is right. Null for a wrong username or password. Throws when locked.</summary>
    public async Task<AppUser?> LoginAsync(string username, string password)
    {
        username = (username ?? "").Trim();
        var user = await _db.Users.FirstOrDefaultAsync(u => u.Username == username);
        if (user == null)
        {
            Verify(password ?? "", DummyHash); // keep the time similar for unknown names
            return null;
        }
        if (user.LockedUntilUtc is { } until && until > DateTime.UtcNow)
            throw new BusinessRuleException("Too many wrong attempts. Try again in a few minutes.");

        if (!Verify(password ?? "", user.PasswordHash))
        {
            user.FailedLogins++;
            if (user.FailedLogins >= MaxFailedLogins)
            {
                user.LockedUntilUtc = DateTime.UtcNow.Add(LockTime);
                user.FailedLogins = 0;
            }
            await _db.SaveChangesAsync();
            return null;
        }
        user.FailedLogins = 0;
        user.LockedUntilUtc = null;
        await _db.SaveChangesAsync();
        return user;
    }

    public async Task ChangePasswordAsync(int userId, string current, string next)
    {
        var user = await _db.Users.FindAsync(userId) ?? throw new NotFoundException("User not found.");
        if (!Verify(current ?? "", user.PasswordHash)) throw new BusinessRuleException("Current password is wrong.");
        CheckPassword(user.Username, next);
        user.PasswordHash = Hash(next);
        await _db.SaveChangesAsync();
    }

    /// <summary>Owner password reset (used by the Auth:ResetKey flow). Resets the only account, or the named one when several exist. Clears any lockout.</summary>
    public async Task ResetPasswordAsync(string? username, string newPassword)
    {
        username = (username ?? "").Trim();
        var users = await _db.Users.ToListAsync();
        if (users.Count == 0) throw new BusinessRuleException("No account exists yet.");
        AppUser? user = username.Length > 0
            ? users.FirstOrDefault(u => string.Equals(u.Username, username, StringComparison.Ordinal))
            : (users.Count == 1 ? users[0] : null);
        if (user == null) throw new BusinessRuleException("Account not found. Write the username.");
        CheckPassword(user.Username, newPassword);
        user.PasswordHash = Hash(newPassword);
        user.FailedLogins = 0;
        user.LockedUntilUtc = null;
        await _db.SaveChangesAsync();
    }

    private static void CheckPassword(string username, string? password)
    {
        if (string.IsNullOrEmpty(password) || password.Length < MinPasswordLength)
            throw new BusinessRuleException($"Password must be at least {MinPasswordLength} characters.");
        if (password.Length > MaxPasswordLength)
            throw new BusinessRuleException($"Password must be at most {MaxPasswordLength} characters.");
        if (string.Equals(password, username, StringComparison.OrdinalIgnoreCase))
            throw new BusinessRuleException("Password must not be the same as the username.");
    }

    // Stored as: v1.iterations.salt.hash (base64). PBKDF2 with SHA-256.
    public static string Hash(string password)
    {
        var salt = RandomNumberGenerator.GetBytes(SaltSize);
        var hash = Rfc2898DeriveBytes.Pbkdf2(password, salt, Iterations, HashAlgorithmName.SHA256, HashSize);
        return $"v1.{Iterations}.{Convert.ToBase64String(salt)}.{Convert.ToBase64String(hash)}";
    }

    public static bool Verify(string password, string stored)
    {
        var parts = stored.Split('.');
        if (parts.Length != 4 || parts[0] != "v1" || !int.TryParse(parts[1], out var iterations)) return false;
        var salt = Convert.FromBase64String(parts[2]);
        var expected = Convert.FromBase64String(parts[3]);
        var actual = Rfc2898DeriveBytes.Pbkdf2(password, salt, iterations, HashAlgorithmName.SHA256, expected.Length);
        return CryptographicOperations.FixedTimeEquals(actual, expected);
    }

    private static readonly string DummyHash = Hash(Guid.NewGuid().ToString("N"));
}
