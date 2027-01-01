using System.Globalization;
using System.Text.Json.Serialization;
using Levante.AuditMesh.Application;
using Levante.AuditMesh.Application.Commands;
using Levante.AuditMesh.Application.Context;
using Levante.AuditMesh.Application.Settings;
using Levante.AuditMesh.Application.Workers;
using Levante.AuditMesh.Host;
using Levante.AuditMesh.Host.Access;
using Levante.AuditMesh.Host.Api;
using Levante.AuditMesh.Host.Background;
using Levante.AuditMesh.Host.Mcp;
using Levante.AuditMesh.Persistence.Postgres;
using Levante.AuditMesh.ServiceDefaults;

if (HostCommand.Problem(args) is { } problem)
{
    await Console.Error.WriteLineAsync(problem);
    Environment.ExitCode = 2;
    return;
}

// Runs next to a client that starts its servers as processes. It needs no database and no settings.
if (args is ["mcp-bridge", ..])
{
    Environment.ExitCode = await StdioBridge.RunAsync(args[1..]);
    return;
}

var role = HostRole.Read(args);
var builder = WebApplication.CreateBuilder(args);

builder.AddServiceDefaults("Npgsql", AuditTelemetry.Name);
builder.AddAccess();
builder.Services.AddProblemDetails();
builder.Services.AddExceptionHandler<ApplicationExceptionHandler>();
builder.Services.ConfigureHttpJsonOptions(static options =>
{
    AuditMeshJson.Configure(options.SerializerOptions);
    options.SerializerOptions.NumberHandling = JsonNumberHandling.Strict;
});

builder.Services.AddAuditOpenApi();

var connectionString = DatabaseConnection.Read(builder.Configuration);
builder.Services.AddPostgresPersistence(connectionString);
builder.Services.AddScoped<ApprovalGate>();
builder.Services.AddScoped<CommandExecutor>();
builder.Services.AddScoped<Approvals>();
builder.AddBackgroundWork(connectionString, role);
builder.Services.AddHealthChecks()
    .AddCheck<DatabaseHealthCheck>("database", tags: [ServiceDefaultsExtensions.ReadyTag], timeout: TimeSpan.FromSeconds(5))
    .AddCheck<SettingsLoader>("settings", tags: [ServiceDefaultsExtensions.ReadyTag]);
if (role.IsWorker)
{
    // The API can answer when the process takes no work. A worker has nothing else to do.
    builder.Services.AddHealthChecks().AddCheck<WorkerService>("worker", tags: [ServiceDefaultsExtensions.ReadyTag]);
}

builder.AddAuditMcp();
builder.Services.AddWebhooks();

var app = builder.Build();

if (args is ["validate", var file])
{
    var result = app.Services.GetRequiredService<ISettingsReader>().Read(await File.ReadAllTextAsync(file));
    foreach (var line in result.IsValid ? result.Workspaces.Select(static item => $"{item.Id}: valid, {item.Hash()}") : result.Problems.Select(static item => item.ToString()))
    {
        Console.WriteLine(line);
    }

    Environment.ExitCode = result.IsValid ? 0 : 1;
    return;
}

// Shows what an external MCP server offers. The operator copies the digest of what is approved into the settings.
if (args is ["discover", var settingsFile, var workspaceId, var serverId])
{
    var settings = app.Services.GetRequiredService<ISettingsReader>().Read(await File.ReadAllTextAsync(settingsFile));
    if (settings.Workspaces.FirstOrDefault(item => item.Id.Value == workspaceId)?.ContextServers.FirstOrDefault(item => item.Id == serverId) is not { } server)
    {
        Console.WriteLine(settings.IsValid ? "There is no such server in the settings." : "The settings are not valid. Check them with the command validate.");
        Environment.ExitCode = 1;
        return;
    }

    try
    {
        var offer = await app.Services.GetRequiredService<IContextGateway>().DiscoverAsync(server, app.Lifetime.ApplicationStopping);
        Console.WriteLine(Printable($"version: {offer.Version}"));
        foreach (var item in offer.Capabilities)
        {
            // Texts of the server could move the cursor and hide a part of the list.
            Console.WriteLine(Printable($"{(item.IsTool ? "tool" : "resource")}: {item.Name}{(item.ReadOnly ? string.Empty : " (not read-only, cannot be used)")}"));
            Console.WriteLine($"  digest: {item.Digest}");
            Console.WriteLine(Printable($"  {item.Description}"));
        }
    }
    catch (ContextException exception)
    {
        Console.WriteLine(exception.Message);
        Environment.ExitCode = 1;
    }

    return;

    static string Printable(string text) => string.Concat(text.Select(static symbol => char.IsControl(symbol) || char.GetUnicodeCategory(symbol) == UnicodeCategory.Format ? ' ' : symbol));
}

// A separate step of an installation (ADR-004): changes the schema and exits.
if (args is ["migrate"])
{
    await using var scope = app.Services.CreateAsyncScope();
    await scope.ServiceProvider.GetRequiredService<SchemaMigrator>().ApplyAsync(app.Lifetime.ApplicationStopping);
    await BackgroundExtensions.ProvisionSchedulerAsync(connectionString, app.Lifetime.ApplicationStopping);
    return;
}

// After the evidence files were moved or lost: from now on the directory of this process belongs to the installation.
if (args is ["adopt-storage"])
{
    await using var scope = app.Services.CreateAsyncScope();
    var mark = await app.Services.GetRequiredService<IStorageMark>().ReadOrCreateAsync(app.Lifetime.ApplicationStopping);
    await scope.ServiceProvider.GetRequiredService<IWorkerStore>().ReplaceStorageAsync(mark, app.Lifetime.ApplicationStopping);
    return;
}

if (role.IsWorker)
{
    app.MapHealthEndpoints();
    await app.RunAsync();
    return;
}

app.UseExceptionHandler();
app.UseStatusCodePages();
app.UseAuthentication();
app.UseAuthorization();
// After the authorization: the limit belongs to a caller.
app.UseRateLimiter();

app.MapHealthEndpoints();
app.MapOpenApi("/openapi/{documentName}.json").AllowAnonymous();
app.MapAuditApi();
app.MapWebhooks();
app.MapMcp(McpExtensions.Path).RequireAuthorization(McpAccessExtensions.McpPolicy).RequireRateLimiting(McpExtensions.Path);

await app.RunAsync();
