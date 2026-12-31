using System.Text.Json.Serialization;
using Levante.AuditMesh.Application;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddProblemDetails();
builder.Services.ConfigureHttpJsonOptions(static options =>
    options.SerializerOptions.Converters.Add(new JsonStringEnumConverter()));
builder.Services.AddHealthChecks();

var app = builder.Build();

app.UseExceptionHandler();
app.UseStatusCodePages();

// Liveness only says that the process answers. Readiness comes with the first dependency (#5).
app.MapHealthChecks("/health/live", new() { Predicate = static _ => false });
app.MapGet("/api/v1/system", static () => ProductInfo.Current);

await app.RunAsync();
