using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.HttpOverrides;
using PerfumeFactory.Business.Services;

namespace PerfumeFactory.Api.Infrastructure;

/// <summary>Startup wiring, kept out of Program.cs so that file only shows the order of things.</summary>
public static class StartupExtensions
{
    public static IServiceCollection AddBusinessServices(this IServiceCollection services)
    {
        services.AddScoped<ICurrentUser, HttpCurrentUser>();
        services.AddScoped<AuditService>();
        services.AddScoped<StockService>();
        services.AddScoped<ItemService>();
        services.AddScoped<PartyService>();
        services.AddScoped<PriceService>();
        services.AddScoped<ExpenseService>();
        services.AddScoped<InvoiceService>();
        services.AddScoped<InvoiceDeletionService>();
        services.AddScoped<PaymentService>();
        services.AddScoped<PartyRankingService>();
        services.AddScoped<ProfitService>();
        services.AddScoped<AuthService>();
        return services;
    }

    public static IServiceCollection AddOwnerAuthentication(this IServiceCollection services, bool forceHttps)
    {
        services.AddAuthentication(CookieAuthenticationDefaults.AuthenticationScheme)
            .AddCookie(o =>
            {
                o.Cookie.Name = "oudia.auth";
                o.Cookie.HttpOnly = true;
                o.Cookie.SameSite = SameSiteMode.Strict;
                o.Cookie.SecurePolicy = forceHttps ? CookieSecurePolicy.Always : CookieSecurePolicy.SameAsRequest;
                // The login lasts as long as the browser session: the cookie carries no Expires/Max-Age,
                // so closing the browser or the installed app window ends it. While it stays open there is
                // no idle timeout, so a long day of use never logs the owner out mid-work.
                o.ExpireTimeSpan = TimeSpan.FromDays(3650);
                o.SlidingExpiration = false;
                o.Cookie.MaxAge = null;
                o.Events.OnRedirectToLogin = ctx => { ctx.Response.StatusCode = 401; return Task.CompletedTask; };
                o.Events.OnRedirectToAccessDenied = ctx => { ctx.Response.StatusCode = 403; return Task.CompletedTask; };
            });
        // Every API endpoint needs a signed-in user unless it is marked [AllowAnonymous].
        services.AddAuthorization(o => o.FallbackPolicy = new AuthorizationPolicyBuilder().RequireAuthenticatedUser().Build());
        return services;
    }

    /// <summary>Settings for running behind the host's HTTPS proxy.</summary>
    public static IServiceCollection AddHostedHttps(this IServiceCollection services)
    {
        services.AddHsts(o => { o.MaxAge = TimeSpan.FromDays(180); o.IncludeSubDomains = false; });
        services.Configure<ForwardedHeadersOptions>(o =>
        {
            o.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
            o.KnownNetworks.Clear(); o.KnownProxies.Clear(); // the host sits in front of the app; there is no other path to it
        });
        return services;
    }

    public static WebApplication UseHostedHttps(this WebApplication app)
    {
        app.UseForwardedHeaders();
        app.UseHsts();
        // Own redirect (UseHttpsRedirection needs a configured HTTPS port, which hosts do not always provide).
        app.Use(async (ctx, next) =>
        {
            if (!ctx.Request.IsHttps)
            {
                ctx.Response.Redirect("https://" + ctx.Request.Host + ctx.Request.PathBase + ctx.Request.Path + ctx.Request.QueryString, permanent: false);
                return;
            }
            await next();
        });
        return app;
    }

    public static WebApplication UseSecurityHeaders(this WebApplication app)
    {
        app.Use(async (ctx, next) =>
        {
            ctx.Response.Headers["X-Content-Type-Options"] = "nosniff";
            ctx.Response.Headers["X-Frame-Options"] = "DENY";
            ctx.Response.Headers["Referrer-Policy"] = "no-referrer";
            await next();
        });
        return app;
    }
}
