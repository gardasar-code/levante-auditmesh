using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Http.Resilience;
using Microsoft.Extensions.Logging;
using OpenTelemetry;
using OpenTelemetry.Metrics;
using OpenTelemetry.Trace;

namespace Levante.AuditMesh.ServiceDefaults;

/// <summary>Telemetry, health, service discovery and outgoing HTTP, the same in every .NET process of AuditMesh.</summary>
public static class ServiceDefaultsExtensions
{
    /// <summary>Health checks with this tag decide whether the process may receive work.</summary>
    public const string ReadyTag = "ready";

    private const string LivePath = "/health/live";
    private const string ReadyPath = "/health/ready";

    /// <param name="builder">The application.</param>
    /// <param name="activitySources">Trace sources of the application and its libraries.</param>
    public static TBuilder AddServiceDefaults<TBuilder>(this TBuilder builder, params string[] activitySources)
        where TBuilder : IHostApplicationBuilder
    {
        // Settings of an installation that do not fit into variables: access, recipes. The file wins over the variables.
        if (builder.Configuration["Configuration:File"] is { Length: > 0 } file)
        {
            builder.Configuration.AddJsonFile(file, optional: false, reloadOnChange: true);
        }

        builder.Services.AddHealthChecks();
        builder.Services.AddServiceDiscovery();
        builder.Services.ConfigureHttpClientDefaults(static http =>
        {
            // A repeated POST can start a second audit: only safe methods are retried.
            http.AddStandardResilienceHandler(static options => options.Retry.DisableForUnsafeHttpMethods());
            http.AddServiceDiscovery();
        });

        builder.Logging.AddOpenTelemetry(static logging =>
        {
            logging.IncludeFormattedMessage = true;
            logging.IncludeScopes = true;
        });

        var telemetry = builder.Services.AddOpenTelemetry()
            .WithMetrics(metrics => metrics
                .AddMeter(activitySources)
                .AddAspNetCoreInstrumentation()
                .AddHttpClientInstrumentation()
                .AddRuntimeInstrumentation())
            .WithTracing(tracing => tracing
                .SetSampler(new ParentBasedSampler(new WorkSampler(builder.Configuration.GetValue("OTEL_TRACES_SAMPLER_ARG", 1.0))))
                .AddSource(activitySources)
                // Probes come every few seconds and would hide everything else.
                .AddAspNetCoreInstrumentation(static options =>
                    options.Filter = static context => !context.Request.Path.StartsWithSegments("/health"))
                .AddHttpClientInstrumentation());

        // Without an address the exporter would retry a collector that does not exist.
        if (!string.IsNullOrWhiteSpace(builder.Configuration["OTEL_EXPORTER_OTLP_ENDPOINT"]))
        {
            telemetry.UseOtlpExporter();
        }

        return builder;
    }

    /// <summary>Liveness: the process answers. Readiness: its dependencies answer. Both return only the overall status.</summary>
    public static void MapHealthEndpoints(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapHealthChecks(LivePath, new HealthCheckOptions { Predicate = static _ => false })
            .AllowAnonymous();
        endpoints.MapHealthChecks(
            ReadyPath, new HealthCheckOptions { Predicate = static check => check.Tags.Contains(ReadyTag) })
            .AllowAnonymous();
    }
}
