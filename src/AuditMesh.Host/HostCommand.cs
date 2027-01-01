namespace Levante.AuditMesh.Host;

/// <summary>The commands of this program. Without one it runs the API.</summary>
internal static class HostCommand
{
    private const string Usage =
        """
        Commands:
          (none)                                   run the API, MCP and the work in the background
          worker                                   only take work
          validate <file>                          check settings
          discover <file> <workspace> <server>     show what an MCP server offers
          migrate                                  change the schema of the database
          adopt-storage                            accept the directory of this process as the one of the installation
          mcp-bridge ...                           run next to a client that starts its servers as processes
        """;

    /// <summary>A mistyped command or a forgotten file would otherwise start the whole server.</summary>
    /// <returns>What to print, or null when the arguments are fine.</returns>
    public static string? Problem(string[] arguments) => arguments switch
    {
        [] or ["worker"] or ["validate", _] or ["discover", _, _, _] or ["migrate"] or ["adopt-storage"] or ["mcp-bridge", ..] => null,
        // Values of the configuration, such as --urls=... or --urls ...
        [['-' or '/', ..], ..] => null,
        _ => $"Unknown command or wrong number of arguments.\n\n{Usage}",
    };
}
