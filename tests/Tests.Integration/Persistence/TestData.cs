using Levante.AuditMesh.Domain;
using Levante.AuditMesh.Domain.Findings;
using Levante.AuditMesh.Domain.Runs;
using Levante.AuditMesh.Domain.Workspaces;

namespace Levante.AuditMesh.Tests.Integration.Persistence;

internal static class TestData
{
    public static readonly WorkspaceId Shop = WorkspaceId.Parse("shop");

    /// <summary>PostgreSQL keeps microseconds.</summary>
    public static readonly DateTimeOffset Now = new(2026, 3, 1, 10, 0, 0, TimeSpan.Zero);

    public static Workspace Workspace() => new() { Id = Shop, Configuration = "{}", ConfigurationHash = "hash", UpdatedAt = Now };

    public static AuditRun Run(string key = "manual/1") => new()
    {
        Id = Guid.CreateVersion7(),
        Workspace = Shop,
        Repositories = [RepositoryId.Parse("api"), RepositoryId.Parse("web")],
        Mode = RunMode.Full,
        Trigger = RunTrigger.Manual,
        TriggerKey = key,
        RequestedBy = "tester",
        Configuration = "{}",
        ConfigurationHash = "hash",
        CreatedAt = Now,
    };

    public static Finding Finding(string fingerprint = "f1") => new()
    {
        Id = Guid.CreateVersion7(),
        Workspace = Shop,
        Fingerprint = fingerprint,
        Repositories = [RepositoryId.Parse("api")],
        Rule = "reliability.lost-update",
        Title = "The last item can be sold twice",
        Severity = Severity.High,
        Confidence = Confidence.High,
        FirstObservedAt = Now,
        LastObservedAt = Now,
        LastVerifiedAt = Now,
    };
}
