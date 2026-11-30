using System.Net;
using System.Security.Claims;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using PerfumeFactory.Business.Services;

namespace PerfumeFactory.Api.Controllers;

public record SetupRequest(string Username, string Password, string? SetupKey);
public record LoginRequest(string Username, string Password);
public record ResetPasswordRequest(string? Username, string? ResetKey, string? NewPassword);
public record ChangePasswordRequest(string Current, string Next);

[ApiController]
[Route("api/auth")]
public class AuthController : ControllerBase
{
    private readonly AuthService _auth;
    private readonly IConfiguration _config;
    private readonly IWebHostEnvironment _env;
    private readonly ILogger<AuthController> _log;

    public AuthController(AuthService auth, IConfiguration config, IWebHostEnvironment env, ILogger<AuthController> log)
    {
        _auth = auth;
        _config = config;
        _env = env;
        _log = log;
    }

    [AllowAnonymous]
    [HttpGet("status")]
    public async Task<IActionResult> Status() => Ok(new
    {
        setupRequired = !await _auth.HasUsersAsync(),
        authenticated = User.Identity?.IsAuthenticated == true,
        username = User.Identity?.Name
    });

    /// <summary>One-time creation of the owner account. Allowed from the same computer, or with Auth:SetupKey from appsettings.</summary>
    [AllowAnonymous]
    [HttpPost("setup")]
    public async Task<IActionResult> Setup(SetupRequest request)
    {
        // Online (Production): the setup key is the only way in. The "same computer" shortcut exists only in Development.
        var ip = HttpContext.Connection.RemoteIpAddress;
        var local = _env.IsDevelopment() && ip != null && IPAddress.IsLoopback(ip);
        var key = _config["Auth:SetupKey"];
        var keyOk = !string.IsNullOrEmpty(key) && key.Length >= 16 && request.SetupKey != null
            && System.Security.Cryptography.CryptographicOperations.FixedTimeEquals(
                System.Text.Encoding.UTF8.GetBytes(key), System.Text.Encoding.UTF8.GetBytes(request.SetupKey));
        if (!local && !keyOk)
            return StatusCode(403, new { error = "First-time setup needs the setup key." });
        try
        {
            var user = await _auth.CreateOwnerAsync(request.Username, request.Password);
            await SignIn(user.Id, user.Username);
            return Ok(new { username = user.Username });
        }
        catch (BusinessRuleException ex) { return BadRequest(new { error = ex.Message }); }
    }

    [AllowAnonymous]
    [HttpPost("login")]
    public async Task<IActionResult> Login(LoginRequest request)
    {
        try
        {
            var user = await _auth.LoginAsync(request.Username, request.Password);
            if (user == null)
            {
                _log.LogWarning("Failed login for '{User}' from {Ip}", request.Username, HttpContext.Connection.RemoteIpAddress);
                return Unauthorized(new { error = "Wrong username or password." });
            }
            await SignIn(user.Id, user.Username);
            return Ok(new { username = user.Username });
        }
        catch (BusinessRuleException ex) { return StatusCode(429, new { error = ex.Message }); }
    }

    [HttpPost("logout")]
    public async Task<IActionResult> Logout()
    {
        await HttpContext.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
        return Ok();
    }

    [HttpPost("change-password")]
    public async Task<IActionResult> ChangePassword(ChangePasswordRequest request)
    {
        var id = int.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)!);
        try
        {
            await _auth.ChangePasswordAsync(id, request.Current, request.Next);
            return Ok();
        }
        catch (BusinessRuleException ex) { return BadRequest(new { error = ex.Message }); }
    }

    // Throttle for the reset key, shared by all callers: 5 wrong keys lock the endpoint for 10 minutes.
    private static readonly object ResetLock = new();
    private static int _resetFails;
    private static DateTime _resetLockedUntil = DateTime.MinValue;

    /// <summary>Forgot-password reset. Exists only while Auth:ResetKey (16+ chars) is set in the host settings; without it the endpoint answers 404.</summary>
    [AllowAnonymous]
    [HttpPost("reset-password")]
    public async Task<IActionResult> ResetPassword(ResetPasswordRequest request)
    {
        var key = _config["Auth:ResetKey"];
        if (string.IsNullOrEmpty(key) || key.Length < 16)
            return NotFound(new { error = "Password reset is not enabled." });
        lock (ResetLock)
        {
            if (_resetLockedUntil > DateTime.UtcNow)
                return StatusCode(429, new { error = "Too many wrong attempts. Try again in a few minutes." });
        }
        var ok = request.ResetKey != null && System.Security.Cryptography.CryptographicOperations.FixedTimeEquals(
            System.Text.Encoding.UTF8.GetBytes(key), System.Text.Encoding.UTF8.GetBytes(request.ResetKey));
        if (!ok)
        {
            lock (ResetLock)
            {
                if (++_resetFails >= 5) { _resetLockedUntil = DateTime.UtcNow.AddMinutes(10); _resetFails = 0; }
            }
            return StatusCode(403, new { error = "Wrong reset key." });
        }
        try
        {
            await _auth.ResetPasswordAsync(request.Username, request.NewPassword ?? "");
            lock (ResetLock) { _resetFails = 0; }
            return Ok();
        }
        catch (BusinessRuleException ex) { return BadRequest(new { error = ex.Message }); }
    }

    private Task SignIn(int id, string username)
    {
        var identity = new ClaimsIdentity(new[]
        {
            new Claim(ClaimTypes.NameIdentifier, id.ToString()),
            new Claim(ClaimTypes.Name, username)
        }, CookieAuthenticationDefaults.AuthenticationScheme);
        return HttpContext.SignInAsync(CookieAuthenticationDefaults.AuthenticationScheme, new ClaimsPrincipal(identity),
            new AuthenticationProperties { IsPersistent = false });
    }
}
