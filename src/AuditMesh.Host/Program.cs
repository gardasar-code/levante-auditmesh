using System.Text.Json.Serialization;
using Levante.AuditMesh.Application;
using Levante.AuditMesh.Host;
using Levante.AuditMesh.Host.Mcp;
using Levante.AuditMesh.ServiceDefaults;
using ModelContextProtocol.AspNetCore;

var builder = WebApplication.CreateBuilder(args);

builder.AddServiceDefaults("Npgsql");
builder.Services.AddProblemDetails();
builder.Services.ConfigureHttpJsonOptions(static options =>
    options.SerializerOptions.Converters.Add(new JsonStringEnumConverter()));

builder.Services.AddNpgsqlDataSource(
    builder.Configuration.GetConnectionString(DatabaseHealthCheck.ConnectionName) ?? string.Empty);
builder.Services.AddHealthChecks()
    .AddCheck<DatabaseHealthCheck>("database", tags: [ServiceDefaultsExtensions.ReadyTag], timeout: TimeSpan.FromSeconds(5));

builder.Services.AddMcpServer()
    .WithHttpTransport(static options => options.SessionMode = HttpServerSessionMode.Stateless)
    .WithTools<ProductTools>();

var app = builder.Build();

app.UseExceptionHandler();
app.UseStatusCodePages();

app.MapHealthEndpoints();
app.MapGet("/api/v1/system", static () => ProductInfo.Current);
app.MapMcp("/mcp");

await app.RunAsync();
