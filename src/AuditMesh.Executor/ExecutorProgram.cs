using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading.Channels;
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
        // They run inside containers that the executor creates.
        ["gateway"] => await Gateway.RunAsync(),
        ["check"] => IsolationCheck.Run(),
        [ModelQuestion.Command, var path] => await ModelQuestion.RunAsync(path),
        _ => await RunAsync(args),
    };

    private static async Task<int> RunAsync(string[] args)
    {
        var builder = WebApplication.CreateBuilder(args);
        builder.AddServiceDefaults(JobRunner.Telemetry);
        // An unknown key stops the start: it can be a mistyped limit.
        var options = builder.Configuration.GetSection(ExecutorOptions.Section).Get<ExecutorOptions>(static bind => bind.ErrorOnUnknownConfiguration = true) ?? new ExecutorOptions();
        if (options.Image.Length == 0 && builder.Configuration.GetValue<bool>("DOTNET_RUNNING_IN_CONTAINER"))
        {
            options = options with { Image = await FindOwnImageAsync(options) };
        }

        options = options.Complete();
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
        builder.Services.AddSingleton<RuntimeStore>();
        builder.Services.AddSingleton<PackageRegistry>();
        builder.Services.AddSingleton<RuntimeManager>();
        builder.Services.AddSingleton<Updates>().AddHostedService(static services => services.GetRequiredService<Updates>());
        builder.Services.AddHostedService<Maintenance>();
        builder.Services.AddProblemDetails();
        builder.Services.AddHealthChecks().AddCheck<IsolationHealth>("isolation", tags: [ServiceDefaultsExtensions.ReadyTag]).AddCheck<UpdateHealth>("updates", tags: [ServiceDefaultsExtensions.ReadyTag]);
        builder.WebHost.ConfigureKestrel(server => server.ConfigureEndpointDefaults(endpoint =>
        {
            if (!options.AllowNonLoopback && endpoint.IPEndPoint is { } address && !IPAddress.IsLoopback(address.Address))
            {
                throw new InvalidOperationException(
                    $"The executor listens on the loopback interface only, not on {address}. "
                    + $"Set {ExecutorOptions.Section}:{nameof(ExecutorOptions.AllowNonLoopback)} if only the Host can reach the port.");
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
        api.MapGet("/recipes/{name}", static async (string name, JobRunner runner, RuntimeManager runtimes, CancellationToken ct) =>
            await runner.FindRecipeAsync(name, ct) is { } state ? Results.Json(state with { Runtime = runtimes.Describe(name) }, SandboxJson.Options) : Results.NotFound());
        api.MapPost("/recipes/{name}/update", static (string name, UpdateRequest request, RuntimeManager runtimes, Updates updates) =>
            runtimes.Describe(name) is null ? Results.NotFound()
            : request.Version is not null && AgentProgram.ParseVersion(request.Version) is null ? Results.Problem("Not a version.", statusCode: StatusCodes.Status400BadRequest)
            : updates.TryAsk(name, request.Version) ? Results.Accepted()
            : Results.Problem("Another update is waiting.", statusCode: StatusCodes.Status409Conflict));
        api.MapPost("/recipes/{name}/rollback", static async (string name, RuntimeManager runtimes, CancellationToken ct) =>
            runtimes.Describe(name) is null ? Results.NotFound()
            : await runtimes.RollBackAsync(name, ct) ? Results.Json(runtimes.Describe(name), SandboxJson.Options)
            : Results.Problem("There is no version to go back to.", statusCode: StatusCodes.Status409Conflict));
        api.MapPut("/recipes/{name}/jobs/{id:guid}", RunJobAsync);
        await app.RunAsync();
        return 0;
    }

    /// <summary>The engine names a container after its identifier unless somebody chose another host name.</summary>
    private static async Task<string> FindOwnImageAsync(ExecutorOptions options)
    {
        using var docker = new DockerEngine(options);
        try
        {
            return (await docker.GetAsync($"containers/{Uri.EscapeDataString(Environment.MachineName)}/json", CancellationToken.None)).GetProperty("Image").GetString() ?? string.Empty;
        }
        catch (DockerException exception)
        {
            await Console.Error.WriteLineAsync($"{ExecutorOptions.Section}: The own image is not known. {exception.Message}");
            return string.Empty;
        }
    }

    /// <summary>The job lives as long as this request: a caller who goes away cancels it.</summary>
    private static async Task RunJobAsync(string name, Guid id, Guid? series, HttpContext context, JobRunner runner, ExecutorOptions options, IHostApplicationLifetime lifetime)
    {
        // The headers of an archive need room too. The exact limit is counted while it is read.
        context.Features.Get<IHttpMaxRequestBodySizeFeature>()!.MaxRequestBodySize = (options.MaxInputMb * 1024L * 1024) + (InputArchive.MaxFiles * 2048L);
        using var stopped = CancellationTokenSource.CreateLinkedTokenSource(context.RequestAborted, lifetime.ApplicationStopping);
        try
        {
            await using var job = await runner.StartAsync(id, name, series, context.Request.Body, stopped.Token);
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
            if (exception.Refusal == Refusal.Later)
            {
                context.Response.Headers.RetryAfter = "15";
            }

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

    /// <summary>Apart from the maintenance: a download takes minutes.</summary>
    private sealed class Updates(JobRunner runner, RuntimeManager runtimes) : BackgroundService
    {
        private readonly Channel<(string Recipe, string? Version)> _asked = Channel.CreateBounded<(string, string?)>(1);

        public bool TryAsk(string recipe, string? version) => _asked.Writer.TryWrite((recipe, version));

        protected override async Task ExecuteAsync(CancellationToken stoppingToken)
        {
            while (true)
            {
                if (runner.Problem is null)
                {
                    await runtimes.MaintainAsync(stoppingToken);
                    if (_asked.Reader.TryRead(out var item))
                    {
                        await runtimes.UpdateAsync(item.Recipe, item.Version, stoppingToken);
                    }
                }

                await Task.Delay(TimeSpan.FromSeconds(1), stoppingToken);
            }
        }
    }

    /// <summary>Only a warning: jobs run with the version from before.</summary>
    private sealed class UpdateHealth(RuntimeManager runtimes) : IHealthCheck
    {
        public Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken cancellationToken = default) =>
            Task.FromResult(runtimes.Failing is { Count: > 0 } names ? HealthCheckResult.Degraded($"The last update failed: {string.Join(", ", names)}.") : HealthCheckResult.Healthy());
    }

    private sealed class IsolationHealth(JobRunner runner) : IHealthCheck
    {
        public Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken cancellationToken = default) =>
            Task.FromResult(runner.Problem is { } problem ? HealthCheckResult.Unhealthy(problem) : HealthCheckResult.Healthy());
    }
}
