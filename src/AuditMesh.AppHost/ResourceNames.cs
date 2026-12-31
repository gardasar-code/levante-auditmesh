namespace Levante.AuditMesh.AppHost;

/// <summary>Names of the resources, shared with the tests.</summary>
public static class ResourceNames
{
    public const string Postgres = "postgres";
    public const string Database = "auditmesh";
    public const string Migrations = "migrations";
    public const string Host = "host";
    public const string Portal = "portal";

    /// <summary>A synthetic MCP server with the schemas of the demo.</summary>
    public const string Schemas = "schemas";

    /// <summary>The generated token of the local administrator.</summary>
    public const string AccessToken = "access-token";

    /// <summary>The generated token of somebody who can only read.</summary>
    public const string ViewerToken = "viewer-token";
}
