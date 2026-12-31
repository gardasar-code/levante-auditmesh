using System.Data;
using Levante.AuditMesh.Application.Commands;
using Microsoft.EntityFrameworkCore;

namespace Levante.AuditMesh.Persistence.Postgres;

internal static class DatabaseExtensions
{
    /// <summary>Joins the transaction of the caller or opens its own.</summary>
    public static async Task<T> InTransactionAsync<T>(
        this AuditMeshDbContext database, Func<CancellationToken, Task<T>> work, CancellationToken ct)
    {
        if (database.Database.CurrentTransaction is not null)
        {
            return await work(ct);
        }

        await using var transaction = await database.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted, ct);
        var result = await work(ct);
        await transaction.CommitAsync(ct);
        return result;
    }

    /// <summary>Callers with the same name wait for each other until the end of the transaction.</summary>
    public static Task LockAsync(this AuditMeshDbContext database, string name, CancellationToken ct) =>
        database.Database.ExecuteSqlAsync($"SELECT pg_advisory_xact_lock(hashtextextended({name}, 0))", ct);

    /// <summary>
    /// The last migration is the one this version knows. Asked again before every piece of work: an upgrade can change the schema while an
    /// old process still runs.
    /// </summary>
    public static async Task<bool> IsCurrentAsync(this AuditMeshDbContext database, CancellationToken ct) =>
        await database.Database.SqlQuery<string>($"SELECT max(\"MigrationId\") AS \"Value\" FROM auditmesh.migrations").SingleAsync(ct) == database.Database.GetMigrations().Last();

    /// <summary>Writes and forgets: the next read comes from the database.</summary>
    public static async Task SaveAsync(this AuditMeshDbContext database, CancellationToken ct)
    {
        try
        {
            await database.SaveChangesAsync(ct);
        }
        finally
        {
            database.ChangeTracker.Clear();
        }
    }

    /// <summary>Saves a changed copy whose version is one higher than the stored one.</summary>
    public static async Task UpdateVersionedAsync<T>(this AuditMeshDbContext database, T changed, long version, CancellationToken ct)
        where T : class
    {
        var entry = database.Update(changed);
        entry.Property("Version").OriginalValue = version - 1;
        try
        {
            await database.SaveAsync(ct);
        }
        catch (DbUpdateConcurrencyException exception)
        {
            var stored = await exception.Entries[0].GetDatabaseValuesAsync(ct);
            throw new VersionConflictException(version - 1, stored?.GetValue<long>("Version") ?? 0);
        }
    }
}
