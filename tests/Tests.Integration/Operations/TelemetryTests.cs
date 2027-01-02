using System.Collections.Concurrent;
using System.Diagnostics;
using System.Diagnostics.Metrics;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Levante.AuditMesh.Application;
using Levante.AuditMesh.Application.Context;
using Levante.AuditMesh.Application.Queries;
using Levante.AuditMesh.Application.Settings;
using Levante.AuditMesh.Domain;
using Levante.AuditMesh.Host.Background;
using Levante.AuditMesh.Infrastructure.Context;
using Levante.AuditMesh.Persistence.Postgres;
using Levante.AuditMesh.Tests.Fixtures;
using Levante.AuditMesh.Tests.Integration.Api;
using Levante.AuditMesh.Tests.Integration.Persistence;
using Microsoft.AspNetCore.Builder;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Npgsql;
using OpenTelemetry;
using OpenTelemetry.Trace;

namespace Levante.AuditMesh.Tests.Integration.Operations;

/// <summary>What a collector would get from the real Host during an audit with an external server.</summary>
public sealed class TelemetryTests(PostgresFixture postgres) : IAsyncLifetime
{
    private const string Counter = "src/Orders.Api/StockCounter.cs";

    private readonly TemporaryDirectory _secrets = new();
    private readonly SpanCollector _spans = new();
    private readonly LogCollector _logs = new();
    private readonly ConcurrentQueue<string> _measurements = [];
    private readonly ConcurrentQueue<string> _outgoing = [];
    private readonly MeterListener _meters = new();
    private WebApplication _server = null!;
    private AuditHost _host = null!;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        await File.WriteAllTextAsync(_secrets.Combine("schema-catalog"), "synthetic-outgoing\n", Ct);
        _server = SchemaServer.SchemaServer.Create(["--urls", "http://127.0.0.1:0", "--environment", "Production", "--Logging:LogLevel:Default", "None"]);
        _server.Use((context, next) =>
        {
            _outgoing.Enqueue(string.Join(' ', context.Request.Headers.Keys));
            return next(context);
        });
        await _server.StartAsync(Ct);
        var url = _server.Urls.Single() + "/mcp";
        ContextOptions options = new() { PrivateHosts = [new Uri(url).Authority], SecretsDirectory = _secrets.Path };
        ContextServerSettings catalog = new() { Id = "schema-catalog", Enabled = true, Url = url, CredentialsRef = SecretRef.Parse("secret:schema-catalog") };
        var tool = (await new McpContextGateway(options).DiscoverAsync(catalog, Ct)).Capabilities.Single(static item => item.IsTool);
        _outgoing.Clear();

        _host = await AuditHost.CreateAsync(
            postgres,
            services => services.AddSingleton<ILoggerProvider>(_logs).ConfigureOpenTelemetryTracerProvider(tracing => tracing.AddProcessor(_spans)),
            Ct,
            ("Context:PrivateHosts:0", new Uri(url).Authority), ("Context:SecretsDirectory", _secrets.Path), ("Logging:LogLevel:Default", "Trace"));
        await _host.ApplyAsync(
            settings => settings with
            {
                ContextServers = [catalog with { Capabilities = [new ContextCapabilitySettings { Tool = tool.Name, Digest = tool.Digest, Arguments = new Dictionary<string, string> { ["contract"] = "{contract}" } }] }],
            },
            Ct);
        _meters.InstrumentPublished = static (instrument, listener) => listener.EnableMeasurementEvents(instrument);
        _meters.SetMeasurementEventCallback<double>((instrument, value, tags, _) => Record(instrument, value, tags));
        _meters.SetMeasurementEventCallback<long>((instrument, value, tags, _) => Record(instrument, value, tags));
        _meters.SetMeasurementEventCallback<int>((instrument, value, tags, _) => Record(instrument, value, tags));
        _meters.Start();
    }

    public async ValueTask DisposeAsync()
    {
        _meters.Dispose();
        await _host.DisposeAsync();
        await _server.DisposeAsync();
        _secrets.Dispose();
    }

    [Fact]
    public async Task Should_Be_One_Trace_When_An_Audit_Runs()
    {
        var id = await _host.RunAsync(Ct);

        using var client = _host.Client("viewer");
        var trace = (await client.GetFromJsonAsync<JsonElement>($"{AuditHost.Runs}/{id}", Ct)).GetProperty("run").GetProperty("traceId").GetString();
        var all = _spans.Ended.Where(item => item.TraceId.ToHexString() == trace).ToList();
        var ours = all.Where(static item => item.Source.Name == AuditTelemetry.Name).ToList();
        Assert.Equal(
            ["audit.acquire", "audit.analyze", "audit.plan", "audit.reconcile", "audit.report", "audit.run", "audit.verify", "context.ask", "invoke_agent fake", "source.acquire"],
            ours.Select(static item => item.DisplayName).Distinct().Order());

        // Every stage hangs on the audit, and every call on its stage.
        var root = Assert.Single(ours, static item => item.DisplayName == "audit.run");
        Assert.Equal(default, root.ParentSpanId);
        Assert.Equal("Server", Assert.Single(_spans.Ended, item => item.SpanId == Assert.Single(root.Links).Context.SpanId).Kind.ToString());
        var byId = ours.ToDictionary(static item => item.SpanId);
        Assert.All(ours.Where(static item => item.Kind == ActivityKind.Consumer), item => Assert.Equal((root.SpanId, id), (item.ParentSpanId, item.GetTagItem("auditmesh.run.id")!.ToString())));
        Assert.All(ours.Where(static item => item.DisplayName.StartsWith("invoke_agent", StringComparison.Ordinal)), item =>
        {
            Assert.Contains(byId[item.ParentSpanId].DisplayName, (string[])["audit.analyze", "audit.verify"]);
            Assert.Equal(("fake", "completed"), (item.GetTagItem("gen_ai.provider.name"), item.GetTagItem("auditmesh.outcome")));
        });
        Assert.All(ours.Where(static item => item.DisplayName == "context.ask"), item => Assert.Equal(
            ("schema-catalog", "get_schema", "received"),
            (item.GetTagItem("auditmesh.context.server"), item.GetTagItem("auditmesh.context.capability"), item.GetTagItem("auditmesh.outcome"))));

        // Looking for work every second is not worth a trace.
        Assert.DoesNotContain(_spans.Ended, static item => item is { Kind: ActivityKind.Client, ParentSpanId: var parent } && parent == default);
        Assert.NotEmpty(_outgoing);
        Assert.All(_outgoing, static headers => Assert.DoesNotContain("traceparent", headers, StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task Should_Leave_No_Canary_Anywhere_When_Secrets_Are_All_Around()
    {
        var file = Path.Combine(_host.Repository("orders-api"), Counter);
        await File.WriteAllTextAsync(file, "// Password = \"synthetic-canary-7\"\n" + await File.ReadAllTextAsync(file, Ct), Ct);
        await SyntheticRepository.GitAsync(_host.Repository("orders-api"), Ct, "commit", "--quiet", "--no-gpg-sign", "-am", "canary");

        await _host.RunAsync(Ct);
        using (var client = _host.Client("operator"))
        {
            using var search = await client.GetAsync($"{AuditHost.Findings}?text=typed-by-a-person", Ct);
            using var refused = await client.GetAsync($"{AuditHost.Runs}/{Guid.NewGuid()}", Ct);
        }

        await _host.Services.GetRequiredService<SystemWatch>().MeasureAsync(Ct);
        _meters.RecordObservableInstruments();

        // The code itself and what others say about it stay out of the telemetry, too.
        var line = (await File.ReadAllLinesAsync(file, Ct)).Where(static text => text.Contains(';', StringComparison.Ordinal)).MaxBy(static text => text.Length)!.Trim();
        string[] secrets = ["canary-7", "synthetic-outgoing", "synthetic-operator"];
        var telemetry = string.Join('\n', _spans.Ended.Select(Describe).Concat(_logs.Lines).Concat(_measurements));
        Assert.Contains("invoke_agent fake", telemetry);
        Assert.Contains("auditmesh.task.duration", telemetry);
        Assert.Contains("auditmesh.alerts", telemetry);
        Assert.NotEmpty(_logs.Lines);
        Assert.All([.. secrets, line, SchemaServer.SchemaServer.Injection, "typed-by-a-person"], text => Assert.False(telemetry.Contains(text, StringComparison.Ordinal), Around(telemetry, text)));

        var stored = await DumpAsync();
        Assert.Contains("StockCounter", stored);
        Assert.All(secrets, text => Assert.False(stored.Contains(text, StringComparison.Ordinal), Around(stored, text)));
    }

    [Fact]
    public async Task Should_Raise_And_End_An_Alert_When_A_Provider_Is_Paused_For_A_While()
    {
        var watch = _host.Services.GetRequiredService<SystemWatch>();
        await SetAsync("INSERT INTO auditmesh.provider_states (provider, reason, failures, changed_at) VALUES ('codex', 'Quota', 1, now())");
        await watch.MeasureAsync(Ct);
        Assert.Contains("Alert AgentPaused began", string.Join('\n', _logs.Lines));
        using var client = _host.Client("admin");
        Assert.Equal("agentPaused", Assert.Single((await client.GetFromJsonAsync<JsonElement>("/api/v1/system/state", Ct)).GetProperty("alerts").EnumerateArray()).GetString());

        await SetAsync("DELETE FROM auditmesh.provider_states");
        await watch.MeasureAsync(Ct);
        Assert.Contains("Alert AgentPaused ended", string.Join('\n', _logs.Lines));

        // What ended in the night is still seen in the morning, and every new look does not begin it again.
        await SetAsync("INSERT INTO auditmesh.provider_states (provider, reason, failures, changed_at) VALUES ('codex', 'Quota', 1, now())");
        await watch.MeasureAsync(Ct);
        await watch.MeasureAsync(Ct);
        var history = (await client.GetFromJsonAsync<JsonElement>("/api/v1/system/state", Ct)).GetProperty("history").EnumerateArray().ToList();
        Assert.Equal(["agentPaused", "agentPaused"], history.Select(static item => item.GetProperty("alert").GetString()));
        Assert.Equal([JsonValueKind.Null, JsonValueKind.String], history.Select(static item => item.GetProperty("endedAt").ValueKind));

        async Task SetAsync(string sql)
        {
            await using var scope = _host.Services.CreateAsyncScope();
            await scope.ServiceProvider.GetRequiredService<AuditMeshDbContext>().Database.ExecuteSqlRawAsync(sql, Ct);
        }
    }

    private void Record<T>(Instrument instrument, T value, ReadOnlySpan<KeyValuePair<string, object?>> tags)
    {
        List<string> parts = [$"{instrument.Name} {value}"];
        foreach (var (key, item) in tags)
        {
            parts.Add($"{key}={item}");
        }

        _measurements.Enqueue(string.Join(' ', parts));
    }

    private static string Describe(Activity item) => string.Join(' ',
    [
        item.DisplayName, item.StatusDescription, item.TraceStateString,
        .. item.TagObjects.Select(static tag => $"{tag.Key}={tag.Value}"), .. item.Baggage.Select(static tag => $"{tag.Key}={tag.Value}"),
        .. item.Events.SelectMany(static happened => happened.Tags.Select(static tag => $"{tag.Key}={tag.Value}").Prepend(happened.Name)),
    ]);

    private static string Around(string text, string found)
    {
        var index = text.IndexOf(found, StringComparison.Ordinal);
        return index < 0 ? string.Empty : text[Math.Max(0, index - 200)..Math.Min(text.Length, index + 100)];
    }

    /// <summary>Every row of every table and every file.</summary>
    private async Task<string> DumpAsync()
    {
        await using var scope = _host.Services.CreateAsyncScope();
        await using var source = NpgsqlDataSource.Create(scope.ServiceProvider.GetRequiredService<AuditMeshDbContext>().Database.GetConnectionString()!);
        StringBuilder text = new();
        List<string> tables = [];
        await ReadAsync("SELECT quote_ident(schemaname) || '.' || quote_ident(tablename) FROM pg_tables WHERE schemaname IN ('auditmesh', 'quartz')", tables.Add);
        Assert.True(tables.Count > 20);
        foreach (var table in tables)
        {
            await ReadAsync($"SELECT to_jsonb(t)::text FROM {table} t", line => text.AppendLine(line));
        }

        foreach (var file in Directory.EnumerateFiles(_host.Artifacts, "*", SearchOption.AllDirectories))
        {
            text.AppendLine(await File.ReadAllTextAsync(file, Ct));
        }

        return text.ToString();

        async Task ReadAsync(string sql, Action<string> read)
        {
            await using var command = source.CreateCommand(sql);
            await using var reader = await command.ExecuteReaderAsync(Ct);
            while (await reader.ReadAsync(Ct))
            {
                read(reader.GetString(0));
            }
        }
    }

    private sealed class SpanCollector : BaseProcessor<Activity>
    {
        public ConcurrentQueue<Activity> Ended { get; } = [];

        public override void OnEnd(Activity data)
        {
            if (data.Recorded)
            {
                Ended.Enqueue(data);
            }
        }
    }

    private sealed class LogCollector : ILoggerProvider, ILogger, ISupportExternalScope
    {
        private IExternalScopeProvider? _scopes;

        public ConcurrentQueue<string> Lines { get; } = [];

        public ILogger CreateLogger(string categoryName) => this;

        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => _scopes?.Push(state);

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            StringBuilder text = new(formatter(state, exception) + exception);
            _scopes?.ForEachScope(static (scope, line) => line.Append(' ').Append(scope), text);
            Lines.Enqueue(text.ToString());
        }

        public void SetScopeProvider(IExternalScopeProvider scopeProvider) => _scopes = scopeProvider;

        public void Dispose()
        {
        }
    }
}
