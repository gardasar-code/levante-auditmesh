using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Aspire.Hosting;
using Aspire.Hosting.ApplicationModel;
using Aspire.Hosting.Testing;
using Levante.AuditMesh.AppHost;
using Levante.AuditMesh.Tests.Aspire;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

[assembly: AssemblyFixture(typeof(TopologyFixture))]
// The tests share one topology, and one of them stops its database.
[assembly: Xunit.v3.Parallelization(Mode = Xunit.Sdk.ParallelMode.None)]

namespace Levante.AuditMesh.Tests.Aspire;

/// <summary>The whole development topology, started once. Its telemetry goes to <see cref="Traces"/>.</summary>
public sealed class TopologyFixture : IAsyncLifetime
{
    private static readonly TimeSpan StartTimeout = TimeSpan.FromMinutes(3);

    private DistributedApplication? _app;
    private TraceReceiver? _traces;

    internal DistributedApplication App => _app!;

    internal TraceReceiver Traces => _traces!;

    internal const string Workspace = "/api/v1/workspaces/demo";

    internal static string PortalDirectory { get; } = FindPortal();

    internal async Task<string> GetTokenAsync(string name, CancellationToken ct) =>
        await App.Services.GetRequiredService<DistributedApplicationModel>().Resources.OfType<ParameterResource>()
            .Single(resource => resource.Name == name).GetValueAsync(ct)
        ?? throw new InvalidOperationException("The access token is not generated.");

    internal async Task<HttpClient> CreateApiClientAsync(string token, CancellationToken ct)
    {
        var client = App.CreateHttpClient(ResourceNames.Host, "http");
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", await GetTokenAsync(token, ct));
        return client;
    }

    internal async Task PauseScheduleAsync(bool paused, CancellationToken ct)
    {
        using var client = await CreateApiClientAsync(ResourceNames.AccessToken, ct);
        var workspace = await client.GetFromJsonAsync<JsonElement>(Workspace, ct);
        var schedule = workspace.GetProperty("schedules")[0];
        using var request = new HttpRequestMessage(HttpMethod.Post, $"{Workspace}/schedules/{schedule.GetProperty("id").GetString()}/pause")
        {
            Content = JsonContent.Create(new { paused, expectedVersion = schedule.GetProperty("version").GetInt32() }),
            Headers = { { "Idempotency-Key", Guid.NewGuid().ToString() } },
        };
        using var response = await client.SendAsync(request, ct);
        response.EnsureSuccessStatusCode();
    }

    internal async Task ExecuteAsync(string resource, string command, CancellationToken ct)
    {
        var result = await App.ResourceCommands.ExecuteCommandAsync(resource, command, ct);
        Assert.True(result.Success, result.Message);
    }

    public async ValueTask InitializeAsync()
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        timeout.CancelAfter(StartTimeout);
        _traces = await TraceReceiver.StartAsync(timeout.Token);

        var builder = await DistributedApplicationTestingBuilder.CreateAsync(typeof(ResourceNames), ["--Portal:Script=serve", "--Demo:Cron=0/10 * * * * ?"], timeout.Token);
        builder.Services.AddLogging(static logging => logging
            .SetMinimumLevel(LogLevel.Warning)
            // While PostgreSQL starts, its health check logs an exception every second.
            .AddFilter("Microsoft.Extensions.Diagnostics.HealthChecks", LogLevel.None));
        foreach (var resource in builder.Resources.OfType<IResourceWithEnvironment>()
            .Where(static resource => resource.Name is ResourceNames.Host or ResourceNames.Portal))
        {
            builder.CreateResourceBuilder(resource)
                .WithEnvironment("OTEL_EXPORTER_OTLP_ENDPOINT", _traces.Address)
                .WithEnvironment("OTEL_EXPORTER_OTLP_PROTOCOL", "http/protobuf")
                .WithEnvironment("OTEL_SERVICE_NAME", resource.Name)
                .WithEnvironment("OTEL_BSP_SCHEDULE_DELAY", "200");
        }

        // A killed Host leaves its tasks behind for this long.
        builder.CreateResourceBuilder(builder.Resources.OfType<IResourceWithEnvironment>().Single(static resource => resource.Name == ResourceNames.Host))
            .WithEnvironment("Queue__Lease", "00:00:05");

        _app = await builder.BuildAsync(timeout.Token);
        await _app.StartAsync(timeout.Token);
        await Task.WhenAll(
            _app.ResourceNotifications.WaitForResourceHealthyAsync(
                ResourceNames.Host, WaitBehavior.StopOnResourceUnavailable, timeout.Token),
            _app.ResourceNotifications.WaitForResourceHealthyAsync(
                ResourceNames.Portal, WaitBehavior.StopOnResourceUnavailable, timeout.Token));
        // It is due every ten seconds. Only its own test wants that.
        await PauseScheduleAsync(true, timeout.Token);
    }

    public async ValueTask DisposeAsync()
    {
        if (_app is not null)
        {
            await _app.DisposeAsync();
        }

        if (_traces is not null)
        {
            await _traces.DisposeAsync();
        }
    }

    private static string FindPortal()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "Levante.AuditMesh.slnx")))
        {
            directory = directory.Parent;
        }

        return Path.Combine(directory?.FullName ?? throw new InvalidOperationException("The repository is not found."), "src", "AuditMesh.Portal");
    }
}
