using Levante.AuditMesh.Application.Agents;
using Levante.AuditMesh.Application.Settings;
using Levante.AuditMesh.Infrastructure.Context;
using Levante.AuditMesh.Infrastructure.Execution;
using Levante.AuditMesh.Infrastructure.Integrations;
using Levante.AuditMesh.Infrastructure.Settings;

namespace Levante.AuditMesh.Tests.Unit.Settings;

public sealed class SettingsTests
{
    private const string Minimal = """
        schemaVersion: 1
        workspaces:
          - id: shop
            repositories:
              - id: api
                source: { kind: local, path: /sources/api }
              - id: web
                source: { kind: local, path: /sources/web }
        """;

    public static TheoryData<string, string, string, int?> Invalid => new()
    {
        { "schemaVersion: 1", "schemaVersion: 2", "schemaVersion", 1 },
        { "schemaVersion: 1\n", "", "file", 1 },
        { "- id: shop", "- id: Shop Floor", "workspaces[0].id", 3 },
        { "    repositories:", "    colour: red\n    repositories:", "workspaces[0].colour", 4 },
        { "id: web", "id: api", "workspaces[0].repositories", 4 },
        { "/sources/web", "/sources/api/", "workspaces[0].repositories", 4 },
        { "/sources/web", "../web", "workspaces[0].repositories[1].source.path", 8 },
        { "kind: local, path: /sources/web", "kind: floppy", "workspaces[0].repositories[1].source.kind", 8 },
        { "kind: local, path: /sources/web", "kind: remote, url: 'http://git.example/web'", "workspaces[0].repositories[1].source.url", 8 },
        { "kind: local, path: /sources/web", "kind: remote, url: 'https://u:canary-password@git.example/web'", "workspaces[0].repositories[1].source.url", 8 },
        { "kind: local, path: /sources/web", "kind: remote, url: 'https://git.example/web', credentialsRef: canary-password", "workspaces[0].repositories[1].source.credentialsRef", 8 },
        { "/sources/web }", "/sources/web }\n        profiles: [magic]", "workspaces[0].repositories[1].profiles", 9 },
        { "/sources/web }", "/sources/web }\n        branch: --upload-pack=x", "workspaces[0].repositories[1].branch", 9 },
        { "/sources/web }", "/sources/web }\n        exclude: ['../**']", "workspaces[0].repositories[1].exclude", 9 },
        { "/sources/web }", "/sources/web }\n    provider: magic", "workspaces[0].provider", 9 },
        { "/sources/web }", "/sources/web }\n    limits: { maxUnits: 0 }", "workspaces[0].limits.maxUnits", 9 },
        { "/sources/web }", "/sources/web }\n    limits: { maxTokens: 0 }", "workspaces[0].limits.maxTokens", 9 },
        { "/sources/web }", "/sources/web }\n    model: --help", "workspaces[0].model", 9 },
        { "/sources/web }", "/sources/web }\n    provider: modelserver", "workspaces[0].model", 3 },
        { "/sources/web }", "/sources/web }\n    agents: { verification: { provider: magic } }", "workspaces[0].agents.verification.provider", 9 },
        { "/sources/web }", "/sources/web }\n    agents: { profiles: { style: { provider: fake } } }", "workspaces[0].agents.profiles", 9 },
        { "/sources/web }", "/sources/web }\n    agents: { alternatives: [{ provider: fake, model: \"a b\" }] }", "workspaces[0].agents.alternatives[0].model", 9 },
        { "/sources/web }", "/sources/web }\n    groups: [{ id: all, members: [api, shop] }]", "workspaces[0].groups[0].members", 9 },
        { "/sources/web }", "/sources/web }\n    relationships: [{ provider: api, consumer: api, type: npm, contract: x }]", "workspaces[0].relationships[0]", 9 },
        { "/sources/web }", "/sources/web }\n        tests: { recipe: \"a b\", directory: tests, framework: x }", "workspaces[0].repositories[1].tests.recipe", 9 },
        { "/sources/web }", "/sources/web }\n        tests: { recipe: node, directory: ../x, framework: x }", "workspaces[0].repositories[1].tests.directory", 9 },
        { "/sources/web }", "/sources/web }\n        tests: { recipe: node, directory: tests, framework: \"\" }", "workspaces[0].repositories[1].tests.framework", 9 },
        { "/sources/web }", "/sources/web }\n    contextServers: [{ id: x, url: \"ftp://x\" }]", "workspaces[0].contextServers[0].url", 9 },
        { "/sources/web }", "/sources/web }\n    contextServers: [{ id: x, url: \"https://u:canary-password@x\" }]", "workspaces[0].contextServers[0].url", 9 },
        { "/sources/web }", "/sources/web }\n    contextServers: [{ id: x, url: \"https://x\", enabled: true }]", "workspaces[0].contextServers[0].capabilities", 9 },
        { "/sources/web }", "/sources/web }\n    contextServers: [{ id: x, url: \"https://x\", timeoutSeconds: 900 }]", "workspaces[0].contextServers[0].timeoutSeconds", 9 },
        { "/sources/web }", "/sources/web }\n    contextServers: [{ id: x, url: \"https://x\", capabilities: [{ tool: t, digest: short }] }]", "workspaces[0].contextServers[0].capabilities[0].digest", 9 },
        { "/sources/web }", "/sources/web }\n    contextServers: [{ id: x, url: \"https://x\", capabilities: [{ tool: t, resource: r, digest: aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa }] }]", "workspaces[0].contextServers[0].capabilities[0]", 9 },
        { "/sources/web }", "/sources/web }\n    contextServers: [{ id: x, url: \"https://x\", capabilities: [{ tool: t, digest: aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa, arguments: { a: \"{source}\" } }] }]", "workspaces[0].contextServers[0].capabilities[0].arguments", 9 },
        { "/sources/web }", "/sources/web }\n    contextServers: [{ id: x, url: \"https://x\", capabilities: [{ tool: t, digest: aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa, arguments: { a: \"{commit}\" } }] }]", "workspaces[0].contextServers[0].capabilities[0].arguments", 9 },
        { "/sources/web }", "/sources/web }\n    contextServers: [{ id: x, kind: documentation, url: \"https://x\", capabilities: [{ tool: t, digest: aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa, arguments: { a: \"{directory}\" } }] }]", "workspaces[0].contextServers[0].capabilities[0].arguments", 9 },
        { "/sources/web }", "/sources/web }\n    contextServers: [{ id: x, kind: documentation, url: \"https://x\", capabilities: [{ tool: t, digest: aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa, arguments: { a: \"{contract} {repository}\" } }] }]", "workspaces[0].contextServers[0].capabilities[0].arguments", 9 },
        { "/sources/web }", "/sources/web }\n    contextServers: [{ id: x, kind: code, url: \"https://x\", capabilities: [{ tool: t, digest: aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa, arguments: { a: \"{contract}\" } }] }]", "workspaces[0].contextServers[0].capabilities[0].arguments", 9 },
        { "/sources/web }", "/sources/web }\n    contextServers: [{ id: x, kind: code, enabled: true, url: \"https://x\", capabilities: [{ tool: t, digest: aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa, arguments: { a: \"{commit}\" } }] }]", "workspaces[0].contextServers[0]", 9 },
        { "/sources/web }", "/sources/web }\n    contextServers: [{ id: x, url: \"https://x\", repositories: [other] }]", "workspaces[0].contextServers[0].repositories", 9 },
        { "/sources/web }", "/sources/web }\n    contextServers: [{ id: x, url: \"https://x\", version: \"\" }]", "workspaces[0].contextServers[0].version", 9 },
        { "/sources/web }", "/sources/web }\n    contextServers: [{ id: x, url: \"https://x\", credentialsRef: \"secret:one\" }, { id: y, url: \"https://y\", credentialsRef: \"secret:one\" }]", "workspaces[0].contextServers", 9 },
        { "/sources/web }", "/sources/web }\n    alertSources: [{ id: x, repositories: [], tools: [lint] }]", "workspaces[0].alertSources[0].repositories", 9 },
        { "/sources/web }", "/sources/web }\n    alertSources: [{ id: x, repositories: [other], tools: [lint] }]", "workspaces[0].alertSources[0].repositories", 9 },
        { "/sources/web }", "/sources/web }\n    alertSources: [{ id: x, repositories: [web], tools: [] }]", "workspaces[0].alertSources[0].tools", 9 },
        { "/sources/web }", "/sources/web }\n    alertSources: [{ id: x, repositories: [web], tools: [Levante.AuditMesh] }]", "workspaces[0].alertSources[0].tools", 9 },
        { "/sources/web }", "/sources/web }\n    publishTargets: [{ id: x, kind: fake, repositories: [] }]", "workspaces[0].publishTargets[0].repositories", 9 },
        { "/sources/web }", "/sources/web }\n    publishTargets: [{ id: x, kind: fake, repositories: [other] }]", "workspaces[0].publishTargets[0].repositories", 9 },
        { "/sources/web }", "/sources/web }\n    publishTargets: [{ id: x, kind: fake, repositories: [web], labels: [\"a,b\"] }]", "workspaces[0].publishTargets[0].labels", 9 },
        { "/sources/web }", "/sources/web }\n    publishTargets: [{ id: x, repositories: [web], kind: fake, project: a/b }]", "workspaces[0].publishTargets[0].kind", 9 },
        { "/sources/web }", "/sources/web }\n    publishTargets: [{ id: x, repositories: [web], kind: gitHub, project: a/b }]", "workspaces[0].publishTargets[0].credentialsRef", 9 },
        { "/sources/web }", "/sources/web }\n    publishTargets: [{ id: x, repositories: [web], kind: gitHub, credentialsRef: \"secret:x\", project: a/b/c }]", "workspaces[0].publishTargets[0].project", 9 },
        { "/sources/web }", "/sources/web }\n    publishTargets: [{ id: x, repositories: [web], kind: gitLab, credentialsRef: \"secret:x\", project: a/../b }]", "workspaces[0].publishTargets[0].project", 9 },
        { "/sources/web }", "/sources/web }\n    publishTargets: [{ id: x, repositories: [web], kind: gitLab, credentialsRef: \"secret:x\", project: a/b/c, apiUrl: \"https://x/api?private_token=canary-password\" }]", "workspaces[0].publishTargets[0].apiUrl", 9 },
        { "/sources/web }", "/sources/web }\n        repair: { publish: { kind: gitHub, project: a/b } }", "workspaces[0].repositories[1].repair.publish.credentialsRef", 9 },
        { "/sources/web }", "/sources/web }\n        repair: { publish: { kind: fake, project: a/b } }", "workspaces[0].repositories[1].repair.publish.kind", 9 },
        { "/sources/web }", "/sources/web }\n        repair: { publish: { kind: gitHub, project: a, credentialsRef: \"secret:x\" } }", "workspaces[0].repositories[1].repair.publish.project", 9 },
        { "/sources/web }", "/sources/web }\n    webhooks: [{ id: x, kind: gitHub, secretRef: canary-password, project: a/b, repository: web }]", "workspaces[0].webhooks[0].secretRef", 9 },
        { "/sources/web }", "/sources/web }\n    webhooks: [{ id: x, kind: gitHub, secretRef: \"secret:x\", project: b, repository: web }]", "workspaces[0].webhooks[0].project", 9 },
        { "/sources/web }", "/sources/web }\n    webhooks: [{ id: x, kind: gitHub, secretRef: \"secret:x\", project: a/b, repository: other }]", "workspaces[0].webhooks[0].repository", 9 },
        { "/sources/web }", "/sources/web }\n    webhooks: [{ id: x, kind: gitHub, secretRef: \"secret:x\", project: a/b, repository: web, maxTokens: 9000000 }]", "workspaces[0].webhooks[0].maxTokens", 9 },
        { "/sources/web }", "/sources/web }\n    notifications: [{ id: x, events: [auditFinished] }]", "workspaces[0].notifications[0].url", 9 },
        { "/sources/web }", "/sources/web }\n    notifications: [{ id: x, events: [auditFinished], url: \"https://x/hook?token=canary-password\" }]", "workspaces[0].notifications[0].url", 9 },
        { "/sources/web }", "/sources/web }\n    notifications: [{ id: x, events: [], url: \"https://x\" }]", "workspaces[0].notifications[0].events", 9 },
        { "/sources/web }", "/sources/web }\n    schedules: [{ id: s, mode: full, cron: '0 4 * * *' }]", "workspaces[0].schedules[0].cron", 9 },
        { "/sources/web }", "/sources/web }\n    schedules: [{ id: s, mode: full, cron: '0 0 4 * * ?', timeZone: Mars/Base }]", "workspaces[0].schedules[0].timeZone", 9 },
        { "/sources/web }", "/sources/web }\n    schedules: [{ id: s, group: none, mode: full, cron: '0 0 4 * * ?' }]", "workspaces[0].schedules[0].group", 9 },
        { "/sources/web", "'${HOME}'", "workspaces[0].repositories[1].source.path", 8 },
        { "/sources/web", "'${AUDITMESH_VAR_MISSING}'", "workspaces[0].repositories[1].source.path", 8 },
        { "  - id: shop", "  - &a\n    id: shop", "file", 3 },
        { "  - id: shop", "  - id: shop\n    id: shop", "file", null },
    };

    [Theory]
    [MemberData(nameof(Invalid))]
    public void Should_Name_The_Place_And_Not_The_Credential_When_The_File_Is_Not_Valid(string from, string to, string path, int? line)
    {
        Assert.Contains(from, Minimal, StringComparison.Ordinal);

        var result = Read(Minimal.Replace(from, to, StringComparison.Ordinal));

        Assert.Empty(result.Workspaces);
        var problem = Assert.Single(result.Problems);
        Assert.Equal(path, problem.Path);
        Assert.Equal(line ?? problem.Line, problem.Line);
        Assert.DoesNotContain("canary", problem.ToString(), StringComparison.Ordinal);
    }

    /// <summary>A local model found this in our code: a name with a hyphen or a space gave the line of the section around it.</summary>
    [Theory]
    [InlineData("max-units")]
    [InlineData("max units")]
    [InlineData("maxUnit")]
    public void Should_Name_The_Line_Of_An_Unknown_Setting_Whatever_Its_Name_Is(string name)
    {
        var text = $"schemaVersion: 1\nworkspaces:\n  - id: shop\n    limits:\n      maxCalls: 5\n      {name}: 7\n";

        var problem = Assert.Single(Read(text).Problems);

        Assert.Equal(6, problem.Line);
    }

    [Fact]
    public void Should_Report_Every_Problem_At_Once()
    {
        var result = Read(Minimal.Replace("/sources/api", "api", StringComparison.Ordinal).Replace("/sources/web", "web", StringComparison.Ordinal));

        Assert.Equal(2, result.Problems.Count);
    }

    [Fact]
    public void Should_Fill_In_The_Defaults_When_They_Are_Not_Set()
    {
        var workspace = Assert.Single(Read(Minimal).Workspaces);

        Assert.Equal("fake", workspace.Provider);
        Assert.All(workspace.Repositories, static item => Assert.Equal("main", item.Branch));
        Assert.Contains("**/node_modules/**", workspace.Repositories[0].Exclude);
    }

    [Fact]
    public void Should_Replace_Only_Prefixed_Variables()
    {
        var result = Read(Minimal.Replace("/sources/web", "'${AUDITMESH_VAR_ROOT}/web'", StringComparison.Ordinal));

        Assert.Equal("/data/web", result.Workspaces[0].Repositories[1].Source.Path);
    }

    [Fact]
    public void Should_Read_A_Complete_Approval_When_A_Source_Of_Code_Is_Enabled()
    {
        var text = Minimal.Replace("/sources/web }", $$"""
            /sources/web }
                contextServers:
                  - id: index
                    kind: code
                    url: https://code.example.com/mcp
                    version: 3.0
                    license: Apache-2.0
                    approvedUntil: 2027-06-30
                    repositories: [{{Valid(Read(Minimal))[0].Repositories[1].Id}}]
                    enabled: true
                    capabilities: [{ tool: describe, digest: {{new string('a', 64)}}, arguments: { at: "{commit}:{directory}" } }]
            """, StringComparison.Ordinal);

        var workspace = Assert.Single(Valid(Read(text)));

        var server = Assert.Single(workspace.ContextServers);
        Assert.Equal((ContextKind.Code, "3.0", new DateOnly(2027, 6, 30)), (server.Kind, server.Version, server.ApprovedUntil));
        Assert.False(server.IsExpired(new DateTimeOffset(2027, 6, 30, 23, 59, 0, TimeSpan.Zero)));
        Assert.True(server.IsExpired(new DateTimeOffset(2027, 7, 1, 0, 0, 0, TimeSpan.Zero)));
        Assert.Equal(workspace.Hash(), Assert.Single(Valid(Read(workspace.Export()))).Hash());
    }

    [Fact]
    public void Should_Stay_The_Same_When_The_Example_Is_Exported_And_Read_Again()
    {
        var workspace = Assert.Single(Valid(Read(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "auditmesh.yaml")))));

        var again = Assert.Single(Valid(Read(workspace.Export())));

        Assert.Equal(workspace.ToJson(), again.ToJson());
        Assert.Equal(workspace.Hash(), again.Hash());
        Assert.Equal(workspace.Hash(), WorkspaceSettings.FromJson(workspace.ToJson()).Hash());
        Assert.Contains("\"secret:git-read\"", workspace.ToJson(), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("https://one.example/mcp", "https://one.example/mcp", 0)]
    [InlineData("https://one.example/mcp", "https://two.example/mcp", 1)]
    [InlineData("https://one.example/a", "https://one.example/b", 1)]
    public void Should_Refuse_A_Credential_For_Two_Servers_When_They_Are_In_Different_Workspaces(string first, string second, int problems)
    {
        var text = $$"""
            {{Minimal}}
                contextServers: [{ id: x, url: "{{first}}", credentialsRef: "secret:one" }]
              - id: other
                repositories: [{ id: api, source: { kind: local, path: /sources/other } }]
                contextServers: [{ id: x, url: "{{second}}", credentialsRef: "secret:one" }]
            """;

        Assert.Equal(problems, Read(text).Problems.Count);
    }

    [Fact]
    public void Should_Write_And_Ask_Nobody_When_Nothing_Was_Switched_On()
    {
        foreach (var workspace in Valid(Read(Minimal)).Concat(Valid(Read(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "auditmesh.yaml"))))))
        {
            Assert.All(workspace.KnownAgents, static item => Assert.Equal("fake", item.Provider));
            Assert.All(workspace.Repositories, static item => Assert.Equal((null, null), (item.Repair, item.Tests)));
            Assert.All(workspace.ContextServers, static item => Assert.False(item.Enabled));
            Assert.Empty(workspace.PublishTargets);
            Assert.Empty(workspace.Notifications);
            Assert.Empty(workspace.Webhooks);
            Assert.Empty(workspace.AlertSources);
        }

        // The installation has to agree as well: no agent that costs money, no inner address, no place for tests.
        Assert.Empty(new AgentOptions().Enabled);
        Assert.Empty(new ContextOptions().PrivateHosts);
        Assert.Empty(new IntegrationOptions().PrivateHosts);
        Assert.Null(new SandboxOptions().Url);
    }

    /// <summary>Every section as it could be written before P2.</summary>
    [Fact]
    public void Should_Read_The_Settings_Of_P1_Without_New_Rights_When_The_Version_Is_Newer()
    {
        var text = Minimal.Replace("/sources/web }", $$"""
            /sources/web }
                    tests: { recipe: node-tests, directory: tests, framework: node }
                agents: { verification: { provider: fake } }
                contextServers:
                  - id: schemas
                    url: https://schemas.example.com/mcp
                    enabled: true
                    credentialsRef: secret:schemas
                    capabilities: [{ tool: find, digest: {{new string('a', 64)}}, arguments: { contract: "{contract}" } }]
                alertSources: [{ id: ci, enabled: true, repositories: [web], tools: [lint] }]
                publishTargets: [{ id: tracker, kind: gitHub, enabled: true, project: example/shop, repositories: [web], credentialsRef: secret:tracker }]
                webhooks: [{ id: push, kind: gitHub, enabled: true, secretRef: secret:push, project: example/shop, repository: web }]
                notifications: [{ id: chat, enabled: true, url: https://chat.example.com/hook, secretRef: secret:chat, events: [auditFinished] }]
            """, StringComparison.Ordinal);

        var workspace = Assert.Single(Valid(Read(text)));

        var server = Assert.Single(workspace.ContextServers);
        Assert.Equal((ContextKind.Schemas, true), (server.Kind, server.Enabled));
        Assert.All(workspace.Repositories, static item => Assert.Null(item.Repair));
    }

    private static IReadOnlyList<WorkspaceSettings> Valid(SettingsResult result)
    {
        Assert.Empty(result.Problems);
        return result.Workspaces;
    }

    private static SettingsResult Read(string text) => new YamlSettingsReader(
        new SettingsNormalizer(new QuartzScheduleRules()),
        static name => name switch { "AUDITMESH_VAR_ROOT" => "/data", "HOME" => "/home/canary", _ => null }).Read(text);
}
