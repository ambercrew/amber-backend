using Amber.Application.Sync.Commands;
using Amber.Application.Users.Commands.RefreshUserSession;
using Amber.WebApi.Exceptions;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Mvc;

namespace Amber.WebApi.Middlewares;

internal sealed class DefaultExceptionHandler<T>(ILogger<T> logger) : IExceptionHandler
    where T : Exception
{
    public async ValueTask<bool> TryHandleAsync(
        HttpContext httpContext,
        Exception exception,
        CancellationToken cancellationToken
    )
    {
        if (exception is not T)
        {
            return false;
        }
        logger.LogInformation(exception, "Exception occured: {Message}.", exception.Message);

        var statusCode = exception switch
        {
            UnauthorizedException => StatusCodes.Status401Unauthorized,
            InvalidRefreshTokenException => StatusCodes.Status401Unauthorized,
            ConcurrentRefreshException => StatusCodes.Status409Conflict,
            ClientUpgradeRequiredException => StatusCodes.Status426UpgradeRequired,
            InsufficientStorageException => StatusCodes.Status507InsufficientStorage,
            // Kestrel's own request errors, e.g. 413 when a body exceeds its size limit.
            BadHttpRequestException badRequest => badRequest.StatusCode,
            _ => StatusCodes.Status400BadRequest,
        };
        httpContext.Response.StatusCode = statusCode;

        await httpContext.Response.WriteAsJsonAsync(
            new ProblemDetails { Detail = exception.Message, Status = statusCode },
            cancellationToken
        );

        return true;
    }
}
