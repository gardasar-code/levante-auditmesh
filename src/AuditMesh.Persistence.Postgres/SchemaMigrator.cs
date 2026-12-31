using Microsoft.EntityFrameworkCore;

namespace Levante.AuditMesh.Persistence.Postgres;

/// <summary>ADR-004: the schema is changed by a separate step, and the Host only checks it.</summary>
public sealed class SchemaMigrator(AuditMeshDbContext database)
{
    /// <summary>Two migrators at the same time wait for each other: EF Core takes a lock in the database.</summary>
    public Task ApplyAsync(CancellationToken ct) => database.Database.MigrateAsync(ct);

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
