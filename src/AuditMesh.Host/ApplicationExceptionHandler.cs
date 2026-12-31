using Levante.AuditMesh.Application.Access;
using Levante.AuditMesh.Application.Agents;
using Levante.AuditMesh.Application.Artifacts;
using Levante.AuditMesh.Application.Commands;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Mvc;

namespace Levante.AuditMesh.Host;

/// <summary>Turns expected failures of use cases into problem details. Everything else stays a plain 500 without a text.</summary>
internal sealed class ApplicationExceptionHandler(IProblemDetailsService problems) : IExceptionHandler
{
    public ValueTask<bool> TryHandleAsync(HttpContext context, Exception exception, CancellationToken cancellationToken)
    {
        int? status = exception switch
        {
            ObjectNotFoundException => StatusCodes.Status404NotFound,
            AccessForbiddenException => StatusCodes.Status403Forbidden,
            InvalidCommandException => StatusCodes.Status400BadRequest,
            QueueFullException => StatusCodes.Status429TooManyRequests,
            IdempotencyConflictException => StatusCodes.Status409Conflict,
            VersionConflictException => StatusCodes.Status412PreconditionFailed,
            ApprovalRequiredException => StatusCodes.Status409Conflict,
            AgentVersionException => StatusCodes.Status409Conflict,
            ExpiredArtifactException => StatusCodes.Status410Gone,
            DamagedArtifactException => StatusCodes.Status500InternalServerError,
            _ => null,
        };
        if (status is null)
        {
            return ValueTask.FromResult(false);
        }

        context.Response.StatusCode = status.Value;
        return problems.TryWriteAsync(new ProblemDetailsContext
        {
            HttpContext = context,
            ProblemDetails = new ProblemDetails { Status = status, Detail = exception.Message },
        });
    }
}
