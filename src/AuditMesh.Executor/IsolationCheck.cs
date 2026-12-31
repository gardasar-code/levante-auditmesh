using System.Globalization;

namespace Levante.AuditMesh.Executor;

/// <summary>
/// Runs inside a container that is made exactly like a sandbox and looks what is really possible there. An engine that ignores an option
/// of a container does not report it, so the settings alone prove nothing.
/// </summary>
internal static class IsolationCheck
{
    public const string File = "check.txt";

    private const string InputDirectory = "input";

    public static int Run()
    {
        var problems = Problems("/").ToList();
        problems.ForEach(Console.WriteLine);
        return problems.Count == 0 ? 0 : 1;
    }

    /// <param name="root">Root of the file system, another one in tests.</param>
    internal static IEnumerable<string> Problems(string root)
    {
        var status = Read(root, "proc/self/status").Split('\n').Select(static line => line.Split(':', 2)).Where(static parts => parts.Length == 2)
            .ToDictionary(static parts => parts[0], static parts => parts[1].Trim());
        if (status.GetValueOrDefault("Uid")?.Split('\t') is not { Length: 4 } users || users.Contains("0"))
        {
            yield return "The process runs as root.";
        }

        if (!((string[])["CapEff", "CapPrm", "CapInh", "CapBnd", "CapAmb"]).All(name => status.GetValueOrDefault(name)?.All(static digit => digit == '0') == true))
        {
            yield return "The process has capabilities.";
        }

        if (status.GetValueOrDefault("NoNewPrivs") != "1")
        {
            yield return "The process can gain privileges.";
        }

        if (status.GetValueOrDefault("Seccomp") != "2")
        {
            yield return "System calls are not filtered.";
        }

        foreach (var (file, limited) in ((string, Func<string, bool>)[])[
            ("memory.max", IsNumber), ("memory.swap.max", static value => value == "0"), ("pids.max", IsNumber), ("cpu.max", static value => IsNumber(value.Split(' ')[0]))])
        {
            if (!limited(Read(root, $"sys/fs/cgroup/{file}").Trim()))
            {
                yield return $"There is no limit in {file}.";
            }
        }

        if (Read(root, $"{InputDirectory}/{File}").Length == 0)
        {
            yield return "The input is not readable.";
        }

        // Rights of files would hide a writable file system from an ordinary user. Column 5 is the place, column 6 its options.
        var mounts = Read(root, "proc/self/mountinfo").Split('\n').Select(static line => line.Split(' ')).Where(static columns => columns.Length > 6)
            .ToLookup(static columns => columns[4], static columns => columns[5].Split(','));
        foreach (var place in (string[])["/", $"/{InputDirectory}", "/sys/fs/cgroup"])
        {
            if (!mounts.Contains(place) || mounts[place].Any(static options => !options.Contains("ro")))
            {
                yield return $"{place} is writable.";
            }
        }

        if (((string[])["var/run/docker.sock", "run/docker.sock", "run/containerd/containerd.sock"]).Any(path => Path.Exists(Path.Combine(root, path))))
        {
            yield return "The socket of the container engine is visible.";
        }

        // Columns of the kernel: interface, destination, gateway. Only the own network may be reachable.
        var routes = Read(root, "proc/net/route").Split('\n');
        if (routes.Length < 2 || routes.Skip(1).Select(static line => line.Split('\t')).Any(static columns => columns.Length > 2 && (columns[1] == "00000000" || columns[2] != "00000000")))
        {
            yield return "There is a route to other networks.";
        }

        // Destination, its prefix, source, its prefix, next hop, ..., interface. "lo" holds the refusing default route.
        if (Read(root, "proc/net/ipv6_route").Split('\n').Select(static line => line.Split(' ', StringSplitOptions.RemoveEmptyEntries))
            .Any(static columns => columns.Length == 10 && columns[9] != "lo" && (columns[1] == "00" || columns[4].Any(static digit => digit != '0'))))
        {
            yield return "There is a route to other networks over IPv6.";
        }
    }

    private static bool IsNumber(string value) => long.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out _);

    private static string Read(string root, string path)
    {
        try
        {
            return System.IO.File.ReadAllText(Path.Combine(root, path));
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // An absent file fails the check that needed it.
            return string.Empty;
        }
    }
}
