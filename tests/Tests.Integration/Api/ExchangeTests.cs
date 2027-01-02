using System.Net;
using System.Net.Http.Json;
using Levante.AuditMesh.Application;
using Levante.AuditMesh.Application.Artifacts;
using Levante.AuditMesh.Application.Queries;
using Levante.AuditMesh.Domain.Findings;
using Levante.AuditMesh.Persistence.Postgres;
using Levante.AuditMesh.Tests.Integration.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Levante.AuditMesh.Tests.Integration.Api;

public sealed class ExchangeTests(PostgresFixture postgres)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Should_Show_The_Question_And_The_Answer_Only_To_An_Administrator_When_They_Are_Kept()
    {
        await using var host = await AuditHost.CreateAsync(postgres, Ct, ("Retention:ExchangeDays", "7"));
        var run = await host.RunAsync(Ct);
        using var admin = host.Client("admin");
        var calls = await ListAsync(admin, run);
        Assert.NotEmpty(calls);
        Assert.All(calls, static item => Assert.True(item.Kept));
        var address = $"{AuditHost.Runs}/{run}/executions/{calls[0].Id}/exchange";

        var exchange = await admin.GetFromJsonAsync<ExchangeView>(address, AuditMeshJson.Options, Ct);

        Assert.Contains("orders-", exchange!.Evidence, StringComparison.Ordinal);
        Assert.NotEmpty(exchange.Instructions);
        Assert.NotNull(exchange.Answer);
        Assert.InRange(exchange.ExpiresAt, DateTimeOffset.UtcNow.AddDays(6), DateTimeOffset.UtcNow.AddDays(7));
        foreach (var (name, expected) in new[] { ("operator", HttpStatusCode.Forbidden), ("viewer", HttpStatusCode.Forbidden), ("api-only", HttpStatusCode.NotFound), ("stranger", HttpStatusCode.NotFound) })
        {
            using var client = host.Client(name);
            Assert.Equal((name, expected), (name, await StatusAsync(client, address)));
        }

        // The address of the file is not a second way to it, not even for an administrator.
        await using var scope = host.Services.CreateAsyncScope();
        var database = scope.ServiceProvider.GetRequiredService<AuditMeshDbContext>();
        var file = (await database.Executions.SingleAsync(row => row.Id == calls[0].Id, Ct)).Exchange;
        Assert.Equal(HttpStatusCode.NotFound, await StatusAsync(admin, $"/api/v1/workspaces/shop/artifacts/{file}"));

        // Another audit does not lead to it.
        Assert.Equal(HttpStatusCode.NotFound, await StatusAsync(admin, $"{AuditHost.Runs}/{Guid.NewGuid()}/executions/{calls[0].Id}/exchange"));

        await database.Artifacts.Where(static row => row.Sensitivity == Sensitivity.Exchange)
            .ExecuteUpdateAsync(static row => row.SetProperty(static item => item.ExpiresAt, DateTimeOffset.UtcNow.AddMinutes(-1)), Ct);
        // A fresh file is left alone for a day, so the clock of the cleaning is the one that moves.
        Assert.Equal(0, await scope.ServiceProvider.GetRequiredService<RetentionService>().RemoveExpiredAsync(Ct));
        await database.Artifacts.Where(static row => row.Sensitivity == Sensitivity.Exchange)
            .ExecuteUpdateAsync(static row => row.SetProperty(static item => item.RemovedAt, DateTimeOffset.UtcNow), Ct);
        Assert.Equal(HttpStatusCode.Gone, await StatusAsync(admin, address));
    }

    [Fact]
    public async Task Should_Keep_Nothing_When_Nobody_Has_Switched_It_On()
    {
        await using var host = await AuditHost.CreateAsync(postgres, Ct);
        var run = await host.RunAsync(Ct, "orders-api");
        using var admin = host.Client("admin");

        var calls = await ListAsync(admin, run);

        Assert.All(calls, static item => Assert.False(item.Kept));
        Assert.Equal(HttpStatusCode.NotFound, await StatusAsync(admin, $"{AuditHost.Runs}/{run}/executions/{calls[0].Id}/exchange"));
        await using var scope = host.Services.CreateAsyncScope();
        Assert.False(await scope.ServiceProvider.GetRequiredService<AuditMeshDbContext>().Artifacts.AnyAsync(static row => row.Sensitivity == Sensitivity.Exchange, Ct));
    }

    private static async Task<IReadOnlyList<ExecutionView>> ListAsync(HttpClient client, string run) =>
        (await client.GetFromJsonAsync<Page<ExecutionView>>($"{AuditHost.Runs}/{run}/executions", AuditMeshJson.Options, Ct))!.Items;

    private static async Task<HttpStatusCode> StatusAsync(HttpClient client, string address)
    {
        using var response = await client.GetAsync(address, Ct);
        return response.StatusCode;
    }
}
