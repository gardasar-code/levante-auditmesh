using System.Data.Common;
using Levante.AuditMesh.Persistence.Postgres;
using Microsoft.Extensions.Diagnostics.HealthChecks;

namespace Levante.AuditMesh.Host;

/// <summary>
/// The database answers and has the schema this version was built for. A missing connection string is a failure too: the process
/// has nowhere to work.
/// </summary>
internal sealed class DatabaseHealthCheck(IConfiguration configuration, IServiceScopeFactory scopes) : IHealthCheck
{
    public const string ConnectionName = "auditmesh";

    public async Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(configuration.GetConnectionString(ConnectionName)))
        {
            return HealthCheckResult.Unhealthy("The database connection is not configured.");
        }

        try
        {
            await using var scope = scopes.CreateAsyncScope();
            var problem = await scope.ServiceProvider.GetRequiredService<SchemaMigrator>().FindProblemAsync(cancellationToken);
            return problem is null ? HealthCheckResult.Healthy() : HealthCheckResult.Unhealthy(problem);
        }
        catch (DbException exception)
        {
            return HealthCheckResult.Unhealthy("The database does not answer.", exception);
        }
    }
}
