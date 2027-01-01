using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;

namespace Levante.AuditMesh.Tests.Deployment;

/// <summary>
/// An upgrade from a release that was built from older source, with its own schema, files and prompts. It runs only when
/// AUDITMESH_TEST_PREVIOUS names the directory of such a release. The other tests use two versions of the same source.
/// </summary>
public sealed class UpgradeTests
{
    private const string Findings = "/api/v1/workspaces/main/findings";

    [Fact]
    public async Task Should_Keep_Findings_Decisions_And_Evidence_When_An_Earlier_Release_Is_Upgraded()
    {
        Assert.SkipWhen(Images.Previous is null, "AUDITMESH_TEST_PREVIOUS does not name an earlier release.");
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        timeout.CancelAfter(TimeSpan.FromMinutes(5));
        var (ct, previous, version) = (timeout.Token, Images.Previous, Images.VersionOf(Images.Previous));
        await Images.LoadAsync(previous, ct);
        await using var installation = await Installation.CreateAsync(version, previous, ct);
        await installation.StartAsync(ct);
        using var client = installation.CreateApiClient();
        var run = await installation.AuditAsync(ct);
        var decided = (await ListAsync())[0];
        using (var decision = new HttpRequestMessage(HttpMethod.Post, $"{Findings}/{decided.Id}/triage")
        {
            Content = JsonContent.Create(new { status = "falsePositive", reason = "Decided before the upgrade.", expectedVersion = decided.Version }),
            Headers = { { "Idempotency-Key", "before-the-upgrade" } },
        })
        {
            using var answer = await client.SendAsync(decision, ct);
            Assert.True(answer.StatusCode == HttpStatusCode.OK, await answer.Content.ReadAsStringAsync(ct));
        }

        var before = await DescribeAsync();
        var backup = (await installation.RunAsync("./backup.sh", ct)).Succeeded().Trim();

        // As in docs/operations/deployment.md: the files of the new version, and its number. The settings stay.
        await Images.UnpackAsync(installation.Directory, Images.Release, ct);
        await installation.SetAsync(ct, ("AUDITMESH_VERSION", Images.New));
        await installation.StartAsync(ct);

        Assert.Equal(Images.New, await installation.VersionAsync(ct));
        Assert.Equal(before, await DescribeAsync());
        Assert.Contains("Decided before the upgrade.", (await Installation.ReadAsync(client, $"{Findings}/{decided.Id}", ct)).ToJsonString(), StringComparison.Ordinal);
        // Nothing that writes outside or asks somebody else was switched on by the upgrade.
        Assert.Empty((await Installation.ReadAsync(client, "/api/v1/workspaces/main/publish-targets", ct)).AsArray());
        Assert.Empty((await Installation.ReadAsync(client, "/api/v1/workspaces/main/connections", ct)).AsArray());
        Assert.Null((string?)(await Installation.ReadAsync(client, $"{Findings}/{decided.Id}/patches", ct))["commit"]);
        Assert.All((await Installation.ReadAsync(client, "/api/v1/providers", ct)).AsArray().Where(static item => Installation.Text(item!, "id") != "fake"), static item => Assert.False((bool)item!["enabled"]!));

        // The new version knows the old findings again, also the one that somebody has decided about.
        var known = await ListAsync();
        await installation.AuditAsync(ct);
        Assert.Equal(known.Select(static item => (item.Id, item.Rule, item.Status)), (await ListAsync()).Select(static item => (item.Id, item.Rule, item.Status)));

        (await installation.ComposeAsync(ct, "--profile", "*", "stop", "host", "worker", "portal")).Succeeded();
        await Images.UnpackAsync(installation.Directory, previous, ct);
        await installation.SetAsync(ct, ("AUDITMESH_VERSION", version));
        (await installation.RunAsync("./restore.sh", ct, backup, "--replace")).Succeeded();
        await installation.StartAsync(ct);

        Assert.Equal(version, await installation.VersionAsync(ct));
        Assert.Equal(before, await DescribeAsync());
        Assert.Equal([run], await installation.RunIdsAsync(ct));

        async Task<List<Item>> ListAsync() =>
        [
            .. (await Installation.ReadAsync(client, Findings, ct))["items"]!.AsArray()
                .Select(static item => new Item(Installation.Text(item!, "id"), Installation.Text(item!, "rule"), Installation.Text(item!, "status"), (long)item!["version"]!))
                .OrderBy(static item => item.Id, StringComparer.Ordinal),
        ];

        // What a person could see before has to be there afterwards, letter for letter.
        async Task<string> DescribeAsync()
        {
            var findings = await ListAsync();
            List<string> parts = [.. findings.Select(static item => item.ToString()), (await Installation.ReadAsync(client, $"{Installation.Runs}/{run}/report", ct)).ToJsonString()];
            foreach (var finding in findings)
            {
                parts.Add((await Installation.ReadAsync(client, $"{Findings}/{finding.Id}/evidence", ct)).ToJsonString());
            }

            return string.Join('\n', parts);
        }
    }

    private sealed record Item(string Id, string Rule, string Status, long Version);
}
