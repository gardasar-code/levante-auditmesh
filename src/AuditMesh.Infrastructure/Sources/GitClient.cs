using System.Diagnostics;
using System.Text;
using Levante.AuditMesh.Application.Security;
using Levante.AuditMesh.Application.Sources;

namespace Levante.AuditMesh.Infrastructure.Sources;

/// <summary>
/// Runs git with nothing from the machine: an empty environment and one configuration file written here. So neither the user of the
/// server nor an audited repository can add a hook, a helper, a filter or another address.
/// </summary>
internal sealed class GitClient(SourceOptions options)
{
    private const int MaxOutput = 256 * 1024 * 1024;

    /// <summary>safe.directory: a mounted source usually belongs to another user. Only its objects are read.</summary>
    private const string Configuration =
        """
        [core]
            hooksPath = /dev/null
            fsmonitor = false
            attributesFile = /dev/null
            excludesFile = /dev/null
            quotePath = false
        [credential]
            helper =
        [fetch]
            fsckObjects = true
            recurseSubmodules = false
        [fetch "fsck"]
            zeroPaddedFilemode = ignore
            missingSpaceBeforeDate = ignore
            badTimezone = ignore
        [gc]
            auto = 0
        [maintenance]
            auto = false
        [http]
            followRedirects = false
            lowSpeedLimit = 1000
            lowSpeedTime = 60
        [safe]
            directory = *
        """;

    private readonly string _home = Path.GetFullPath(options.CacheDirectory);
    private readonly Lock _gate = new();
    private bool _prepared;

    public string CacheDirectory => _home;

    /// <summary>Settings of one call, for example a credential. They are not visible in the list of processes.</summary>
    internal sealed record Access(string Protocol, IReadOnlyDictionary<string, string> Settings, string? SshCommand = null);

    public async Task<string> RunAsync(Access? access, CancellationToken ct, params string[] arguments)
    {
        var (code, output, error) = await TryRunAsync(access, ct, arguments);
        return code == 0 ? output : throw new SourceException($"git {Verb(arguments)} failed: {Describe(error, code)}", retryable: true);
    }

    public async Task<(int Code, string Output, string Error)> TryRunAsync(Access? access, CancellationToken ct, params string[] arguments)
    {
        using var limited = CancellationTokenSource.CreateLinkedTokenSource(ct);
        limited.CancelAfter(options.Timeout);
        using var process = Start(access, arguments);
        try
        {
            process.StandardInput.Close();
            var error = ReadAsync(process.StandardError, limited.Token);
            var output = await ReadAsync(process.StandardOutput, limited.Token);
            await process.WaitForExitAsync(limited.Token);
            return (process.ExitCode, output, await error);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            throw new SourceException($"git {Verb(arguments)} did not finish in time.", retryable: true);
        }
        finally
        {
            Stop(process);
        }
    }

    public Process Start(Access? access, params string[] arguments)
    {
        Prepare();
        var start = new ProcessStartInfo("git", arguments)
        {
            WorkingDirectory = _home,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
        };
        var inherited = ((string[])["PATH", "HTTPS_PROXY", "NO_PROXY"])
            .Select(static name => (Name: name, Value: Environment.GetEnvironmentVariable(name))).Where(static item => item.Value is not null).ToList();
        start.Environment.Clear();
        foreach (var (name, value) in inherited)
        {
            start.Environment[name] = value;
        }

        start.Environment["HOME"] = _home;
        start.Environment["LC_ALL"] = "C";
        start.Environment["GIT_CONFIG_NOSYSTEM"] = "1";
        start.Environment["GIT_CONFIG_GLOBAL"] = ConfigurationFile;
        start.Environment["GIT_ATTR_NOSYSTEM"] = "1";
        start.Environment["GIT_TERMINAL_PROMPT"] = "0";
        start.Environment["GIT_NO_REPLACE_OBJECTS"] = "1";
        start.Environment["GIT_NO_LAZY_FETCH"] = "1";
        // Without a source nothing may leave the mirror.
        start.Environment["GIT_ALLOW_PROTOCOL"] = access?.Protocol ?? "none";
        if (access?.SshCommand is { } ssh)
        {
            start.Environment["GIT_SSH_COMMAND"] = ssh;
        }

        var index = 0;
        foreach (var (key, value) in access?.Settings ?? new Dictionary<string, string>())
        {
            start.Environment[$"GIT_CONFIG_KEY_{index}"] = key;
            start.Environment[$"GIT_CONFIG_VALUE_{index++}"] = value;
        }

        start.Environment["GIT_CONFIG_COUNT"] = $"{index}";
        try
        {
            return Process.Start(start)!;
        }
        catch (System.ComponentModel.Win32Exception)
        {
            throw new SourceException("git is not installed on the server.", retryable: false);
        }
    }

    public static void Stop(Process process)
    {
        if (!process.HasExited)
        {
            process.Kill(entireProcessTree: true);
        }
    }

    private string ConfigurationFile => Path.Combine(_home, "gitconfig");

    private void Prepare()
    {
        lock (_gate)
        {
            if (_prepared)
            {
                return;
            }

            Directory.CreateDirectory(_home);
            if (!OperatingSystem.IsWindows())
            {
                File.SetUnixFileMode(_home, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
            }

            // Another process can read the file at this moment.
            var temporary = $"{ConfigurationFile}.{Guid.NewGuid():N}";
            File.WriteAllText(temporary, Configuration);
            File.Move(temporary, ConfigurationFile, overwrite: true);
            _prepared = true;
        }
    }

    private static async Task<string> ReadAsync(StreamReader reader, CancellationToken ct)
    {
        var text = new StringBuilder();
        var buffer = new char[16 * 1024];
        while (await reader.ReadAsync(buffer, ct) is var count and > 0)
        {
            text.Append(buffer, 0, count);
            if (text.Length > MaxOutput)
            {
                throw new SourceException("The answer of git is too large.", retryable: false);
            }
        }

        return text.ToString();
    }

    private static string Verb(string[] arguments) => arguments.First(static item => !item.StartsWith('-'));

    /// <summary>Only the words of git itself. Lines with "remote:" are written by the server.</summary>
    private static string Describe(string error, int code)
    {
        var line = error.Split('\n').FirstOrDefault(static item => item.StartsWith("fatal: ", StringComparison.Ordinal)) ?? $"code {code}";
        line = Redactor.Redact(line);
        return line.Length > 300 ? line[..300] : line;
    }
}
