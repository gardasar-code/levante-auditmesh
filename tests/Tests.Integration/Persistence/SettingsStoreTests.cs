using Levante.AuditMesh.Application.Settings;
using Levante.AuditMesh.Domain;
using Levante.AuditMesh.Domain.Runs;
using Levante.AuditMesh.Persistence.Postgres;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Levante.AuditMesh.Tests.Integration.Persistence;

public sealed class SettingsStoreTests(PostgresFixture postgres)
{
    [Fact]
    public async Task Should_Keep_The_History_And_The_Pause_When_The_Settings_Change()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var services = PostgresFixture.CreateServices(await postgres.CreateMigratedAsync(ct));
        await using var scope = services.CreateAsyncScope();
        var store = scope.ServiceProvider.GetRequiredService<ISettingsStore>();
        var database = scope.ServiceProvider.GetRequiredService<AuditMeshDbContext>();
        var first = Create(["api", "web"], ["nightly", "weekly"]);

        Assert.True(await store.ApplyAsync(first, ct));
        Assert.False(await store.ApplyAsync(first, ct));
        await database.Schedules.Where(static row => row.Id == "nightly").ExecuteUpdateAsync(static row => row.SetProperty(static item => item.Paused, true), ct);
        Assert.True(await store.ApplyAsync(Create(["api", "worker"], ["nightly"]), ct));

        Assert.Equal(
            [("api", true), ("web", false), ("worker", true)],
            (await database.Repositories.ToListAsync(ct)).Select(static row => (row.Id.Value, row.Active)).Order());
        Assert.Equal(
            [("nightly", true, true), ("weekly", false, false)],
            (await database.Schedules.ToListAsync(ct)).Select(static row => (row.Id, row.Active, row.Paused)).Order());
        Assert.Equal(2, (await store.FindAsync(TestData.Shop, ct))!.Repositories.Count);
        Assert.Null(await store.FindAsync(WorkspaceId.Parse("other"), ct));

        await store.DeactivateOthersAsync([WorkspaceId.Parse("other")], ct);
        Assert.False(await database.Schedules.AnyAsync(static row => row.Active, ct));
        Assert.True(await store.ApplyAsync(Create(["api", "worker"], ["nightly"]), ct));
        Assert.True((await database.Schedules.SingleAsync(static row => row.Id == "nightly", ct)) is { Active: true, Paused: true });
    }

    private static WorkspaceSettings Create(string[] repositories, string[] schedules) => new()
    {
        Id = TestData.Shop,
        Provider = "fake",
        Limits = new LimitSettings(),
        Repositories = [.. repositories.Select(static id => new RepositorySettings
        {
            Id = RepositoryId.Parse(id),
            Source = new SourceSettings { Kind = SourceKind.Local, Path = "/sources/" + id },
            Branch = "main", Profiles = AuditProfiles.All, Exclude = [], Tags = [],
        })],
        Groups = [],
        Relationships = [],
        Schedules = [.. schedules.Select(static id => new ScheduleSettings
        {
            Id = id, Mode = RunMode.Full, Cron = "0 0 4 * * ?", TimeZone = "UTC",
        })],
    };
}
