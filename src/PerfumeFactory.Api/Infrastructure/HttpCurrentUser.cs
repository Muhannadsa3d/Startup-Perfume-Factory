using PerfumeFactory.Business.Services;

namespace PerfumeFactory.Api.Infrastructure;

/// <summary>The signed-in user of the current HTTP request, if any.</summary>
public class HttpCurrentUser : ICurrentUser
{
    private readonly IHttpContextAccessor _http;
    public HttpCurrentUser(IHttpContextAccessor http) => _http = http;
    public string? UserName => _http.HttpContext?.User.Identity?.Name;
}
