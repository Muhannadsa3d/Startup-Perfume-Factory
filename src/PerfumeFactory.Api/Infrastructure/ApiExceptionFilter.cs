using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using PerfumeFactory.Business.Services;

namespace PerfumeFactory.Api.Infrastructure;

/// <summary>
/// One place that turns service exceptions into HTTP answers, and the one place unexpected errors are logged.
/// Controllers no longer need their own try/catch.
/// </summary>
public class ApiExceptionFilter : IExceptionFilter
{
    private readonly ILogger<ApiExceptionFilter> _log;
    public ApiExceptionFilter(ILogger<ApiExceptionFilter> log) => _log = log;

    public void OnException(ExceptionContext context)
    {
        switch (context.Exception)
        {
            case NotFoundException ex:
                context.Result = new NotFoundObjectResult(new { error = ex.Message });
                break;
            case BusinessRuleException ex:
                context.Result = new BadRequestObjectResult(new { error = ex.Message });
                break;
            default:
                var req = context.HttpContext.Request;
                _log.LogError(context.Exception, "Unhandled error on {Method} {Path}", req.Method, req.Path);
                context.Result = new ObjectResult(new { error = "حصل خطأ في السيرفر. اتسجّل، وحاول تاني." }) { StatusCode = 500 };
                break;
        }
        context.ExceptionHandled = true;
    }
}
