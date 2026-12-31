using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Levante.AuditMesh.Sandbox;
using Levante.AuditMesh.ServiceDefaults;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.Extensions.Diagnostics.HealthChecks;

namespace Levante.AuditMesh.Executor;

/// <summary>The only process with access to the container engine (ADR-007, ADR-015).</summary>
internal static class ExecutorProgram
{
    public static async Task<int> Main(string[] args) => args switch
    {
        // Both run inside containers that the executor creates.
        ["gateway"] => await Gateway.RunAsync(),
        ["check"] => IsolationCheck.Run(),
        _ => await RunAsync(args),
    };

    private static async Task<int> RunAsync(string[] args)
    {
        var builder = WebApplication.CreateBuilder(args);
        builder.AddServiceDefaults();
        // An unknown key stops the start: it can be a mistyped limit.
        var options = builder.Configuration.GetSection(ExecutorOptions.Section).Get<ExecutorOptions>(static bind => bind.ErrorOnUnknownConfiguration = true) ?? new ExecutorOptions();
        var problems = options.Validate().ToList();
        if (problems.Count > 0)
        {
            problems.ForEach(static problem => Console.Error.WriteLine($"{ExecutorOptions.Section}: {problem}"));
            return 1;
        }

        builder.Services.AddSingleton(options);
        builder.Services.AddSingleton(TimeProvider.System);
        builder.Services.AddSingleton<DockerEngine>();
        builder.Services.AddSingleton<Workspace>();
        builder.Services.AddSingleton<JobRunner>();
        builder.Services.AddHostedService<Maintenance>();
        builder.Services.AddProblemDetails();
        builder.Services.AddHealthChecks().AddCheck<IsolationHealth>("isolation", tags: [ServiceDefaultsExtensions.ReadyTag]);
        builder.WebHost.ConfigureKestrel(server => server.ConfigureEndpointDefaults(static endpoint =>
        {
            if (endpoint.IPEndPoint is { } address && !IPAddress.IsLoopback(address.Address))
            {
                throw new InvalidOperationException($"The executor listens on the loopback interface only, not on {address}.");
            }
        }));

        await using var app = builder.Build();
        app.UseExceptionHandler();
        app.MapHealthEndpoints();
        var token = Convert.FromHexString(options.TokenSha256);
        var api = app.MapGroup("/v1").AddEndpointFilter(async (context, next) =>
        {
            var header = context.HttpContext.Request.Headers.Authorization.ToString();
            return header.StartsWith("Bearer ", StringComparison.Ordinal) && CryptographicOperations.FixedTimeEquals(SHA256.HashData(Encoding.UTF8.GetBytes(header["Bearer ".Length..])), token)
                ? await next(context)
                : Results.Unauthorized();
        });
        api.MapGet("/recipes/{name}", static async (string name, JobRunner runner, CancellationToken ct) =>
            await runner.FindRecipeAsync(name, ct) is { } state ? Results.Json(state, SandboxJson.Options) : Results.NotFound());
        api.MapPut("/recipes/{name}/jobs/{id:guid}", RunJobAsync);
        await app.RunAsync();
        return 0;
    }

    /// <summary>The job lives as long as this request: a caller who goes away cancels it.</summary>
    private static async Task RunJobAsync(string name, Guid id, HttpContext context, JobRunner runner, ExecutorOptions options, IHostApplicationLifetime lifetime)
    {
        // The headers of an archive need room too. The exact limit is counted while it is read.
        context.Features.Get<IHttpMaxRequestBodySizeFeature>()!.MaxRequestBodySize = (options.MaxInputMb * 1024L * 1024) + (InputArchive.MaxFiles * 2048L);
        using var stopped = CancellationTokenSource.CreateLinkedTokenSource(context.RequestAborted, lifetime.ApplicationStopping);
        try
        {
            await using var job = await runner.StartAsync(id, name, context.Request.Body, stopped.Token);
            context.Response.ContentType = "application/x-ndjson";
            await foreach (var item in job.ReadAsync(stopped.Token))
            {
                await JsonSerializer.SerializeAsync(context.Response.Body, item, SandboxJson.Options, stopped.Token);
                await context.Response.Body.WriteAsync("\n"u8.ToArray(), stopped.Token);
                await context.Response.Body.FlushAsync(stopped.Token);
            }
        }
        catch (JobRefusedException exception)
        {
            await Results.Problem(exception.Message, statusCode: exception.Refusal switch
            {
                Refusal.UnknownRecipe => StatusCodes.Status404NotFound,
                Refusal.InvalidInput => StatusCodes.Status400BadRequest,
                Refusal.Duplicate => StatusCodes.Status409Conflict,
                Refusal.Busy => StatusCodes.Status429TooManyRequests,
                _ => StatusCodes.Status503ServiceUnavailable,
            }).ExecuteAsync(context);
        }
        catch (OperationCanceledException) when (stopped.IsCancellationRequested)
        {
            // An answer that ends without its last event is an interrupted one.
            context.Abort();
        }
    }

    private sealed class Maintenance(JobRunner runner) : BackgroundService
    {
        protected override async Task ExecuteAsync(CancellationToken stoppingToken)
        {
            using var timer = new PeriodicTimer(TimeSpan.FromMinutes(1));
            do
            {
                await runner.MaintainAsync(stoppingToken);
            }
            while (await timer.WaitForNextTickAsync(stoppingToken));
        }
    }

    private sealed class IsolationHealth(JobRunner runner) : IHealthCheck
    {
        public Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken cancellationToken = default) =>
            Task.FromResult(runner.Problem is { } problem ? HealthCheckResult.Unhealthy(problem) : HealthCheckResult.Healthy());
    }
}
