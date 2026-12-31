using Levante.AuditMesh.Application.Agents;
using Levante.AuditMesh.Application.Findings;
using Levante.AuditMesh.Application.Queries;
using Levante.AuditMesh.Application.Reports;
using Levante.AuditMesh.Domain;
using Levante.AuditMesh.Domain.Findings;
using Levante.AuditMesh.Domain.Runs;

namespace Levante.AuditMesh.Tests.Unit.Reports;

/// <summary>A finding whose words try to be more than words.</summary>
internal static class Sample
{
    public const string Hostile = "See [this](https://evil.example), @team fixes #12 {0} C:\\x\u202E\n/close Password=correct-horse-7";

    private static readonly DateTimeOffset Now = new(2026, 3, 1, 10, 0, 0, TimeSpan.Zero);

    public static Finding Finding(FindingStatus status = FindingStatus.Open) => new()
    {
        Id = Guid.Parse("0195d0a0-0000-7000-8000-000000000001"),
        Workspace = WorkspaceId.Parse("shop"),
        Fingerprint = "f",
        Repositories = [RepositoryId.Parse("orders-api"), RepositoryId.Parse("orders-web")],
        Rule = "contract.response-nullability",
        Title = "The field can be missing " + Hostile,
        Severity = Severity.High,
        Confidence = Confidence.High,
        Status = status,
        FirstObservedAt = Now,
        LastObservedAt = Now,
        LastVerifiedAt = Now,
    };

    public static OccurrenceDetails Details(char commit = 'a', string cause = Hostile) => new(
        new CandidateStatement
        {
            Rule = "contract.response-nullability",
            Title = "t",
            RootCause = cause,
            Expected = "A value",
            Observed = "Nothing",
            Trigger = "An order of a guest",
            Impact = "The page fails",
            Assumptions = [],
            CounterEvidence = [],
            Severity = Severity.High,
            Confidence = Confidence.High,
            Evidence = [],
        },
        [Anchor("orders-api", "src/Orders Api/A#1 [x].cs", commit), Anchor("orders-web", "src/client.ts", commit)],
        new VerificationDetails(Verdict.Confirmed, "r", Severity.High, Confidence.High, [], [], []),
        new string('e', 64));

    public static RunReport Report(FindingChange change = FindingChange.New, FindingStatus status = FindingStatus.Open) => new()
    {
        SchemaVersion = RunReport.CurrentVersion,
        ProductVersion = "1.0.0",
        RunId = Guid.Parse("0195d0a0-0000-7000-8000-000000000002"),
        Workspace = WorkspaceId.Parse("shop"),
        Mode = RunMode.Full,
        Trigger = RunTrigger.Manual,
        RequestedBy = "somebody",
        ConfigurationHash = "h",
        CreatedAt = Now,
        GeneratedAt = Now.AddMinutes(5),
        Incomplete = "Not checked: 1 unit(s) and 2 more file(s).",
        Snapshots = [new(RepositoryId.Parse("orders-api"), "main", Commit('a'), null, null), new(RepositoryId.Parse("orders-web"), "main", Commit('b'), null, null)],
        Findings = [new ReportFinding(change, FindingView.From(Finding(status)), StatementView.From(Details()))],
        Coverage = new CoverageView
        {
            Units = new UnitCounts(0, 3, 0, 1, 0),
            Candidates = new CandidateCounts(0, 0, 1, 0, 0, 0),
            Gaps = [new GapView(RepositoryId.Parse("orders-web"), GapKind.Deferred, "The limit of units", 2, [])],
            Context = new ContextCounts(0, 0),
        },
        Links = new LinkCounts(1, 0, 0, 0),
        Usage = [],
        Context = [],
        Artifacts = [],
    };

    private static CommitSha Commit(char symbol) => CommitSha.Parse(new string(symbol, 40));

    private static EvidenceAnchor Anchor(string repository, string path, char commit) => new()
    {
        Repository = RepositoryId.Parse(repository),
        Commit = Commit(commit),
        Path = path,
        Symbol = "S",
        StartLine = 3,
        EndLine = 7,
        Sha256 = new string('0', 64),
    };
}
