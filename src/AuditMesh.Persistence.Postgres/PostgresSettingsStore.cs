using Levante.AuditMesh.Application.Settings;
using Levante.AuditMesh.Domain;
using Levante.AuditMesh.Domain.Workspaces;
using Microsoft.EntityFrameworkCore;

namespace Levante.AuditMesh.Persistence.Postgres;

internal sealed class PostgresSettingsStore(AuditMeshDbContext database, TimeProvider time) : ISettingsStore
{
    public Task<bool> ApplyAsync(WorkspaceSettings settings, CancellationToken ct) => database.InTransactionAsync(
        async token =>
        {
            await database.LockAsync($"settings/{settings.Id}", token);
            var hash = settings.Hash();
            var current = await database.Workspaces.FirstOrDefaultAsync(row => row.Id == settings.Id, token);
            if (current?.ConfigurationHash == hash)
            {
                return false;
            }

            var workspace = new Workspace
            {
                Id = settings.Id,
                Configuration = settings.ToJson(),
                ConfigurationHash = hash,
                UpdatedAt = time.GetUtcNow(),
            };
            database.Entry(workspace).State = current is null ? EntityState.Added : EntityState.Modified;

            var repositories = await database.Repositories.Where(row => row.Workspace == settings.Id).ToDictionaryAsync(static row => row.Id, token);
            var wanted = settings.Repositories.Select(static item => item.Id).ToHashSet();
            foreach (var id in wanted.Union(repositories.Keys))
            {
                database.Entry(new Repository { Workspace = settings.Id, Id = id, Active = wanted.Contains(id) }).State =
                    repositories.ContainsKey(id) ? EntityState.Modified : EntityState.Added;
            }

            var schedules = await database.Schedules.Where(row => row.Workspace == settings.Id).ToDictionaryAsync(static row => row.Id, token);
            foreach (var item in settings.Schedules)
            {
                var old = schedules.GetValueOrDefault(item.Id);
                database.Entry(new Schedule
                {
                    Workspace = settings.Id,
                    Id = item.Id,
                    // The file wins, also over a schedule an operator has created with the same id.
                    Origin = ScheduleOrigin.Settings,
                    Mode = item.Mode,
                    Group = item.Group,
                    Repositories = item.Repositories,
                    Cron = item.Cron,
                    TimeZone = item.TimeZone!,
                    Active = item.Enabled,
                    Paused = old?.Paused ?? false,
                    MissedAt = old?.MissedAt,
                    MissedCount = old?.MissedCount ?? 0,
                    MissedReason = old?.MissedReason,
                    Version = (old?.Version ?? 0) + 1,
                }).State = old is null ? EntityState.Added : EntityState.Modified;
                if (old is not null)
                {
                    database.Entry(database.Schedules.Local.Single(row => row.Id == item.Id)).Property(static row => row.Version).OriginalValue = old.Version;
                }
            }

            foreach (var old in schedules.Values.Where(row => settings.Schedules.All(item => item.Id != row.Id)))
            {
                // A schedule of an operator works as long as what it audits exists.
                var active = old.Origin == ScheduleOrigin.Operator && old.Repositories.All(wanted.Contains) && (old.Group is null || settings.Groups.Any(item => item.Id == old.Group));
                if (old.Active == active)
                {
                    continue;
                }

                database.Entry(old with { Active = active, Version = old.Version + 1 }).State = EntityState.Modified;
                database.Entry(database.Schedules.Local.Single(row => row.Id == old.Id)).Property(static row => row.Version).OriginalValue = old.Version;
            }

            await database.SaveAsync(token);
            return true;
        },
        ct);

    public Task DeactivateOthersAsync(IReadOnlyList<WorkspaceId> current, CancellationToken ct) => database.InTransactionAsync(
        async token =>
        {
            await database.Schedules.Where(row => !current.Contains(row.Workspace) && row.Active).ExecuteUpdateAsync(
                static row => row.SetProperty(static item => item.Active, false).SetProperty(static item => item.Version, static item => item.Version + 1), token);
            await database.Repositories.Where(row => !current.Contains(row.Workspace) && row.Active).ExecuteUpdateAsync(
                static row => row.SetProperty(static item => item.Active, false), token);
            // Without a hash the workspace is stored again when it returns.
            return await database.Workspaces.Where(row => !current.Contains(row.Id)).ExecuteUpdateAsync(
                static row => row.SetProperty(static item => item.ConfigurationHash, string.Empty), token);
        },
        ct);

    public async Task<IReadOnlyList<WorkspaceSettings>> ListCurrentAsync(CancellationToken ct) =>
        [.. (await database.Workspaces.Where(static row => row.ConfigurationHash != string.Empty).OrderBy(static row => row.Id).Select(static row => row.Configuration).ToListAsync(ct)).Select(WorkspaceSettings.FromJson)];

    public async Task<WorkspaceSettings?> FindAsync(WorkspaceId workspace, CancellationToken ct) =>
        await database.Workspaces.Where(row => row.Id == workspace).Select(static row => row.Configuration).FirstOrDefaultAsync(ct) is { } json
            ? WorkspaceSettings.FromJson(json)
            : null;
}
