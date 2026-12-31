using Levante.AuditMesh.Application;
using Levante.AuditMesh.Application.Access;
using Levante.AuditMesh.Application.Commands;
using Levante.AuditMesh.Host;
using Levante.AuditMesh.Host.Access;
using Levante.AuditMesh.Host.Mcp;
using Levante.AuditMesh.Persistence.Postgres;
using Levante.AuditMesh.ServiceDefaults;
using ModelContextProtocol.AspNetCore;

var builder = WebApplication.CreateBuilder(args);

builder.AddServiceDefaults("Npgsql");
builder.AddAccess();
builder.Services.AddProblemDetails();
builder.Services.AddExceptionHandler<ApplicationExceptionHandler>();
builder.Services.ConfigureHttpJsonOptions(static options => AuditMeshJson.Configure(options.SerializerOptions));

builder.Services.AddPostgresPersistence(
    builder.Configuration.GetConnectionString(DatabaseHealthCheck.ConnectionName) ?? string.Empty);
builder.Services.AddScoped<CommandExecutor>();
builder.Services.AddHealthChecks()
    .AddCheck<DatabaseHealthCheck>("database", tags: [ServiceDefaultsExtensions.ReadyTag], timeout: TimeSpan.FromSeconds(5));

builder.Services.AddMcpServer()
    .WithHttpTransport(static options => options.SessionMode = HttpServerSessionMode.Stateless)
    .WithTools<ProductTools>(AuditMeshJson.Options);

var app = builder.Build();

// A separate step of an installation (ADR-004): changes the schema and exits.
if (args is ["migrate"])
{
    await using var scope = app.Services.CreateAsyncScope();
    await scope.ServiceProvider.GetRequiredService<SchemaMigrator>().ApplyAsync(app.Lifetime.ApplicationStopping);
    return;
}

app.UseExceptionHandler();
app.UseStatusCodePages();
app.UseAuthentication();
app.UseAuthorization();

app.MapHealthEndpoints();
app.MapGet("/api/v1/system", static () => ProductInfo.Current).AllowAnonymous();
app.MapGet("/api/v1/me", static (AccessContext access) => Caller.From(access));
app.MapMcp("/mcp").RequireAuthorization();

await app.RunAsync();
