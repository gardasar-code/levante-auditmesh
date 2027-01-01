using Levante.AuditMesh.Application.Access;
using Levante.AuditMesh.Application.Agents;
using Levante.AuditMesh.Application.Graph;
using Levante.AuditMesh.Application.Queries;
using Levante.AuditMesh.Application.Settings;
using Levante.AuditMesh.Domain.Access;
using Levante.AuditMesh.Domain.Agents;
using Levante.AuditMesh.Tests.Integration.Persistence;
using Microsoft.Extensions.DependencyInjection;
using NSubstitute;

namespace Levante.AuditMesh.Tests.Integration.Agents;

public sealed class ProviderListTests(PostgresFixture postgres)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    /// <summary>Each provider answers only once the other one is asked too. Asked in turn, the first would run into its timeout.</summary>
    [Fact]
    public async Task Should_Ask_All_Providers_At_Once()
    {
        TaskCompletionSource first = new(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource second = new(TaskCreationOptions.RunContinuationsAsynchronously);
        await using var pipeline = await AuditPipeline.CreateAsync(
            postgres, Ct, configure: services => services
                .AddScoped<GraphReader>()
                .AddSingleton(Substitute.For<IScheduleRules>())
                .AddSingleton<IAgentProvider>(new WaitingProvider("first", first, second))
                .AddSingleton<IAgentProvider>(new WaitingProvider("second", second, first)));

        var access = new AccessContext { Actor = "tester", Role = Role.Viewer, Channel = AccessChannel.Rest, Grants = [new WorkspaceGrant { Workspace = TestData.Shop }] };
        var found = await pipeline.DoAsync<IServiceProvider, IReadOnlyList<ProviderView>>(
            (services, ct) => ActivatorUtilities.CreateInstance<AuditQueries>(services).ListProvidersAsync(access, ct), Ct);

        Assert.True(Assert.Single(found, static item => item.Id == "first").Available);
        Assert.True(Assert.Single(found, static item => item.Id == "second").Available);
    }

    private sealed class WaitingProvider(string id, TaskCompletionSource asked, TaskCompletionSource other) : IAgentProvider
    {
        public string Id => id;

        public async Task<AgentCapabilities> ProbeAsync(CancellationToken ct)
        {
            asked.TrySetResult();
            await other.Task.WaitAsync(ct);
            return new AgentCapabilities(null);
        }

        public IAsyncEnumerable<AgentEvent> ExecuteAsync(AgentRequest request, CancellationToken ct) => throw new NotSupportedException();
    }
}
