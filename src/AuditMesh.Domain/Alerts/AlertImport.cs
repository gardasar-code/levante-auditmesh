namespace Levante.AuditMesh.Domain.Alerts;

public enum AlertImportStatus
{
    Accepted,

    /// <summary>Nothing of it is used. <see cref="AlertImport.Reason"/> says why.</summary>
    Rejected,
}

/// <summary>What one static analysis tool said about one commit, as somebody uploaded it. Refused uploads are kept as rows too.</summary>
public sealed record AlertImport
{
    public required Guid Id { get; init; }

    public required WorkspaceId Workspace { get; init; }

    public required RepositoryId Repository { get; init; }

    /// <summary>Id of the source, as the caller named it.</summary>
    public required string Source { get; init; }

    public required CommitSha Commit { get; init; }

    /// <summary>Null: the file could not be read that far.</summary>
    public string? Tool { get; init; }

    public string? ToolVersion { get; init; }

    public required AlertImportStatus Status { get; init; }

    public string? Reason { get; init; }

    /// <summary>All results of the tool. The next four are its parts.</summary>
    public int Total { get; init; }

    public int Kept { get; init; }

    public int Duplicates { get; init; }

    /// <summary>The tool itself says that it is not a problem: suppressed, gone or only information.</summary>
    public int Ignored { get; init; }

    /// <summary>Without a rule, a text or lines in the repository.</summary>
    public int Unusable { get; init; }

    /// <summary>Hash of the uploaded file. The file itself is not stored.</summary>
    public required string ContentHash { get; init; }

    /// <summary>The stored alerts. Null: there are none.</summary>
    public string? Sha256 { get; init; }

    public required string CreatedBy { get; init; }

    public required DateTimeOffset CreatedAt { get; init; }
}

/// <summary>What a run did with the alerts of one tool for one repository.</summary>
public sealed record AlertUse
{
    public required Guid RunId { get; init; }

    public required RepositoryId Repository { get; init; }

    public required string Source { get; init; }

    public required string Tool { get; init; }

    public string? ToolVersion { get; init; }

    /// <summary>Null: nothing was uploaded.</summary>
    public Guid? ImportId { get; init; }

    public CommitSha? Commit { get; init; }

    /// <summary>Shown to the agents.</summary>
    public int Current { get; init; }

    /// <summary>The file has changed since, so the lines mean something else.</summary>
    public int Stale { get; init; }

    /// <summary>In files that are not analyzed.</summary>
    public int Outside { get; init; }

    /// <summary>Another source has said the same.</summary>
    public int Duplicates { get; init; }

    /// <summary>Current ones at the place of a finding of the run. Null until the run has ended.</summary>
    public int? Matched { get; init; }

    /// <summary>Why alerts are missing.</summary>
    public string? Reason { get; init; }

    /// <summary>The current alerts of the repository, of all its tools. Null: there are none.</summary>
    public string? Sha256 { get; init; }
}
