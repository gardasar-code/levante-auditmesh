using System.Linq.Expressions;
using System.Text;
using System.Text.Json;
using Levante.AuditMesh.Application;
using Levante.AuditMesh.Application.Access;
using Levante.AuditMesh.Application.Commands;
using Levante.AuditMesh.Application.Queries;
using Levante.AuditMesh.Application.Workers;
using Levante.AuditMesh.Domain;
using Levante.AuditMesh.Domain.Access;
using Levante.AuditMesh.Domain.Agents;
using Levante.AuditMesh.Domain.Alerts;
using Levante.AuditMesh.Domain.Findings;
using Levante.AuditMesh.Domain.Graph;
using Levante.AuditMesh.Domain.Publishing;
using Levante.AuditMesh.Domain.Repairs;
using Levante.AuditMesh.Domain.Runs;
using Levante.AuditMesh.Domain.Workspaces;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;

namespace Levante.AuditMesh.Persistence.Postgres;

/// <summary>Schema "auditmesh". The records are immutable, so nothing is tracked between two calls.</summary>
public sealed class AuditMeshDbContext(DbContextOptions<AuditMeshDbContext> options) : DbContext(options)
{
    public const string Schema = "auditmesh";
    public const string MigrationsTable = "migrations";

    public DbSet<Workspace> Workspaces => Set<Workspace>();

    public DbSet<Repository> Repositories => Set<Repository>();

    public DbSet<Schedule> Schedules => Set<Schedule>();

    public DbSet<ConnectionState> Connections => Set<ConnectionState>();

    public DbSet<AuditRun> Runs => Set<AuditRun>();

    public DbSet<RunSnapshot> Snapshots => Set<RunSnapshot>();

    public DbSet<AuditTask> Tasks => Set<AuditTask>();

    public DbSet<WorkerProcess> Workers => Set<WorkerProcess>();

    public DbSet<AlertPeriod> AlertPeriods => Set<AlertPeriod>();

    public DbSet<InstallationStorage> Storage => Set<InstallationStorage>();

    public DbSet<TaskAttempt> Attempts => Set<TaskAttempt>();

    public DbSet<AnalysisUnit> Units => Set<AnalysisUnit>();

    public DbSet<CoverageGap> Gaps => Set<CoverageGap>();

    public DbSet<ContextCall> ContextCalls => Set<ContextCall>();

    public DbSet<CodeFactsReference> CodeFacts => Set<CodeFactsReference>();

    public DbSet<AlertImport> AlertImports => Set<AlertImport>();

    public DbSet<AlertUse> AlertUses => Set<AlertUse>();

    public DbSet<GraphEdge> Edges => Set<GraphEdge>();

    public DbSet<AgentExecution> Executions => Set<AgentExecution>();

    public DbSet<ProviderState> ProviderStates => Set<ProviderState>();

    public DbSet<Candidate> Candidates => Set<Candidate>();

    public DbSet<Finding> Findings => Set<Finding>();

    public DbSet<FindingAlias> FindingAliases => Set<FindingAlias>();

    public DbSet<FindingOccurrence> FindingOccurrences => Set<FindingOccurrence>();

    public DbSet<FindingEvent> FindingEvents => Set<FindingEvent>();

    public DbSet<EvidenceArtifact> Artifacts => Set<EvidenceArtifact>();

    public DbSet<RunReportFile> Reports => Set<RunReportFile>();

    public DbSet<Publication> Publications => Set<Publication>();

    public DbSet<Delivery> Deliveries => Set<Delivery>();

    public DbSet<Patch> Patches => Set<Patch>();

    public DbSet<ExternalIssue> ExternalIssues => Set<ExternalIssue>();

    public DbSet<Notification> Notifications => Set<Notification>();

    public DbSet<NotificationTarget> NotificationTargets => Set<NotificationTarget>();

    public DbSet<ApprovalRequest> Approvals => Set<ApprovalRequest>();

    internal DbSet<ExecutedCommand> Commands => Set<ExecutedCommand>();

    internal DbSet<AuditLogRow> AuditLog => Set<AuditLogRow>();

    protected override void ConfigureConventions(ModelConfigurationBuilder configurationBuilder)
    {
        configurationBuilder.Properties<WorkspaceId>().HaveConversion<TextConverter<WorkspaceId>>();
        configurationBuilder.Properties<RepositoryId>().HaveConversion<TextConverter<RepositoryId>>();
        configurationBuilder.Properties<CommitSha>().HaveConversion<TextConverter<CommitSha>>();
        configurationBuilder.Properties<Enum>().HaveConversion<string>();
    }

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.HasDefaultSchema(Schema);

        modelBuilder.Entity<Workspace>(static entity =>
        {
            entity.ToTable("workspaces");
            entity.Property(static row => row.Configuration).HasColumnType("jsonb");
        });
        modelBuilder.Entity<Repository>(static entity =>
        {
            entity.ToTable("repositories").HasKey(static row => new { row.Workspace, row.Id });
            entity.HasOne<Workspace>().WithMany().HasForeignKey(static row => row.Workspace).OnDelete(DeleteBehavior.Restrict);
        });
        modelBuilder.Entity<Schedule>(static entity =>
        {
            entity.ToTable("schedules").HasKey(static row => new { row.Workspace, row.Id });
            entity.HasOne<Workspace>().WithMany().HasForeignKey(static row => row.Workspace).OnDelete(DeleteBehavior.Restrict);
            entity.Property(static row => row.Version).IsConcurrencyToken();
            RepositoryList(entity.PrimitiveCollection(static row => row.Repositories));
        });
        modelBuilder.Entity<ConnectionState>(static entity =>
        {
            entity.ToTable("connections").HasKey(static row => new { row.Workspace, row.Server });
            entity.HasOne<Workspace>().WithMany().HasForeignKey(static row => row.Workspace).OnDelete(DeleteBehavior.Restrict);
            entity.Property(static row => row.Version).IsConcurrencyToken();
        });

        modelBuilder.Entity<AuditRun>(static entity =>
        {
            entity.ToTable("runs");
            entity.HasOne<Workspace>().WithMany().HasForeignKey(static row => row.Workspace).OnDelete(DeleteBehavior.Restrict);
            entity.HasIndex(static row => new { row.Workspace, row.TriggerKey }).IsUnique();
            entity.HasIndex(static row => new { row.Workspace, row.CreatedAt });
            entity.Property(static row => row.Configuration).HasColumnType("jsonb");
            entity.Property(static row => row.Version).IsConcurrencyToken();
            RepositoryList(entity.PrimitiveCollection(static row => row.Repositories));
        });
        modelBuilder.Entity<RunSnapshot>(static entity =>
        {
            entity.ToTable("run_snapshots").HasKey(static row => new { row.RunId, row.Repository });
            entity.HasOne<AuditRun>().WithMany().HasForeignKey(static row => row.RunId);
        });
        modelBuilder.Entity<AuditTask>(static entity =>
        {
            entity.ToTable("tasks", static table => table.HasCheckConstraint(
                "ck_tasks_lease", "(status = 'Leased') = (lease_owner IS NOT NULL AND lease_expires_at IS NOT NULL)"));
            entity.HasOne<AuditRun>().WithMany().HasForeignKey(static row => row.RunId);
            entity.HasIndex(static row => new { row.RunId, row.Stage, row.Key }).IsUnique();
            entity.HasIndex(static row => row.AvailableAt).HasFilter("status IN ('Pending', 'Leased')");
            // The order of stages matters in queries.
            entity.Property(static row => row.Stage).HasConversion<int>();
            entity.Property(static row => row.Input).HasColumnType("jsonb");
            entity.Property(static row => row.Result).HasColumnType("jsonb");
        });
        modelBuilder.Entity<TaskAttempt>(static entity =>
        {
            entity.ToTable("task_attempts").HasKey(static row => new { row.TaskId, row.Fencing });
            entity.HasOne<AuditTask>().WithMany().HasForeignKey(static row => row.TaskId);
        });

        modelBuilder.Entity<WorkerProcess>(static entity => entity.ToTable("workers").ComplexProperty(static row => row.Cache));
        modelBuilder.Entity<AlertPeriod>(static entity =>
        {
            entity.ToTable("alert_periods").HasKey(static row => new { row.Alert, row.BeganAt });
            entity.HasIndex(static row => row.Alert).IsUnique().HasFilter("ended_at IS NULL");
        });
        modelBuilder.Entity<InstallationStorage>(static entity =>
        {
            entity.ToTable("storage", static table => table.HasCheckConstraint("ck_storage_only", "id = 1"));
            entity.Property(static row => row.Id).ValueGeneratedNever();
        });

        modelBuilder.Entity<AnalysisUnit>(static entity =>
        {
            entity.ToTable("analysis_units").HasKey(static row => new { row.RunId, row.Key });
            entity.HasOne<AuditRun>().WithMany().HasForeignKey(static row => row.RunId);
            entity.HasIndex(static row => new { row.Repository, row.ContentHash }).HasFilter("status = 'Checked'");
        });
        modelBuilder.Entity<CoverageGap>(static entity =>
        {
            entity.ToTable("coverage_gaps").HasKey(static row => new { row.RunId, row.Repository, row.Kind, row.Reason });
            entity.HasOne<AuditRun>().WithMany().HasForeignKey(static row => row.RunId);
        });

        modelBuilder.Entity<GraphEdge>(static entity =>
        {
            entity.ToTable("graph_edges").HasKey(static row => new { row.RunId, row.Key });
            entity.HasOne<AuditRun>().WithMany().HasForeignKey(static row => row.RunId);
            foreach (var places in (Expression<Func<GraphEdge, IReadOnlyList<GraphPlace>>>[])[static row => row.ConsumerPlaces, static row => row.ProviderPlaces])
            {
                entity.Property(places).HasColumnType("jsonb").HasConversion(
                    static list => JsonSerializer.Serialize(list, AuditMeshJson.Options),
                    static json => JsonSerializer.Deserialize<IReadOnlyList<GraphPlace>>(json, AuditMeshJson.Options)!,
                    new ValueComparer<IReadOnlyList<GraphPlace>>(static (left, right) => left!.SequenceEqual(right!), static list => list.Count, static list => list));
            }
            entity.Ignore(static row => row.Compatibility);
            entity.Property(static row => row.Comparisons).HasColumnType("jsonb").HasDefaultValueSql("'[]'").HasConversion(
                static list => JsonSerializer.Serialize(list, AuditMeshJson.Options),
                static json => JsonSerializer.Deserialize<IReadOnlyList<ContractComparison>>(json, AuditMeshJson.Options)!,
                new ValueComparer<IReadOnlyList<ContractComparison>>(static (left, right) => ReferenceEquals(left, right), static list => list.Count, static list => list));
        });

        modelBuilder.Entity<ContextCall>(static entity =>
        {
            entity.ToTable("context_calls");
            entity.HasOne<AuditRun>().WithMany().HasForeignKey(static row => row.RunId);
            entity.Property(static row => row.Arguments).HasColumnType("jsonb");
        });

        modelBuilder.Entity<CodeFactsReference>(static entity =>
        {
            entity.ToTable("code_facts").HasKey(static row => new { row.RunId, row.Repository, row.Language, row.Module });
            entity.HasOne<AuditRun>().WithMany().HasForeignKey(static row => row.RunId);
            entity.HasIndex(static row => new { row.Workspace, row.Repository, row.InputHash });
        });

        modelBuilder.Entity<AlertImport>(static entity =>
        {
            entity.ToTable("alert_imports");
            entity.HasOne<Workspace>().WithMany().HasForeignKey(static row => row.Workspace).OnDelete(DeleteBehavior.Restrict);
            entity.HasIndex(static row => new { row.Workspace, row.Repository, row.Source, row.Tool });
        });
        modelBuilder.Entity<AlertUse>(static entity =>
        {
            entity.ToTable("alert_uses").HasKey(static row => new { row.RunId, row.Repository, row.Source, row.Tool });
            entity.HasOne<AuditRun>().WithMany().HasForeignKey(static row => row.RunId);
        });

        modelBuilder.Entity<RunReportFile>(static entity =>
        {
            entity.ToTable("run_reports").HasKey(static row => new { row.RunId, row.Format });
            entity.HasOne<AuditRun>().WithMany().HasForeignKey(static row => row.RunId);
        });

        modelBuilder.Entity<AgentExecution>(static entity =>
        {
            entity.ToTable("agent_executions");
            entity.HasOne<AuditRun>().WithMany().HasForeignKey(static row => row.RunId);
            entity.HasIndex(static row => new { row.Provider, row.StartedAt });
        });
        modelBuilder.Entity<ProviderState>(static entity => entity.ToTable("provider_states").HasKey(static row => row.Provider));
        modelBuilder.Entity<Candidate>(static entity =>
        {
            entity.ToTable("candidates");
            entity.HasOne<AuditRun>().WithMany().HasForeignKey(static row => row.RunId);
            entity.Property(static row => row.Details).HasColumnType("jsonb");
            entity.Property(static row => row.Verification).HasColumnType("jsonb");
        });

        modelBuilder.Entity<Finding>(static entity =>
        {
            entity.ToTable("findings");
            entity.HasOne<Workspace>().WithMany().HasForeignKey(static row => row.Workspace).OnDelete(DeleteBehavior.Restrict);
            entity.HasIndex(static row => new { row.Workspace, row.Fingerprint }).IsUnique();
            entity.HasIndex(static row => new { row.Workspace, row.Status });
            entity.Property(static row => row.Version).IsConcurrencyToken();
            RepositoryList(entity.PrimitiveCollection(static row => row.Repositories));
        });
        modelBuilder.Entity<FindingAlias>(static entity =>
        {
            entity.ToTable("finding_aliases").HasKey(static row => new { row.Workspace, row.Fingerprint });
            entity.HasOne<Finding>().WithMany().HasForeignKey(static row => row.FindingId);
        });
        modelBuilder.Entity<FindingOccurrence>(static entity =>
        {
            entity.ToTable("finding_occurrences").HasKey(static row => new { row.FindingId, row.RunId });
            entity.HasOne<Finding>().WithMany().HasForeignKey(static row => row.FindingId);
            entity.HasOne<AuditRun>().WithMany().HasForeignKey(static row => row.RunId);
            entity.Property(static row => row.Details).HasColumnType("jsonb");
        });
        modelBuilder.Entity<FindingEvent>(static entity =>
        {
            entity.ToTable("finding_events").HasKey(static row => new { row.FindingId, row.Version });
            entity.HasOne<Finding>().WithMany().HasForeignKey(static row => row.FindingId);
            entity.HasOne<AuditRun>().WithMany().HasForeignKey(static row => row.RunId);
        });
        modelBuilder.Entity<EvidenceArtifact>(static entity =>
        {
            entity.ToTable("artifacts").HasKey(static row => new { row.Workspace, row.Sha256 });
            entity.HasOne<Workspace>().WithMany().HasForeignKey(static row => row.Workspace).OnDelete(DeleteBehavior.Restrict);
            entity.HasIndex(static row => row.ExpiresAt);
            RepositoryList(entity.PrimitiveCollection(static row => row.Repositories));
        });

        modelBuilder.Entity<Publication>(static entity =>
        {
            entity.ToTable("publications");
            entity.HasOne<Workspace>().WithMany().HasForeignKey(static row => row.Workspace).OnDelete(DeleteBehavior.Restrict);
            entity.Property(static row => row.Content).HasColumnType("jsonb");
            RepositoryList(entity.PrimitiveCollection(static row => row.Repositories));
        });
        modelBuilder.Entity<Delivery>(static entity =>
        {
            entity.ToTable("deliveries");
            entity.HasOne<Publication>().WithMany().HasForeignKey(static row => row.PublicationId);
            entity.HasOne<Finding>().WithMany().HasForeignKey(static row => row.FindingId);
            // Two deliveries of one finding at the same time could write two issues.
            entity.HasIndex(static row => new { row.Destination, row.FindingId }).IsUnique().HasFilter("status IN ('Pending', 'Sending')");
            entity.HasIndex(static row => row.AvailableAt).HasFilter("status IN ('Pending', 'Sending')");
            entity.Property(static row => row.Content).HasColumnType("jsonb");
        });
        modelBuilder.Entity<ExternalIssue>(static entity =>
        {
            entity.ToTable("external_issues").HasKey(static row => new { row.Workspace, row.Destination, row.FindingId });
            entity.HasOne<Finding>().WithMany().HasForeignKey(static row => row.FindingId);
        });

        modelBuilder.Entity<Patch>(static entity =>
        {
            entity.ToTable("patches");
            entity.HasOne<Workspace>().WithMany().HasForeignKey(static row => row.Workspace).OnDelete(DeleteBehavior.Restrict);
            entity.HasOne<Finding>().WithMany().HasForeignKey(static row => row.FindingId);
            entity.HasOne<AuditRun>().WithMany().HasForeignKey(static row => row.RunId);
            entity.HasIndex(static row => row.AvailableAt).HasFilter("status IN ('Approved', 'Withdrawing')");
            entity.Ignore(static row => row.Branch);
        });

        modelBuilder.Entity<Notification>(static entity =>
        {
            entity.ToTable("notifications");
            entity.HasOne<Workspace>().WithMany().HasForeignKey(static row => row.Workspace).OnDelete(DeleteBehavior.Restrict);
            entity.HasIndex(static row => new { row.Workspace, row.Target, row.Event, row.SubjectId, row.SubjectVersion }).IsUnique();
            entity.HasIndex(static row => row.AvailableAt).HasFilter("status IN ('Pending', 'Sending')");
        });
        modelBuilder.Entity<NotificationTarget>(static entity =>
        {
            entity.ToTable("notification_targets").HasKey(static row => new { row.Workspace, row.Id });
            entity.HasOne<Workspace>().WithMany().HasForeignKey(static row => row.Workspace).OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<ApprovalRequest>(static entity =>
        {
            entity.ToTable("approvals");
            entity.HasOne<Workspace>().WithMany().HasForeignKey(static row => row.Workspace).OnDelete(DeleteBehavior.Restrict);
            entity.HasIndex(static row => new { row.Requester, row.Command, row.IdempotencyKey }).IsUnique();
            entity.Property(static row => row.Content).HasColumnType("jsonb");
        });
        modelBuilder.Entity<ExecutedCommand>(static entity =>
        {
            entity.ToTable("commands").HasKey(static row => new { row.Actor, row.Command, row.IdempotencyKey });
            entity.Property(static row => row.Result).HasColumnType("jsonb");
        });
        modelBuilder.Entity<AuditLogRow>(static entity =>
        {
            entity.ToTable("audit_log");
            entity.Property(static row => row.Id).UseIdentityAlwaysColumn();
            entity.HasIndex(static row => row.At);
        });

        foreach (var entity in modelBuilder.Model.GetEntityTypes())
        {
            foreach (var property in entity.GetProperties())
            {
                property.SetColumnName(SnakeCase(property.Name));
            }

            foreach (var part in entity.GetComplexProperties())
            {
                foreach (var property in part.ComplexType.GetProperties())
                {
                    property.SetColumnName($"{SnakeCase(part.Name)}_{SnakeCase(property.Name)}");
                }
            }
        }
    }

    private static void RepositoryList(PrimitiveCollectionBuilder<IReadOnlyList<RepositoryId>> list) =>
        list.ElementType().HasConversion<TextConverter<RepositoryId>>();

    private static string SnakeCase(string name)
    {
        var result = new StringBuilder(name.Length + 4);
        foreach (var symbol in name)
        {
            if (char.IsAsciiLetterUpper(symbol) && result.Length > 0)
            {
                result.Append('_');
            }

            result.Append(char.ToLowerInvariant(symbol));
        }

        return result.ToString();
    }

    private sealed class TextConverter<T>() : ValueConverter<T, string>(static id => id.Value, static text => Parse<T>(text))
        where T : struct, ITextValue<T>;

    private static T Parse<T>(string text)
        where T : struct, ITextValue<T> => T.Parse(text);
}

/// <summary>A command that was executed and the answer it got.</summary>
internal sealed record ExecutedCommand
{
    public required string Actor { get; init; }

    public required string Command { get; init; }

    public required string IdempotencyKey { get; init; }

    public required string ContentHash { get; init; }

    public required string Result { get; init; }

    public required DateTimeOffset At { get; init; }
}

internal sealed record AuditLogRow
{
    public long Id { get; init; }

    public required DateTimeOffset At { get; init; }

    public required string Actor { get; init; }

    public required AccessChannel Channel { get; init; }

    public required string Command { get; init; }

    public required string Subject { get; init; }

    public required AuditOutcome Outcome { get; init; }

    public string? Detail { get; init; }

    public Guid? Reference { get; init; }
}
