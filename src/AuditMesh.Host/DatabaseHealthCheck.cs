using Microsoft.Extensions.Diagnostics.HealthChecks;
using Npgsql;

namespace Levante.AuditMesh.Host;

/// <summary>The database answers a query. A missing connection string is a failure too: the process has nowhere to work.</summary>
internal sealed class DatabaseHealthCheck(IConfiguration configuration, IServiceProvider services) : IHealthCheck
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
            await using var command = services.GetRequiredService<NpgsqlDataSource>().CreateCommand("SELECT 1");
            await command.ExecuteScalarAsync(cancellationToken);
            return HealthCheckResult.Healthy();
        }
        catch (NpgsqlException exception)
        {
            return HealthCheckResult.Unhealthy("The database does not answer.", exception);
        }
    }
}
