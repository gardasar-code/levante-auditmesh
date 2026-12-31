using System.Text.Json.Serialization;
using Levante.AuditMesh.Application;
using Levante.AuditMesh.Application.Commands;
using Levante.AuditMesh.Application.Settings;
using Levante.AuditMesh.Host;
using Levante.AuditMesh.Host.Access;
using Levante.AuditMesh.Host.Api;
using Levante.AuditMesh.Host.Background;
using Levante.AuditMesh.Host.Mcp;
using Levante.AuditMesh.Persistence.Postgres;
using Levante.AuditMesh.ServiceDefaults;
using ModelContextProtocol.AspNetCore;

var builder = WebApplication.CreateBuilder(args);

builder.AddServiceDefaults("Npgsql");
builder.AddAccess();
builder.Services.AddProblemDetails();
builder.Services.AddExceptionHandler<ApplicationExceptionHandler>();
builder.Services.ConfigureHttpJsonOptions(static options =>
{
    AuditMeshJson.Configure(options.SerializerOptions);
    options.SerializerOptions.NumberHandling = JsonNumberHandling.Strict;
});

builder.Services.AddAuditOpenApi();

var connectionString = builder.Configuration.GetConnectionString(DatabaseHealthCheck.ConnectionName) ?? string.Empty;
builder.Services.AddPostgresPersistence(connectionString);
builder.Services.AddScoped<CommandExecutor>();
builder.AddBackgroundWork(connectionString);
builder.Services.AddHealthChecks()
    .AddCheck<DatabaseHealthCheck>("database", tags: [ServiceDefaultsExtensions.ReadyTag], timeout: TimeSpan.FromSeconds(5))
    .AddCheck<SettingsLoader>("settings", tags: [ServiceDefaultsExtensions.ReadyTag]);

builder.Services.AddMcpServer()
    .WithHttpTransport(static options => options.SessionMode = HttpServerSessionMode.Stateless)
    .WithTools<ProductTools>(AuditMeshJson.Options);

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

// A separate step of an installation (ADR-004): changes the schema and exits.
if (args is ["migrate"])
{
    await using var scope = app.Services.CreateAsyncScope();
    await scope.ServiceProvider.GetRequiredService<SchemaMigrator>().ApplyAsync(app.Lifetime.ApplicationStopping);
    await BackgroundExtensions.ProvisionSchedulerAsync(connectionString, app.Lifetime.ApplicationStopping);
    return;
}

app.UseExceptionHandler();
app.UseStatusCodePages();
app.UseAuthentication();
app.UseAuthorization();

app.MapHealthEndpoints();
app.MapOpenApi("/openapi/{documentName}.json").AllowAnonymous();
app.MapAuditApi();
app.MapMcp("/mcp").RequireAuthorization();

await app.RunAsync();
