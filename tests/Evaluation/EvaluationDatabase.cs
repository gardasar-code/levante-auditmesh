using Levante.AuditMesh.Persistence.Postgres;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Testcontainers.PostgreSql;

namespace Levante.AuditMesh.Evaluation;

/// <summary>A server in a container that is thrown away afterwards. An existing installation is never used.</summary>
internal sealed class EvaluationDatabase : IAsyncDisposable
{
    private const string Template = "migrated";

    private readonly PostgreSqlContainer _server = new PostgreSqlBuilder("postgres:18.7").WithDatabase("empty").Build();

    public static async Task<EvaluationDatabase> StartAsync(CancellationToken ct)
    {
        var database = new EvaluationDatabase();
        await database._server.StartAsync(ct);
        await using var services = new ServiceCollection().AddLogging().AddSingleton(TimeProvider.System)
            .AddPostgresPersistence(await database.CreateAsync(Template, "template0", ct)).BuildServiceProvider();
        await using var scope = services.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<SchemaMigrator>().ApplyAsync(ct);
        NpgsqlConnection.ClearAllPools();
        return database;
    }

    public Task<string> CreateAsync(CancellationToken ct) => CreateAsync("audit_" + Guid.NewGuid().ToString("N"), Template, ct);

    public ValueTask DisposeAsync() => _server.DisposeAsync();

    private async Task<string> CreateAsync(string name, string template, CancellationToken ct)
    {
        await using var connection = new NpgsqlConnection(_server.GetConnectionString());
        await connection.OpenAsync(ct);
        await using var command = connection.CreateCommand();
        command.CommandText = $"CREATE DATABASE {name} TEMPLATE {template}";
        await command.ExecuteNonQueryAsync(ct);
        return new NpgsqlConnectionStringBuilder(_server.GetConnectionString()) { Database = name, MaxPoolSize = 10 }.ConnectionString;
    }
}
