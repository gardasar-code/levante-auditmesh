using System.Text;
using Levante.AuditMesh.Application.Reproduction;

namespace Levante.AuditMesh.Tests.Integration.Repairs;

/// <summary>The test fails as long as the code keeps every answer.</summary>
internal sealed class ReadingSandbox : ITestSandbox
{
    public string? Scenario { get; set; }

    public int Runs { get; private set; }

    public Task<string?> FindProblemAsync(string recipe, CancellationToken ct) => Task.FromResult(Scenario == "no sandbox" ? "There is no executor for tests." : null);

    public Task<TestRun> RunAsync(string recipe, IReadOnlyCollection<TestFile> files, CancellationToken ct)
    {
        Runs++;
        var code = Encoding.UTF8.GetString(files.Single(static file => file.Path == "repository/src/search/orderSearch.ts").Content.Span);
        var repaired = !code.Contains("this.results = await", StringComparison.Ordinal);
        var control = Scenario == "other failure" && repaired ? "<failure/>" : string.Empty;
        var failure = !repaired || Scenario == "still fails" ? "<failure/>" : string.Empty;
        return Task.FromResult<TestRun>(new TestRun.Finished(
            "sha256:1",
            $"""<testsuites><testcase name="shows the answer of a single request">{control}</testcase><testcase name="keeps the newer answer when an older one is late">{failure}</testcase></testsuites>"""));
    }
}
