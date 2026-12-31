using System.Text.Json.Nodes;
using Aspire.Hosting.ApplicationModel;
using Aspire.Hosting.Testing;
using Levante.AuditMesh.AppHost;

namespace Levante.AuditMesh.Tests.Deployment;

/// <summary>What compose.yaml says after the variables are filled in. Starts nothing.</summary>
public sealed class ComposeTests
{
    /// <summary>Services that exist only in one of the descriptions, and why.</summary>
    private static readonly string[] OnlyInCompose = ["executor", "tools", "worker"];
    private static readonly string[] OnlyInAspire = [ResourceNames.Schemas];

    /// <summary>Aspire adds resources of its own, for example to build a project. Ours have a constant.</summary>
    private static readonly HashSet<string> Shared =
        [.. typeof(ResourceNames).GetFields().Select(static field => (string)field.GetRawConstantValue()!).Except(OnlyInAspire)];

    [Fact]
    public async Task Should_Describe_The_Same_Services_As_The_AppHost()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var installation = await Installation.CreateAsync(Images.Old, ct);
        var compose = await DescribeAsync(installation, ct);
        var aspire = (await DistributedApplicationTestingBuilder.CreateAsync(typeof(ResourceNames), ct)).Resources
            .Where(static item => item is IResourceWithEnvironment and not ParameterResource && Shared.Contains(item.Name)).ToDictionary(static item => item.Name);

        Assert.Equal(aspire.Keys.Order(StringComparer.Ordinal), compose.Select(static item => item.Key).Except(OnlyInCompose).Order(StringComparer.Ordinal));
        foreach (var (name, resource) in aspire)
        {
            // Aspire waits for the database, Compose for the server that has it.
            var expected = resource.Annotations.OfType<WaitAnnotation>()
                .Select(static wait => (Name: wait.Resource is IResourceWithParent child ? child.Parent.Name : wait.Resource.Name, Finished: wait.WaitType == WaitType.WaitForCompletion))
                .Where(static wait => Shared.Contains(wait.Name)).Distinct().OrderBy(static wait => wait.Name, StringComparer.Ordinal);
            var actual = (compose[name]!["depends_on"]?.AsObject() ?? []).Select(static item => (Name: item.Key, Finished: (string?)item.Value!["condition"] == "service_completed_successfully"))
                .OrderBy(static item => item.Name, StringComparer.Ordinal);
            Assert.Equal(expected, actual);
            Assert.True(compose[name]!["healthcheck"] is not null == resource.Annotations.OfType<HealthCheckAnnotation>().Any(), $"{name}: only one description has a health check.");
        }
    }

    [Fact]
    public async Task Should_Give_Every_Container_Only_What_It_Needs()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var installation = await Installation.CreateAsync(Images.Old, ct, "--executor");
        var services = await DescribeAsync(installation, ct);

        foreach (var (name, service) in services)
        {
            Assert.True((bool?)service!["read_only"], $"{name}: the file system is writable.");
            Assert.Equal(["ALL"], service["cap_drop"]!.AsArray().Select(static item => (string?)item));
            Assert.Null(service["cap_add"]);
            Assert.Null(service["privileged"]);
            Assert.Null(service["network_mode"]);
            Assert.Contains("no-new-privileges:true", service["security_opt"]!.AsArray().Select(static item => (string?)item));
            Assert.All(service["ports"]?.AsArray() ?? [], port => Assert.Equal("127.0.0.1", (string?)port!["host_ip"]));
            Assert.Contains((string?)service["pull_policy"], ((string)service["image"]!).Contains("@sha256:", StringComparison.Ordinal) ? ["missing"] : (string?[])["never"]);
            foreach (var mount in (service["volumes"]?.AsArray() ?? []).Where(static mount => (string?)mount!["type"] == "bind"))
            {
                var isSocket = (string?)mount!["target"] == "/var/run/docker.sock";
                Assert.True(isSocket ? name == "executor" : (bool?)mount["read_only"] == true, $"{name}: {mount["target"]}");
            }
        }

        Assert.All((string[])["host", "worker", "portal", "postgres", "executor"], name => Assert.True(services[name]!["mem_limit"] is not null && services[name]!["pids_limit"] is not null));
        Assert.Equal(["data"], Networks("postgres"));
        Assert.Equal(["front"], Networks("portal"));
        Assert.Equal(["jobs"], Networks("executor"));
        Assert.Equal(["executor", "host", "worker"], services.Select(static item => item.Key).Where(name => Networks(name).Contains("jobs")).Order(StringComparer.Ordinal));

        // It answers nobody, so nobody can reach it from outside, and it changes no settings.
        Assert.Null(services["worker"]!["ports"]);
        Assert.Null(services["worker"]!["environment"]!["Settings__File"]);

        IEnumerable<string> Networks(string name) => services[name]!["networks"]!.AsObject().Select(static item => item.Key);
    }

    [Fact]
    public async Task Should_Keep_Secrets_Out_Of_The_Description_And_Away_From_Other_Users()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var installation = await Installation.CreateAsync(Images.Old, ct, "--executor");

        var description = (await installation.ComposeAsync(ct, "--profile", "*", "config")).Succeeded();
        var again = await installation.RunAsync("./init.sh", ct, Images.New);

        foreach (var name in (string[])["database-password", "session-key", "executor-token"])
        {
            Assert.DoesNotContain((await File.ReadAllTextAsync(installation.Combine($"secrets/{name}"), ct)).Trim(), description, StringComparison.Ordinal);
        }

        Assert.Equal(64, installation.Token.Length);
        Assert.DoesNotContain(installation.Token, await File.ReadAllTextAsync(installation.Combine("config/host.json"), ct), StringComparison.Ordinal);
        if (!OperatingSystem.IsWindows())
        {
            Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute, File.GetUnixFileMode(installation.Combine("secrets")));
        }

        Assert.NotEqual(0, again.ExitCode);
        Assert.Contains("already exists", again.Output, StringComparison.Ordinal);
    }

    private static async Task<JsonObject> DescribeAsync(Installation installation, CancellationToken ct) =>
        JsonNode.Parse((await installation.ComposeAsync(ct, "--profile", "*", "config", "--format", "json")).Succeeded())!["services"]!.AsObject();
}
