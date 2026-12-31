using Levante.AuditMesh.Domain.Runs;
using Levante.AuditMesh.Domain.Workspaces;
using Levante.AuditMesh.Persistence.Postgres;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace Levante.AuditMesh.Tests.Integration.Persistence;

public sealed class SchemaTests(PostgresFixture postgres)
{
    [Fact]
    public async Task Should_Be_Usable_When_The_Migration_Runs_Twice_And_In_Parallel()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var services = PostgresFixture.CreateServices(await postgres.CreateEmptyAsync(ct));

        await Task.WhenAll(MigrateAsync(services, ct), MigrateAsync(services, ct));
        await MigrateAsync(services, ct);

        await using var scope = services.CreateAsyncScope();
        Assert.Null(await scope.ServiceProvider.GetRequiredService<SchemaMigrator>().FindProblemAsync(ct));
    }

    [Fact]
    public void Should_Have_A_Migration_When_The_Model_Changed()
    {
        using var services = PostgresFixture.CreateServices("Host=localhost");
        using var scope = services.CreateScope();

        Assert.False(scope.ServiceProvider.GetRequiredService<AuditMeshDbContext>().Database.HasPendingModelChanges());
    }

    [Theory]
    [InlineData("DELETE FROM auditmesh.migrations", "older")]
    [InlineData("INSERT INTO auditmesh.migrations VALUES ('99990101000000_Future', '99')", "newer")]
    public async Task Should_Not_Be_Ready_When_The_Schema_Is_Another_One(string change, string expected)
    {
        var ct = TestContext.Current.CancellationToken;
        var connection = await postgres.CreateMigratedAsync(ct);
        await using var host = CreateHost(connection);
        using var client = host.CreateClient();
        await WaitUntilReadyAsync(client, ct);

        await ExecuteAsync(connection, change, ct);

        Assert.Equal("Unhealthy", await (await client.GetAsync("/health/ready", ct)).Content.ReadAsStringAsync(ct));
        await using var scope = host.Services.CreateAsyncScope();
        Assert.Contains(
            expected, await scope.ServiceProvider.GetRequiredService<SchemaMigrator>().FindProblemAsync(ct), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Should_Not_Be_Ready_And_Not_Log_The_Password_When_The_Migration_Failed()
    {
        var ct = TestContext.Current.CancellationToken;
        var connection = await postgres.CreateEmptyAsync(ct);
        // The name is taken: the migration breaks in the middle and leaves nothing behind.
        await ExecuteAsync(connection, "CREATE SCHEMA auditmesh; CREATE TABLE auditmesh.runs (id int)", ct);
        var dll = typeof(Program).Assembly.Location;

        var migration = await RunMigrationAsync(connection);
        var denied = await RunMigrationAsync(new NpgsqlConnectionStringBuilder(connection) { Password = "canary-wrong" }.ConnectionString);

        Assert.NotEqual(0, migration.ExitCode);
        Assert.NotEqual(0, denied.ExitCode);
        Assert.Contains("password authentication failed", denied.Output, StringComparison.Ordinal);
        Assert.DoesNotContain("canary-wrong", denied.Output, StringComparison.Ordinal);
        await using var host = CreateHost(connection);
        using var client = host.CreateClient();
        Assert.Equal("Unhealthy", await (await client.GetAsync("/health/ready", ct)).Content.ReadAsStringAsync(ct));

        await ExecuteAsync(connection, "DROP TABLE auditmesh.runs", ct);
        (await RunMigrationAsync(connection)).Succeeded();
        await WaitUntilReadyAsync(client, ct);

        // The connection string goes through the environment of "env", so it is not a secret here: the server lives for one test run.
        Task<CommandResult> RunMigrationAsync(string value) => Command.RunAsync(
            "env", Path.GetDirectoryName(dll)!, ct, "ConnectionStrings__auditmesh=" + value, "dotnet", dll, "migrate");
    }

    [Fact]
    public async Task Should_Keep_The_Rows_Of_The_First_Version_When_The_Schema_Is_Upgraded()
    {
        var ct = TestContext.Current.CancellationToken;
        var connection = await postgres.CreateEmptyAsync(ct);
        await using var services = PostgresFixture.CreateServices(connection);
        await using var scope = services.CreateAsyncScope();
        var database = scope.ServiceProvider.GetRequiredService<AuditMeshDbContext>();
        await database.GetService<IMigrator>().MigrateAsync(database.Database.GetMigrations().First(), ct);
        await ExecuteAsync(connection, """
            INSERT INTO auditmesh.workspaces VALUES ('shop', '{}', 'hash', now());
            INSERT INTO auditmesh.schedules VALUES ('shop', 'nightly', '0 0 2 * * ?', 'UTC', true, true, 3);
            INSERT INTO auditmesh.runs (id, workspace, repositories, mode, trigger, trigger_key, requested_by, configuration, configuration_hash, created_at, status, cancel_requested, version)
            VALUES (gen_random_uuid(), 'shop', ARRAY['api'], 'Full', 'Manual', 'manual/1', 'tester', '{}', 'hash', now(), 'Succeeded', false, 1);
            """, ct);

        await MigrateAsync(services, ct);

        var schedule = await database.Schedules.SingleAsync(ct);
        Assert.True(schedule is { Paused: true, Active: true, Version: 3, Origin: ScheduleOrigin.Settings, Mode: RunMode.Full });
        Assert.Equal(RunStatus.Succeeded, (await database.Runs.SingleAsync(ct)).Status);
        // The settings file is stored again at the next start: the first version did not keep everything of it.
        Assert.Empty((await database.Workspaces.SingleAsync(ct)).ConfigurationHash);
    }

    [Fact]
    public async Task Should_Keep_The_Data_When_A_Backup_Is_Restored()
    {
        var ct = TestContext.Current.CancellationToken;
        var source = await postgres.CreateMigratedAsync(ct);
        var target = await postgres.CreateEmptyAsync(ct);
        var run = TestData.Run();
        await using (var services = PostgresFixture.CreateServices(source))
        await using (var scope = services.CreateAsyncScope())
        {
            var database = scope.ServiceProvider.GetRequiredService<AuditMeshDbContext>();
            database.AddRange(TestData.Workspace(), run);
            await database.SaveChangesAsync(ct);
        }

        var user = new NpgsqlConnectionStringBuilder(source).Username;
        var result = await postgres.Server.ExecAsync(
            ["sh", "-c", $"pg_dump -U {user} -Fc {Name(source)} > /tmp/backup && pg_restore -U {user} --exit-on-error -d {Name(target)} /tmp/backup"], ct);

        Assert.True(result.ExitCode == 0, result.Stderr);
        await using var restored = PostgresFixture.CreateServices(target);
        await using var check = restored.CreateAsyncScope();
        Assert.Null(await check.ServiceProvider.GetRequiredService<SchemaMigrator>().FindProblemAsync(ct));
        var copy = await check.ServiceProvider.GetRequiredService<AuditMeshDbContext>().Runs.SingleAsync(ct);
        Assert.Equal(run, copy with { Repositories = run.Repositories });
        Assert.Equal(run.Repositories, copy.Repositories);

        static string Name(string connection) => new NpgsqlConnectionStringBuilder(connection).Database!;
    }

    /// <summary>The settings are stored in the background after the start.</summary>
    private static async Task WaitUntilReadyAsync(HttpClient client, CancellationToken ct)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(15));
        while (!(await client.GetAsync("/health/ready", timeout.Token)).IsSuccessStatusCode)
        {
            await Task.Delay(50, timeout.Token);
        }
    }

    private static async Task MigrateAsync(ServiceProvider services, CancellationToken ct)
    {
        await using var scope = services.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<SchemaMigrator>().ApplyAsync(ct);
    }

    private static WebApplicationFactory<Program> CreateHost(string connection) =>
        new WebApplicationFactory<Program>().WithWebHostBuilder(web => web
            .UseEnvironment("Production")
            .UseSetting("ConnectionStrings:auditmesh", connection));

    private static async Task ExecuteAsync(string connection, string sql, CancellationToken ct)
    {
        await using var source = NpgsqlDataSource.Create(connection);
        await using var command = source.CreateCommand(sql);
        await command.ExecuteNonQueryAsync(ct);
    }
}
