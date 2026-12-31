namespace Levante.AuditMesh.Domain.Runs;

public enum ReportFormat
{
    Json,
    Markdown,

    /// <summary>SARIF 2.1.0.</summary>
    Sarif,
}

/// <summary>A report of a run. The content is an artifact.</summary>
public sealed record RunReportFile
{
    public required Guid RunId { get; init; }

    public required ReportFormat Format { get; init; }

    public required string Sha256 { get; init; }
}
