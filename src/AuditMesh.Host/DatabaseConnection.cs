using Npgsql;

namespace Levante.AuditMesh.Host;

/// <summary>The connection string of the database. The password can stay in a file: variables of a container are visible to everybody who can inspect it.</summary>
internal static class DatabaseConnection
{
    public const string PasswordFileKey = "Database:PasswordFile";

    /// <returns>Empty when the database is not configured.</returns>
    public static string Read(IConfiguration configuration)
    {
        var connection = configuration.GetConnectionString(DatabaseHealthCheck.ConnectionName) ?? string.Empty;
        if (connection.Length == 0 || configuration[PasswordFileKey] is not { Length: > 0 } file)
        {
            return connection;
        }

        var password = File.ReadAllText(file).Trim();
        return password.Length == 0
            ? throw new InvalidOperationException($"{PasswordFileKey}: the file is empty.")
            : new NpgsqlConnectionStringBuilder(connection) { Password = password }.ConnectionString;
    }
}
