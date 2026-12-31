using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Levante.AuditMesh.Application;
using Levante.AuditMesh.Application.Runs;
using Levante.AuditMesh.Application.Settings;
using Levante.AuditMesh.Domain;
using Levante.AuditMesh.Domain.Access;
using Levante.AuditMesh.Domain.Graph;
using Levante.AuditMesh.Host.Background;
using Levante.AuditMesh.Tests.Fixtures;
using Levante.AuditMesh.Tests.Integration.Persistence;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using ModelContextProtocol.Client;

namespace Levante.AuditMesh.Tests.Integration.Api;

/// <summary>The whole Host with a database and the synthetic repositories. The test itself works through the queue.</summary>
internal sealed class AuditHost : IAsyncDisposable
{
    public const string Runs = "/api/v1/workspaces/shop/runs";
    public const string Findings = "/api/v1/workspaces/shop/findings";

    private readonly TemporaryDirectory _temporary = new();
    private readonly Dictionary<string, IReadOnlyDictionary<string, string>> _commits = [];
    private WebApplicationFactory<Program> _factory = null!;

    public IServiceProvider Services => _factory.Services;

    public static Task<AuditHost> CreateAsync(PostgresFixture postgres, CancellationToken ct, params (string Key, string Value)[] settings) =>
        CreateAsync(postgres, static _ => { }, ct, settings);

    public static async Task<AuditHost> CreateAsync(
        PostgresFixture postgres, Action<IServiceCollection> services, CancellationToken ct, params (string Key, string Value)[] settings)
    {
        var host = new AuditHost();
        foreach (var name in (string[])["orders-api", "orders-web", "orders-worker"])
        {
            var commits = host._commits[name] = await SyntheticRepository.CreateAsync(name, host.Repository(name), ct);
            await SyntheticRepository.GitAsync(host.Repository(name), ct, "reset", "--quiet", "--hard", commits[name == "orders-api" ? "guest-orders" : "baseline"]);
        }

        var connection = await postgres.CreateMigratedAsync(ct);
        await BackgroundExtensions.ProvisionSchedulerAsync(connection, ct);
        host._factory = new WebApplicationFactory<Program>().WithWebHostBuilder(web =>
        {
            web.UseEnvironment("Production")
                .ConfigureTestServices(services)
                .UseSetting("ConnectionStrings:auditmesh", connection)
                .UseSetting("Queue:Workers", "0")
                .UseSetting("Sources:LocalRoots:0", host._temporary.Path)
                .UseSetting("Sources:CacheDirectory", host._temporary.Combine("cache"))
                .UseSetting("Artifacts:Directory", host._temporary.Combine("artifacts"));
            foreach (var (key, value) in settings)
            {
                web.UseSetting(key, value);
            }

            var index = 0;
            AddToken("viewer", Role.Viewer);
            AddToken("reviewer", Role.Reviewer);
            AddToken("operator", Role.Operator);
            AddToken("api-only", Role.Operator, "orders-api");
            AddToken("stranger", Role.Admin, workspace: "other");
            AddToken("admin", Role.Admin);

            void AddToken(string name, Role role, string? repository = null, string workspace = "shop")
            {
                var section = $"Access:Tokens:{index++}:";
                web.UseSetting(section + "Name", name)
                    .UseSetting(section + "Sha256", Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes("synthetic-" + name))))
                    .UseSetting(section + "Role", role.ToString())
                    .UseSetting(section + "Workspaces:0:Id", workspace);
                if (repository is not null)
                {
                    web.UseSetting(section + "Workspaces:0:Repositories:0", repository);
                }
            }
        });
        await host.ApplyAsync(static settings => settings, ct);
        return host;
    }

    /// <summary>What the Host does with a settings file at its start.</summary>
    public async Task ApplyAsync(Func<WorkspaceSettings, WorkspaceSettings> change, CancellationToken ct)
    {
        await using var scope = Services.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<ISettingsStore>().ApplyAsync(change(Settings()), ct);
    }

    public string Artifacts => _temporary.Combine("artifacts");

    public string Repository(string name) => _temporary.Combine("sources", name);

    /// <summary>Id of a commit of the fixture by its name.</summary>
    public string Commit(string repository, string name) => _commits[repository][name];

    /// <summary>Lets a branch or a change of the source point to a commit.</summary>
    public Task PointAsync(string repository, string reference, string commit, CancellationToken ct) =>
        SyntheticRepository.GitAsync(Repository(repository), ct, "update-ref", reference, Commit(repository, commit));

    public HttpClient Client(string name) => ClientWithToken("synthetic-" + name);

    public HttpClient ClientWithToken(string token)
    {
        var client = _factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return client;
    }

    public async Task<McpClient> ConnectAsync(string name, CancellationToken ct, McpClientOptions? options = null) => await ConnectAsync(Client(name), ct, options);

    public static async Task<McpClient> ConnectAsync(HttpClient client, CancellationToken ct, McpClientOptions? options = null) => await McpClient.CreateAsync(
        new HttpClientTransport(
            new HttpClientTransportOptions { Endpoint = new Uri("http://localhost/mcp"), TransportMode = HttpTransportMode.StreamableHttp }, client, ownsHttpClient: true),
        options,
        cancellationToken: ct);

    /// <summary>What happens when an operator edits a configuration file of a running Host. The watcher of files ignores what the listeners throw.</summary>
    public void Configure(string key, string? value)
    {
        var configuration = Services.GetRequiredService<IConfiguration>();
        configuration[key] = value;
        try
        {
            ((IConfigurationRoot)configuration).Reload();
        }
        catch (AggregateException)
        {
        }
    }

    /// <summary>Starts a run with the API and does all its work.</summary>
    public async Task<string> RunAsync(CancellationToken ct, params string[] repositories)
    {
        using var client = Client("operator");
        using var response = await PostAsync(client, Runs, new { mode = "full", repositories }, Guid.NewGuid().ToString(), ct);
        response.EnsureSuccessStatusCode();
        var id = (await response.Content.ReadFromJsonAsync<JsonElement>(ct)).GetProperty("id").GetString()!;
        await WorkAsync(ct);
        return id;
    }

    public async Task WorkAsync(CancellationToken ct)
    {
        while (true)
        {
            await using var scope = Services.CreateAsyncScope();
            if (await scope.ServiceProvider.GetRequiredService<QueueProcessor>().ProcessNextAsync("test", ct) is null)
            {
                return;
            }
        }
    }

    public static Task<HttpResponseMessage> PostAsync(HttpClient client, string path, object? body, string? key, CancellationToken ct) =>
        SendAsync(client, HttpMethod.Post, path, body, key, ct);

    public static async Task<HttpResponseMessage> SendAsync(HttpClient client, HttpMethod method, string path, object? body, string? key, CancellationToken ct)
    {
        using var request = new HttpRequestMessage(method, path) { Content = body is null ? null : JsonContent.Create(body, options: AuditMeshJson.Options) };
        if (key is not null)
        {
            request.Headers.Add("Idempotency-Key", key);
        }

        return await client.SendAsync(request, ct);
    }

    public async ValueTask DisposeAsync()
    {
        await _factory.DisposeAsync();
        _temporary.Dispose();
    }

    private WorkspaceSettings Settings() => new()
    {
        Id = TestData.Shop,
        Provider = "fake",
        Limits = new LimitSettings(),
        Repositories = [.. ((string[])["orders-api", "orders-web", "orders-worker"]).Select(name => new RepositorySettings
        {
            Id = RepositoryId.Parse(name),
            Source = new SourceSettings { Kind = SourceKind.Local, Path = Repository(name) },
            Branch = SyntheticRepository.Branch,
            Profiles = AuditProfiles.All,
            Exclude = [],
            Tags = [],
        })],
        Groups = [],
        Relationships =
        [
            new RelationshipSettings { Provider = RepositoryId.Parse("orders-api"), Consumer = RepositoryId.Parse("orders-web"), Type = ContractType.Http, Contract = "orders" },
        ],
        Schedules = [new ScheduleSettings { Id = "nightly", Cron = "0 0 2 * * ?", TimeZone = "Etc/UTC", Mode = Domain.Runs.RunMode.Full }],
    };
}
