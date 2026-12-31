using Levante.AuditMesh.Tests.Fixtures;

namespace Levante.AuditMesh.AppHost;

/// <summary>
/// Synthetic repositories and settings for the workspace "demo". Like the database, they live only as long as the topology.
/// </summary>
internal sealed class DemoData : IDisposable
{
    public const string Workspace = "demo";

    /// <summary>The address of the schema server. Aspire knows it only after the settings are written.</summary>
    public const string SchemasVariable = "AUDITMESH_VAR_SCHEMAS";

    private readonly DirectoryInfo _directory = Directory.CreateTempSubdirectory("auditmesh-demo-");

    private DemoData()
    {
    }

    public string Sources => Combine("sources");

    public string Settings => Combine("auditmesh.yaml");

    public string Combine(string name) => Path.Combine(_directory.FullName, name);

    public static async Task<DemoData> CreateAsync(string cron, CancellationToken ct)
    {
        var data = new DemoData();
        // The commit of orders-api in which a field became optional and its consumer does not know it yet.
        await data.AddAsync("orders-api", "guest-orders", ct);
        await data.AddAsync("orders-web", "baseline", ct);
        await data.AddAsync("orders-worker", "baseline", ct);
        await File.WriteAllTextAsync(data.Settings, data.Describe(cron), ct);
        return data;
    }

    public void Dispose()
    {
        // Git makes its objects read-only, and Windows does not delete such files.
        foreach (var file in _directory.EnumerateFiles("*", SearchOption.AllDirectories))
        {
            file.IsReadOnly = false;
        }

        _directory.Delete(recursive: true);
    }

    private async Task AddAsync(string name, string commit, CancellationToken ct)
    {
        var path = Path.Combine(Sources, name);
        var commits = await SyntheticRepository.CreateAsync(name, path, ct);
        await SyntheticRepository.GitAsync(path, ct, "reset", "--quiet", "--hard", commits[commit]);
    }

    private string Describe(string cron) => $$"""
        schemaVersion: 1
        defaults:
          provider: fake
        workspaces:
          - id: {{Workspace}}
            repositories:
              - id: orders-api
                source: { kind: local, path: '{{Path.Combine(Sources, "orders-api")}}' }
              - id: orders-web
                source: { kind: local, path: '{{Path.Combine(Sources, "orders-web")}}' }
                # Keeps the branch in memory. Without an executor no test runs, so a repair can be read and not published.
                repair: { publish: { kind: fake } }
              - id: orders-worker
                source: { kind: local, path: '{{Path.Combine(Sources, "orders-worker")}}' }
            relationships:
              - { provider: orders-api, consumer: orders-web, type: http, contract: orders }
            agents:
              # Not enabled in this installation. An audit with it shows what a blocked audit looks like.
              alternatives: [{ provider: codex }]
            schedules:
              - { id: nightly, cron: '{{cron}}', mode: incremental, repositories: [orders-api, orders-web, orders-worker] }
            publishTargets:
              # Keeps the issues in memory and calls nobody.
              - { id: demo-tracker, kind: fake, enabled: true, repositories: [orders-api, orders-web, orders-worker], labels: [audit] }
            contextServers:
              - id: schema-catalog
                enabled: true
                url: ${{{SchemasVariable}}}
                capabilities:
                  # From the command discover. A change of the descriptions ends the approval.
                  - tool: get_schema
                    digest: e075d214a4ca94b7210cfe1a79778d209c1a45b7161d95025f1e930af843125b
                    arguments: { contract: '{contract}' }
        """;
}
