using Aspire.Hosting;
using Aspire.Hosting.ApplicationModel;
using Aspire.Hosting.Testing;
using Levante.AuditMesh.AppHost;
using Levante.AuditMesh.Tests.Aspire;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

[assembly: AssemblyFixture(typeof(TopologyFixture))]

namespace Levante.AuditMesh.Tests.Aspire;

/// <summary>The whole development topology, started once. Its telemetry goes to <see cref="Traces"/>.</summary>
public sealed class TopologyFixture : IAsyncLifetime
{
    private static readonly TimeSpan StartTimeout = TimeSpan.FromMinutes(3);

    private DistributedApplication? _app;
    private TraceReceiver? _traces;

    internal DistributedApplication App => _app!;

    internal TraceReceiver Traces => _traces!;

    internal async Task<string> GetAccessTokenAsync(CancellationToken ct) =>
        await App.Services.GetRequiredService<DistributedApplicationModel>().Resources.OfType<ParameterResource>()
            .Single(static resource => resource.Name == ResourceNames.AccessToken).GetValueAsync(ct)
        ?? throw new InvalidOperationException("The access token is not generated.");

    public async ValueTask InitializeAsync()
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        timeout.CancelAfter(StartTimeout);
        _traces = await TraceReceiver.StartAsync(timeout.Token);

        var builder = await DistributedApplicationTestingBuilder.CreateAsync(typeof(ResourceNames), timeout.Token);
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

        _app = await builder.BuildAsync(timeout.Token);
        await _app.StartAsync(timeout.Token);
        await Task.WhenAll(
            _app.ResourceNotifications.WaitForResourceHealthyAsync(
                ResourceNames.Host, WaitBehavior.StopOnResourceUnavailable, timeout.Token),
            _app.ResourceNotifications.WaitForResourceHealthyAsync(
                ResourceNames.Portal, WaitBehavior.StopOnResourceUnavailable, timeout.Token));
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
}
