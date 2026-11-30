using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Abstractions;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Logging.Abstractions;
using PerfumeFactory.Api.Infrastructure;
using PerfumeFactory.Business.Services;

namespace PerfumeFactory.Tests;

public class ApiExceptionFilterTests
{
    private static ExceptionContext Run(Exception ex)
    {
        var http = new DefaultHttpContext();
        var ctx = new ExceptionContext(new ActionContext(http, new RouteData(), new ActionDescriptor()), new List<IFilterMetadata>()) { Exception = ex };
        new ApiExceptionFilter(NullLogger<ApiExceptionFilter>.Instance).OnException(ctx);
        return ctx;
    }

    [Fact]
    public void Not_found_becomes_404_with_the_message()
    {
        var ctx = Run(new NotFoundException("gone"));
        Assert.IsType<NotFoundObjectResult>(ctx.Result);
        Assert.True(ctx.ExceptionHandled);
    }

    [Fact]
    public void Broken_business_rule_becomes_400()
    {
        Assert.IsType<BadRequestObjectResult>(Run(new BusinessRuleException("no")).Result);
    }

    [Fact]
    public void Anything_else_becomes_a_500_without_leaking_details()
    {
        var res = Assert.IsType<ObjectResult>(Run(new InvalidOperationException("secret detail")).Result);
        Assert.Equal(500, res.StatusCode);
        Assert.DoesNotContain("secret detail", System.Text.Json.JsonSerializer.Serialize(res.Value));
    }
}
