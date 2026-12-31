using System.Security.Cryptography;
using Levante.AuditMesh.Application.Access;
using Levante.AuditMesh.Application.Artifacts;
using Levante.AuditMesh.Application.Commands;
using Levante.AuditMesh.Application.Queries;
using Levante.AuditMesh.Application.Settings;
using Levante.AuditMesh.Domain;
using Levante.AuditMesh.Domain.Access;
using Levante.AuditMesh.Domain.Alerts;
using Levante.AuditMesh.Domain.Findings;

namespace Levante.AuditMesh.Application.Alerts;

/// <summary>Takes the result of a static analysis tool. Nothing is run and no audit is started.</summary>
public sealed record ImportAlerts : ICommand
{
    public static string Name => "alerts.import";

    public required string IdempotencyKey { get; init; }

    public required WorkspaceId Workspace { get; init; }

    /// <summary>Id in the settings.</summary>
    public required string Source { get; init; }

    public required RepositoryId Repository { get; init; }

    /// <summary>What the tool has looked at.</summary>
    public required CommitSha Commit { get; init; }

    /// <summary>Directory of the checkout, for tools that write absolute paths.</summary>
    public string? Root { get; init; }

    /// <summary>SHA-256 of the file.</summary>
    public required string ContentHash { get; init; }

    public string Subject => $"{Workspace}/{Repository}/{Source}";

    public void Authorize(AccessContext access) => access.Demand(AccessRight.ManageRuns, Workspace, [Repository]);
}

public sealed record AlertImportView
{
    public required Guid Id { get; init; }

    public required RepositoryId Repository { get; init; }

    public required string Source { get; init; }

    public required CommitSha Commit { get; init; }

    public required string? Tool { get; init; }

    public required string? ToolVersion { get; init; }

    public required AlertImportStatus Status { get; init; }

    /// <summary>Why nothing of it is used.</summary>
    public required string? Reason { get; init; }

    /// <summary>All results: kept, duplicates, ignored and unusable ones.</summary>
    public required int Total { get; init; }

    public required int Kept { get; init; }

    public required int Duplicates { get; init; }

    /// <summary>The tool itself says that it is not a problem.</summary>
    public required int Ignored { get; init; }

    /// <summary>Without a rule, a text or lines in the repository.</summary>
    public required int Unusable { get; init; }

    public required string CreatedBy { get; init; }

    public required DateTimeOffset CreatedAt { get; init; }

    public static AlertImportView From(AlertImport item) => new()
    {
        Id = item.Id,
        Repository = item.Repository,
        Source = item.Source,
        Commit = item.Commit,
        Tool = item.Tool,
        ToolVersion = item.ToolVersion,
        Status = item.Status,
        Reason = item.Reason,
        Total = item.Total,
        Kept = item.Kept,
        Duplicates = item.Duplicates,
        Ignored = item.Ignored,
        Unusable = item.Unusable,
        CreatedBy = item.CreatedBy,
        CreatedAt = item.CreatedAt,
    };
}

/// <param name="Imports">One for each tool in the file.</param>
public sealed record AlertImportResult(IReadOnlyList<AlertImportView> Imports);

/// <summary>Alerts of static analysis tools (ADR-032). They come from outside and wait for the next audit.</summary>
public sealed class AlertImports(CommandExecutor executor, ISettingsStore settings, IAlertStore store, IArtifactStore artifacts, ArtifactService files, TimeProvider time)
{
    public const int MaxBytes = 10 * 1024 * 1024;

    private const int MaxRoot = 500;

    /// <param name="access">The caller.</param>
    /// <param name="command">Its content hash is computed here.</param>
    /// <param name="content">The file.</param>
    /// <param name="ct">Cancellation.</param>
    public Task<AlertImportResult> ImportAsync(AccessContext access, ImportAlerts command, ReadOnlyMemory<byte> content, CancellationToken ct) => executor.ExecuteAsync(
        access,
        command with { ContentHash = Convert.ToHexStringLower(SHA256.HashData(content.Span)) },
        async (request, token) =>
        {
            var current = await settings.FindAsync(request.Workspace, token) ?? throw new ObjectNotFoundException();
            if (current.Repositories.All(item => item.Id != request.Repository))
            {
                throw new ObjectNotFoundException();
            }

            // The name is stored even when the settings do not have it.
            if (!WorkspaceId.TryParse(request.Source, out _) || request.Root is { Length: 0 or > MaxRoot })
            {
                throw new InvalidCommandException($"A source has lowercase letters, digits and hyphens. A root has 1 to {MaxRoot} characters.");
            }

            List<AlertImport> imports = [];
            if (current.AlertSources.FirstOrDefault(item => item.Id == request.Source) is not { Enabled: true } source || !source.Repositories.Contains(request.Repository))
            {
                imports.Add(Create(request, access) with { Reason = "The settings have no such source for this repository, or it is switched off." });
            }
            else
            {
                var (runs, problem) = SarifReader.Read(content, request.Commit, request.Root);
                if (problem is not null)
                {
                    imports.Add(Create(request, access) with { Reason = problem });
                }

                foreach (var run in runs)
                {
                    imports.Add(await ReadAsync(Create(request, access), run, source, token));
                }
            }

            await store.AddAsync(imports, token);
            return new AlertImportResult([.. imports.Select(AlertImportView.From)]);
        },
        ct);

    public async Task<Page<AlertImportView>> ListAsync(AccessContext access, WorkspaceId workspace, PageRequest page, CancellationToken ct)
    {
        access.Demand(AccessRight.Read, workspace);
        return page.Cut(await store.ListAsync(workspace, access.VisibleRepositories(workspace), page, ct), static item => item.Id.ToString()).Select(AlertImportView.From);
    }

    private async Task<AlertImport> ReadAsync(AlertImport import, SarifRun run, AlertSourceSettings source, CancellationToken ct)
    {
        import = import with { Tool = run.Tool, ToolVersion = run.Version, Total = run.Total };
        if (run.Problem is not null)
        {
            return import with { Reason = run.Problem };
        }

        if (!source.Tools.Contains(run.Tool!))
        {
            return import with { Reason = "The settings do not approve this tool." };
        }

        string? sha256 = null;
        if (run.Alerts.Count > 0)
        {
            var set = new AlertSet { SchemaVersion = AlertSet.CurrentVersion, Repository = import.Repository, Alerts = run.Alerts };
            var artifact = await files.SaveAsync(import.Workspace, [import.Repository], AlertSet.MediaType, Sensitivity.Source, set.Write(), ct);
            await artifacts.AddAsync(artifact, ct);
            sha256 = artifact.Sha256;
        }

        return import with
        {
            Status = AlertImportStatus.Accepted,
            Kept = run.Alerts.Count,
            Duplicates = run.Duplicates,
            Ignored = run.Ignored,
            Unusable = run.Unusable,
            Sha256 = sha256,
        };
    }

    private AlertImport Create(ImportAlerts request, AccessContext access) => new()
    {
        Id = Guid.CreateVersion7(),
        Workspace = request.Workspace,
        Repository = request.Repository,
        Source = request.Source,
        Commit = request.Commit,
        Status = AlertImportStatus.Rejected,
        ContentHash = request.ContentHash,
        CreatedBy = access.Actor,
        CreatedAt = time.GetUtcNow(),
    };
}
