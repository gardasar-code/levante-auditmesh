using Levante.AuditMesh.Application.Commands;
using Levante.AuditMesh.Persistence.Postgres;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Testcontainers.PostgreSql;

namespace Levante.AuditMesh.LoadTest;

/// <summary>A server in a container that is thrown away afterwards. An existing installation is never used.</summary>
internal sealed class LoadDatabase : IAsyncDisposable
{
    public const string Image = "postgres:18.7";

    private readonly PostgreSqlContainer _server = new PostgreSqlBuilder(Image).WithCommand("-c", "max_connections=300").Build();

    public static async Task<LoadDatabase> StartAsync(CancellationToken ct)
    {
        var database = new LoadDatabase();
        await database._server.StartAsync(ct);
        return database;
    }

    /// <returns>Connection string of a new database without a schema.</returns>
    public async Task<string> CreateAsync(CancellationToken ct)
    {
        var name = "load_" + Guid.NewGuid().ToString("N");
        await using var connection = new NpgsqlConnection(_server.GetConnectionString());
        await connection.OpenAsync(ct);
        await using var command = connection.CreateCommand();
        command.CommandText = $"CREATE DATABASE {name}";
        await command.ExecuteNonQueryAsync(ct);
        return new NpgsqlConnectionStringBuilder(_server.GetConnectionString()) { Database = name, MaxPoolSize = 80 }.ConnectionString;
    }

    public static ServiceProvider CreateServices(string connection, Action<IServiceCollection>? configure = null)
    {
        var services = new ServiceCollection().AddLogging().AddSingleton(TimeProvider.System).AddPostgresPersistence(connection).AddScoped<ApprovalGate>();
        configure?.Invoke(services);
        return services.BuildServiceProvider(validateScopes: true);
    }

    public ValueTask DisposeAsync() => _server.DisposeAsync();
}
