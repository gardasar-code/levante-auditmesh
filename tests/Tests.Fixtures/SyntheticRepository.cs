using System.Diagnostics;
using System.Globalization;

namespace Levante.AuditMesh.Tests.Fixtures;

/// <summary>
/// Creates the git repositories of <c>repositories/</c>. A directory <c>NN-name</c> is one commit: its files are written over the
/// previous state. Author, dates and settings are fixed, so the commit ids are the same on every machine.
/// </summary>
public static class SyntheticRepository
{
    public const string Branch = "main";

    private static readonly DateTimeOffset FirstCommit = new(2026, 1, 5, 9, 0, 0, TimeSpan.Zero);

    public static string DataDirectory { get; } = Path.Combine(AppContext.BaseDirectory, "fixtures");

    /// <returns>Commit ids by the name of the commit.</returns>
    public static async Task<IReadOnlyDictionary<string, string>> CreateAsync(string repository, string target, CancellationToken ct)
    {
        Directory.CreateDirectory(target);
        await GitAsync(target, ct, "init", "--quiet", "--object-format=sha1", $"--initial-branch={Branch}", "--template=");
        var commits = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var step in Directory.EnumerateDirectories(Path.Combine(DataDirectory, "repositories", repository))
            .Order(StringComparer.Ordinal))
        {
            foreach (var file in Directory.EnumerateFiles(step, "*", SearchOption.AllDirectories))
            {
                var destination = Path.Combine(target, Path.GetRelativePath(step, file));
                Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
                // Not File.Copy: it keeps the old modification time, and git would miss a change that keeps the size.
                await File.WriteAllBytesAsync(destination, await File.ReadAllBytesAsync(file, ct), ct);
            }

            var name = Path.GetFileName(step)[3..];
            var date = FirstCommit.AddDays(commits.Count).ToUnixTimeSeconds().ToString(CultureInfo.InvariantCulture) + " +0000";
            await GitAsync(target, ct, "add", "--all");
            await RunAsync(target, ["commit", "--quiet", "--no-gpg-sign", "--no-verify", "-m", name], date, ct);
            commits.Add(name, (await GitAsync(target, ct, "rev-parse", "HEAD")).Trim());
        }

        return commits;
    }

    /// <summary>A separate copy of one commit, for tests that build it.</summary>
    public static async Task CheckoutAsync(string repository, string commit, string target, CancellationToken ct)
    {
        await GitAsync(Path.GetTempPath(), ct, "clone", "--quiet", "--no-checkout", repository, target);
        await GitAsync(target, ct, "checkout", "--quiet", "--detach", commit);
    }

    public static Task<string> GitAsync(string directory, CancellationToken ct, params string[] arguments) =>
        RunAsync(directory, arguments, null, ct);

    private static async Task<string> RunAsync(string directory, string[] arguments, string? date, CancellationToken ct)
    {
        var start = new ProcessStartInfo("git", arguments)
        {
            WorkingDirectory = directory,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };

        // Nothing from the machine: neither the user's settings nor a repository around the current directory.
        foreach (var name in start.Environment.Keys.Where(static key => key.StartsWith("GIT_", StringComparison.Ordinal)).ToList())
        {
            start.Environment.Remove(name);
        }

        start.Environment["GIT_CONFIG_NOSYSTEM"] = "1";
        start.Environment["GIT_CONFIG_GLOBAL"] = "/dev/null";
        foreach (var role in (string[])["AUTHOR", "COMMITTER"])
        {
            start.Environment[$"GIT_{role}_NAME"] = "Synthetic Author";
            start.Environment[$"GIT_{role}_EMAIL"] = "author@example.invalid";
            if (date is not null)
            {
                start.Environment[$"GIT_{role}_DATE"] = date;
            }
        }

        using var process = Process.Start(start)!;
        var error = process.StandardError.ReadToEndAsync(ct);
        var output = await process.StandardOutput.ReadToEndAsync(ct);
        await process.WaitForExitAsync(ct);
        return process.ExitCode == 0
            ? output
            : throw new InvalidOperationException($"git {arguments[0]} failed: {await error}");
    }
}
