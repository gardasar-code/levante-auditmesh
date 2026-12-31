using System.Net;
using System.Text.Json;
using Levante.AuditMesh.Application.Artifacts;
using Levante.AuditMesh.Domain.Findings;
using Levante.AuditMesh.Domain.Runs;
using Levante.AuditMesh.Host.Background;
using Levante.AuditMesh.Persistence.Postgres;
using Levante.AuditMesh.Tests.Integration.Api;
using Levante.AuditMesh.Tests.Integration.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using ModelContextProtocol.Protocol;

namespace Levante.AuditMesh.Tests.Integration.Operations;

public sealed class RetentionTests(PostgresFixture postgres)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Should_Keep_What_An_Open_Finding_Needs_When_The_Time_Is_Over()
    {
        await using var pipeline = await AuditPipeline.CreateAsync(postgres, Ct);
        await pipeline.RunAsync(Ct, repositories: "orders-api");
        var all = Files(pipeline.Artifacts);
        SetWritten(pipeline.Artifacts, pipeline.Time.GetUtcNow());

        pipeline.Time.Advance(TimeSpan.FromDays(179));
        Assert.Equal(0, await CleanAsync());
        pipeline.Time.Advance(TimeSpan.FromDays(2));
        Assert.True(await CleanAsync() > 0);

        var needed = (await pipeline.QueryAsync(static database => database.FindingOccurrences.Select(static row => row.Details), Ct))
            .Select(static json => JsonElement.Parse(json).GetProperty("artifact").GetString()!).Distinct().Order().ToList();
        Assert.NotEmpty(needed);
        Assert.Equal(needed, Files(pipeline.Artifacts));
        Assert.Equal(all.Except(needed), await pipeline.QueryAsync(static database => database.Artifacts.Where(static row => row.RemovedAt != null).OrderBy(static row => row.Sha256).Select(static row => row.Sha256), Ct));

        // A hidden finding comes back one day, a refuted one does not.
        await SetStatusAsync(FindingStatus.Suppressed);
        Assert.Equal(0, await CleanAsync());
        await SetStatusAsync(FindingStatus.FalsePositive);
        Assert.Equal(needed.Count, await CleanAsync());
        Assert.Empty(Files(pipeline.Artifacts));

        // The same evidence is found again.
        await SetStatusAsync(FindingStatus.Open);
        Assert.Equal(RunStatus.Succeeded, (await pipeline.RunAsync(Ct, repositories: "orders-api")).Status);
        Assert.Subset(Files(pipeline.Artifacts).ToHashSet(), needed.ToHashSet());
        Assert.Empty(await pipeline.QueryAsync(database => database.Artifacts.Where(row => needed.Contains(row.Sha256) && row.RemovedAt != null), Ct));

        Task<int> CleanAsync() => pipeline.DoAsync<RetentionService, int>(static (service, ct) => service.RemoveExpiredAsync(ct), Ct);
        Task SetStatusAsync(FindingStatus status) => pipeline.DoAsync<AuditMeshDbContext, int>(
            (database, ct) => database.Findings.ExecuteUpdateAsync(set => set.SetProperty(static row => row.Status, status), ct), Ct);
    }

    /// <summary>A file is written before the row that refers to it. The cleaning in between must not take it.</summary>
    [Fact]
    public async Task Should_Leave_The_File_When_Somebody_Is_Saving_The_Same_Content()
    {
        await using var pipeline = await AuditPipeline.CreateAsync(postgres, Ct);
        await pipeline.RunAsync(Ct, repositories: "orders-api");
        var file = Files(pipeline.Artifacts)[0];
        var content = await pipeline.DoAsync<IArtifactFiles, byte[]?>((files, ct) => files.ReadAsync(TestData.Shop, file, ct), Ct);
        var old = DateTimeOffset.UtcNow.AddDays(-3);
        SetWritten(pipeline.Artifacts, old);

        await pipeline.DoAsync<IArtifactFiles, bool>(
            async (files, ct) =>
            {
                await files.WriteAsync(TestData.Shop, file, content, ct);
                Assert.False(files.Remove(TestData.Shop, file, old.AddDays(1)));
                Assert.Equal(content, await files.ReadAsync(TestData.Shop, file, ct));
                SetWritten(pipeline.Artifacts, old);
                Assert.True(files.Remove(TestData.Shop, file, old.AddDays(1)));
                Assert.True(files.Remove(TestData.Shop, file, old.AddDays(1)));
                return true;
            },
            Ct);
        Assert.DoesNotContain(file, Files(pipeline.Artifacts));
    }

    [Fact]
    public async Task Should_Say_That_It_Is_Gone_When_A_Removed_Report_Is_Read()
    {
        await using var host = await AuditHost.CreateAsync(postgres, Ct);
        var run = await host.RunAsync(Ct, "orders-api");
        await using (var scope = host.Services.CreateAsyncScope())
        {
            var past = DateTimeOffset.UtcNow.AddDays(-3);
            await scope.ServiceProvider.GetRequiredService<AuditMeshDbContext>().Artifacts.ExecuteUpdateAsync(set => set.SetProperty(static row => row.ExpiresAt, past), Ct);
            SetWritten(host.Artifacts, past);
        }

        await host.Services.GetRequiredService<SystemWatch>().CleanAsync(Ct);

        using var client = host.Client("viewer");
        using var response = await client.GetAsync($"{AuditHost.Runs}/{run}/report", Ct);
        Assert.Equal(HttpStatusCode.Gone, response.StatusCode);
        Assert.Contains("retention", await response.Content.ReadAsStringAsync(Ct));
        await using var mcp = await host.ConnectAsync("viewer", Ct);
        var result = await mcp.CallToolAsync("get_run_report", new Dictionary<string, object?> { ["workspace"] = "shop", ["run"] = run }, cancellationToken: Ct);
        Assert.True(result.IsError);
        Assert.Contains("retention", Assert.IsType<TextContentBlock>(Assert.Single(result.Content)).Text);
        // Who may not see it does not learn that it existed.
        using var stranger = host.Client("stranger");
        using var hidden = await stranger.GetAsync($"{AuditHost.Runs}/{run}/report", Ct);
        Assert.Equal(HttpStatusCode.NotFound, hidden.StatusCode);
    }

    private static List<string> Files(string directory) => [.. Directory.EnumerateFiles(directory, "*", SearchOption.AllDirectories).Select(static file => Path.GetFileName(file)).Order()];

    private static void SetWritten(string directory, DateTimeOffset time)
    {
        foreach (var file in Directory.EnumerateFiles(directory, "*", SearchOption.AllDirectories))
        {
            File.SetLastWriteTimeUtc(file, time.UtcDateTime);
        }
    }
}
