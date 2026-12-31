using Levante.AuditMesh.Application.Commands;
using Levante.AuditMesh.Persistence.Postgres;
using Levante.AuditMesh.Tests.Integration.Persistence;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Testcontainers.PostgreSql;

[assembly: AssemblyFixture(typeof(PostgresFixture))]

namespace Levante.AuditMesh.Tests.Integration.Persistence;

/// <summary>One server for all tests. Every test gets its own database, copied from a migrated one.</summary>
public sealed class PostgresFixture : IAsyncLifetime
{
    private const string Template = "migrated";

    public PostgreSqlContainer Server { get; } = new PostgreSqlBuilder("postgres:18.7")
        .WithDatabase("empty")
        // Every test has a database and pools of its own, and many run at once.
        .WithCommand("-c", "max_connections=400")
        .Build();

    public async ValueTask InitializeAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await Server.StartAsync(ct);
        await using var services = CreateServices(await CreateDatabaseAsync(Template, "template0", ct));
        await using var scope = services.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<SchemaMigrator>().ApplyAsync(ct);
        NpgsqlConnection.ClearAllPools();
    }

    /// <returns>Connection string of a new database with the current schema.</returns>
    public Task<string> CreateMigratedAsync(CancellationToken ct) => CreateDatabaseAsync(Name(), Template, ct);

    public Task<string> CreateEmptyAsync(CancellationToken ct) => CreateDatabaseAsync(Name(), "template0", ct);

    public static ServiceProvider CreateServices(string connectionString, TimeProvider? time = null, Action<IServiceCollection>? configure = null)
    {
        var services = new ServiceCollection()
            .AddLogging()
            .AddSingleton(time ?? TimeProvider.System)
            .AddPostgresPersistence(connectionString)
            .AddScoped<ApprovalGate>();
        configure?.Invoke(services);
        return services.BuildServiceProvider(validateScopes: true);
    }

    public async ValueTask DisposeAsync() => await Server.DisposeAsync();

    private static string Name() => "test_" + Guid.NewGuid().ToString("N");

    private async Task<string> CreateDatabaseAsync(string name, string template, CancellationToken ct)
    {
        await using var connection = new NpgsqlConnection(Server.GetConnectionString());
        await connection.OpenAsync(ct);
        await using var command = connection.CreateCommand();
        command.CommandText = $"CREATE DATABASE {name} TEMPLATE {template}";
        await command.ExecuteNonQueryAsync(ct);
        // The pool of a finished test must not hold its connections until the end of the run.
        return new NpgsqlConnectionStringBuilder(Server.GetConnectionString())
        {
            Database = name,
            MaxPoolSize = 10,
            ConnectionIdleLifetime = 5,
            ConnectionPruningInterval = 2,
        }.ConnectionString;
    }
}
