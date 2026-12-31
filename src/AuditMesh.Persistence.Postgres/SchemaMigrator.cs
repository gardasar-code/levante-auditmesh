using Microsoft.EntityFrameworkCore;

namespace Levante.AuditMesh.Persistence.Postgres;

/// <summary>ADR-004: the schema is changed by a separate step, and the Host only checks it.</summary>
public sealed class SchemaMigrator(AuditMeshDbContext database)
{
    /// <summary>
    /// Two migrators at the same time wait for each other. The lock of EF Core is not enough: it begins after the list of missing
    /// migrations was read. The lock belongs to the connection and ends with it.
    /// </summary>
    public async Task ApplyAsync(CancellationToken ct)
    {
        await database.Database.OpenConnectionAsync(ct);
        try
        {
            await database.Database.ExecuteSqlAsync($"SELECT pg_advisory_lock(hashtextextended('auditmesh/migrate', 0))", ct);
            await database.Database.MigrateAsync(ct);
        }
        finally
        {
            await database.Database.ExecuteSqlAsync($"SELECT pg_advisory_unlock_all()", CancellationToken.None);
            await database.Database.CloseConnectionAsync();
        }
    }

    /// <returns>Null when the schema is exactly the one this version was built for.</returns>
    public async Task<string?> FindProblemAsync(CancellationToken ct)
    {
        var known = database.Database.GetMigrations().ToList();
        var applied = (await database.Database.GetAppliedMigrationsAsync(ct)).ToList();
        return known.Except(applied).Any() ? "The database schema is older than this version. Run the migration."
            : applied.Except(known).Any() ? "The database schema is newer than this version."
            : null;
    }
}
