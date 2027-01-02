using Levante.AuditMesh.Application.Settings;
using Levante.AuditMesh.Domain.Runs;
using Levante.AuditMesh.Domain.Workspaces;
using Levante.AuditMesh.Host.Background;
using Levante.AuditMesh.Persistence.Postgres;
using Levante.AuditMesh.Tests.Integration.Persistence;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Quartz;

namespace Levante.AuditMesh.Tests.Integration.Queue;

public sealed class SchedulerTests(PostgresFixture postgres)
{
    [Fact]
    public async Task Should_Catch_Up_Once_When_The_Host_Was_Down()
    {
        var ct = TestContext.Current.CancellationToken;
        var connection = await postgres.CreateMigratedAsync(ct);
        await BackgroundExtensions.ProvisionSchedulerAsync(connection, ct);
        await BackgroundExtensions.ProvisionSchedulerAsync(connection, ct);
        await using var services = PostgresFixture.CreateServices(connection);
        await using var scope = services.CreateAsyncScope();
        // Hourly, but not in the next minutes of the test.
        var minute = (DateTimeOffset.UtcNow.Minute + 30) % 60;
        await scope.ServiceProvider.GetRequiredService<ISettingsStore>().ApplyAsync(QueueTests.Settings($"0 {minute} * * * ?"), ct);
        var runs = scope.ServiceProvider.GetRequiredService<AuditMeshDbContext>().Runs;

        await using (var host = CreateHost(connection))
        {
            _ = host.Server;
            await WaitAsync(async () => await ScalarAsync<long>(connection, "SELECT count(*) FROM quartz.qrtz_triggers", ct) == 1, ct);
        }

        Assert.Empty(await runs.ToListAsync(ct));
        // Three planned moments passed while nobody was running.
        var missed = DateTimeOffset.UtcNow.AddHours(-3);
        await ScalarAsync<object>(connection, $"UPDATE quartz.qrtz_triggers SET next_fire_time = {missed.UtcTicks} RETURNING next_fire_time", ct);

        // Two processes, and both have a scheduler.
        await using (var host = CreateHost(connection))
        await using (var second = CreateHost(connection))
        {
            await Task.WhenAll(Task.Run(() => host.Server, ct), Task.Run(() => second.Server, ct));
            await WaitAsync(() => runs.AnyAsync(ct), ct);
            await Task.Delay(TimeSpan.FromSeconds(3), ct);
        }

        var run = Assert.Single(await runs.ToListAsync(ct));
        Assert.Equal((RunTrigger.Schedule, "nightly", "scheduler"), (run.Trigger, run.ScheduleId, run.RequestedBy));
        var schedule = Assert.Single(await scope.ServiceProvider.GetRequiredService<AuditMeshDbContext>().Schedules.AsNoTracking().ToListAsync(ct));
        Assert.Equal((MissedReason.NotRunning, 1L), (schedule.MissedReason, schedule.Version));
        // The one of the clock and those of the expression after it.
        Assert.InRange(schedule.MissedCount, 3, 4);
        Assert.InRange(schedule.MissedAt!.Value, DateTimeOffset.UtcNow.AddHours(-1), DateTimeOffset.UtcNow);
    }

    /// <summary>What an operator gets on the two nights when the clocks change in Madrid. A missing 02:30 becomes 03:00.</summary>
    [Theory]
    [InlineData("2026-03-28T23:00:00Z", "2026-03-29T01:00:00Z", "2026-03-30T00:30:00Z")]
    [InlineData("2026-10-24T22:00:00Z", "2026-10-25T00:30:00Z", "2026-10-26T01:30:00Z")]
    public void Should_Run_Once_A_Night_When_The_Hour_Is_Missing_Or_Repeated(string from, params string[] expected)
    {
        var cron = new CronExpression("0 30 2 * * ?", TimeZoneInfo.FindSystemTimeZoneById("Europe/Madrid"));
        var next = DateTimeOffset.Parse(from, System.Globalization.CultureInfo.InvariantCulture);

        foreach (var moment in expected)
        {
            next = cron.GetNextValidTimeAfter(next)!.Value;
            Assert.Equal(DateTimeOffset.Parse(moment, System.Globalization.CultureInfo.InvariantCulture), next);
        }
    }

    private static WebApplicationFactory<Program> CreateHost(string connection) => new WebApplicationFactory<Program>().WithWebHostBuilder(web => web
        .UseEnvironment("Production")
        .UseSetting("Queue:Workers", "0")
        .UseSetting("ConnectionStrings:auditmesh", connection));

    private static async Task WaitAsync(Func<Task<bool>> condition, CancellationToken ct)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(20));
        while (!await condition())
        {
            await Task.Delay(100, timeout.Token);
        }
    }

    private static async Task<T> ScalarAsync<T>(string connection, string sql, CancellationToken ct)
    {
        await using var source = NpgsqlDataSource.Create(connection);
        await using var command = source.CreateCommand(sql);
        return (T)(await command.ExecuteScalarAsync(ct))!;
    }
}
