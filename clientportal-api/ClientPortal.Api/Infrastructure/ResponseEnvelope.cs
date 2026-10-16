using ClientPortal.Core.Abstractions;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;

namespace ClientPortal.Api.Infrastructure;

/// <summary>Same {message,status,data} envelope the other Onepunch APIs return.</summary>
public sealed record Envelope<T>(string Message, int Status, T? Data);

public sealed class ResponseWrapperFilter : IResultFilter
{
    public void OnResultExecuting(ResultExecutingContext context)
    {
        switch (context.Result)
        {
            case ObjectResult { Value: not null } obj when obj.Value.GetType().IsGenericType && obj.Value.GetType().GetGenericTypeDefinition() == typeof(Envelope<>):
                return;
            case ObjectResult obj:
                var status = obj.StatusCode ?? 200;
                context.Result = new ObjectResult(new Envelope<object>("Success", status, obj.Value)) { StatusCode = status };
                break;
            case EmptyResult or OkResult:
                context.Result = new ObjectResult(new Envelope<object>("Success", 200, null)) { StatusCode = 200 };
                break;
        }
    }

    public void OnResultExecuted(ResultExecutedContext context)
    {
    }
}

public sealed class PortalExceptionHandler(ILogger<PortalExceptionHandler> logger) : IExceptionHandler
{
    public async ValueTask<bool> TryHandleAsync(HttpContext context, Exception exception, CancellationToken ct)
    {
        int status;
        string message;
        object? data = null;
        if (exception is PortalException pe)
        {
            status = pe.Status;
            message = pe.Message;
            if (pe.Code is not null)
                data = new { code = pe.Code };
        }
        else
        {
            logger.LogError(exception, "Unhandled exception");
            status = StatusCodes.Status500InternalServerError;
            message = "Something went wrong.";
        }

        context.Response.StatusCode = status;
        await context.Response.WriteAsJsonAsync(new Envelope<object>(message, status, data), ct);
        return true;
    }
}
