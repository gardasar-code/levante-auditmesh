using System.Buffers.Text;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Text;
using Levante.AuditMesh.Application.Settings;
using Levante.AuditMesh.Application.Sources;
using Levante.AuditMesh.Domain;

namespace Levante.AuditMesh.Infrastructure.Sources;

/// <summary>
/// Keeps a bare mirror of every source. Files are read from git objects and are never written to a disk, so a link or a strange path
/// in an audited repository has nothing to escape from. Every acquired commit gets its own reference and survives a rewritten branch.
/// </summary>
public sealed class GitSourceStore(SourceOptions options) : ISourceStore
{
    private readonly GitClient _git = new(options);

    public async Task<SourceRevision> AcquireAsync(WorkspaceId workspace, RepositorySettings repository, CancellationToken ct)
    {
        var (address, access) = Open(repository.Source);
        var branch = $"refs/heads/{repository.Branch}";
        var heads = await _git.RunAsync(access, ct, "ls-remote", "--", address, branch);
        var head = heads.Split('\n').Select(static line => line.Split('\t')).FirstOrDefault(item => item is [_, var name] && name == branch)?[0]
            ?? throw new SourceException($"The branch '{repository.Branch}' does not exist.", retryable: false);

        var mirror = Mirror(workspace, repository);
        await _git.RunAsync(null, ct, "init", "--quiet", "--bare", "--template=", $"--object-format={(head.Length == 64 ? "sha256" : "sha1")}", mirror);

        // The branch can move at any moment: what was fetched counts, not what was listed. The name is unique for parallel runs.
        var fetched = $"refs/fetched/{Guid.NewGuid():N}";
        await _git.RunAsync(
            access, ct, GitDirectory(mirror), "fetch", "--quiet", "--no-tags", "--no-write-fetch-head", "--no-auto-maintenance", "--", address, $"{branch}:{fetched}");
        var ids = (await _git.RunAsync(null, ct, GitDirectory(mirror), "rev-parse", "--verify", "--end-of-options", $"{fetched}^{{commit}}"))
            + await _git.RunAsync(null, ct, GitDirectory(mirror), "rev-parse", "--verify", "--end-of-options", $"{fetched}^{{tree}}");
        var lines = ids.Split('\n');
        var revision = new SourceRevision(repository.Branch, CommitSha.Parse(lines[0]), CommitSha.Parse(lines[1]));
        await _git.RunAsync(null, ct, GitDirectory(mirror), "update-ref", $"refs/snapshots/{revision.Commit}", revision.Commit.Value);
        await _git.RunAsync(null, ct, GitDirectory(mirror), "update-ref", "-d", fetched);
        return revision;
    }

    public async Task<string?> FindBaselineProblemAsync(
        WorkspaceId workspace, RepositorySettings repository, CommitSha baseline, CommitSha commit, CancellationToken ct)
    {
        var mirror = GitDirectory(Mirror(workspace, repository));
        if ((await _git.TryRunAsync(null, ct, mirror, "cat-file", "-e", $"{baseline}^{{commit}}")).Code != 0)
        {
            return "The commit of the previous audit is not available any more.";
        }

        return (await _git.TryRunAsync(null, ct, mirror, "merge-base", "--is-ancestor", baseline.Value, commit.Value)).Code == 0
            ? null
            : "The history of the branch was rewritten after the previous audit.";
    }

    public async Task<IReadOnlyList<SourceEntry>> ListAsync(
        WorkspaceId workspace, RepositorySettings repository, CommitSha commit, CancellationToken ct)
    {
        var output = await _git.RunAsync(null, ct, GitDirectory(Mirror(workspace, repository)), "ls-tree", "-r", "-z", "--long", "--full-tree", commit.Value);
        return [.. output.Split('\0', StringSplitOptions.RemoveEmptyEntries).Select(ParseEntry).OrderBy(static item => item.Path, StringComparer.Ordinal)];
    }

    public async Task<IReadOnlyList<string>> ListChangesAsync(
        WorkspaceId workspace, RepositorySettings repository, CommitSha baseline, CommitSha commit, CancellationToken ct)
    {
        var output = await _git.RunAsync(
            null, ct, GitDirectory(Mirror(workspace, repository)), "diff-tree", "-r", "-z", "--name-only", "--no-renames", baseline.Value, commit.Value);
        return [.. output.Split('\0', StringSplitOptions.RemoveEmptyEntries).Order(StringComparer.Ordinal)];
    }

    public async IAsyncEnumerable<SourceContent> ReadAsync(
        WorkspaceId workspace, RepositorySettings repository, IReadOnlyList<SourceEntry> entries, [EnumeratorCancellation] CancellationToken ct)
    {
        using var process = _git.Start(null, GitDirectory(Mirror(workspace, repository)), "cat-file", "--batch");
        try
        {
            var errors = process.StandardError.ReadToEndAsync(ct);
            var output = new BufferedStream(process.StandardOutput.BaseStream, 64 * 1024);
            foreach (var entry in entries)
            {
                // One question, one answer: neither side can fill the buffer of the other.
                await process.StandardInput.WriteAsync($"{entry.ObjectId}\n".AsMemory(), ct);
                await process.StandardInput.FlushAsync(ct);
                var size = await ReadHeaderAsync(output, ct);
                var bytes = new byte[size];
                await output.ReadExactlyAsync(bytes, ct);
                output.ReadByte();
                yield return new SourceContent(entry, bytes);
            }

            process.StandardInput.Close();
            await errors;
        }
        finally
        {
            GitClient.Stop(process);
        }
    }

    private static async Task<int> ReadHeaderAsync(BufferedStream output, CancellationToken ct)
    {
        var header = new byte[160];
        var length = 0;
        while (length < header.Length && await output.ReadAsync(header.AsMemory(length, 1), ct) == 1 && header[length] != '\n')
        {
            length++;
        }

        // "<id> blob <size>", or "<id> missing".
        var text = header.AsSpan(0, length);
        return text.IndexOf(" blob "u8) is var start and > 0 && Utf8Parser.TryParse(text[(start + 6)..], out int size, out _)
            ? size
            : throw new SourceException("A file of the snapshot is missing in the mirror.", retryable: true);
    }

    private static SourceEntry ParseEntry(string line)
    {
        var tab = line.IndexOf('\t', StringComparison.Ordinal);
        var path = line[(tab + 1)..];
        var parts = line[..tab].Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (path.Split('/').Any(static part => part is "" or "." or ".." || part.Equals(".git", StringComparison.OrdinalIgnoreCase)))
        {
            throw new SourceException("The commit contains a path that leaves the repository.", retryable: false);
        }

        var kind = parts[0] switch
        {
            "120000" => SourceEntryKind.SymbolicLink,
            "160000" => SourceEntryKind.Submodule,
            _ => SourceEntryKind.File,
        };
        return new SourceEntry(path, kind, parts[2], long.TryParse(parts[3], CultureInfo.InvariantCulture, out var size) ? size : 0);
    }

    private (string Address, GitClient.Access Access) Open(SourceSettings source)
    {
        if (source.Kind == SourceKind.Local)
        {
            return (LocalSourceGuard.Resolve(source.Path!, options.LocalRoots), new GitClient.Access("file", new Dictionary<string, string>()));
        }

        var url = new Uri(source.Url!);
        if (!options.AllowedHosts.Contains(url.Authority[(url.Authority.IndexOf('@', StringComparison.Ordinal) + 1)..], StringComparer.OrdinalIgnoreCase))
        {
            throw new SourceException("The git server is not in the list of allowed ones (Sources:AllowedHosts).", retryable: false);
        }

        return url.Scheme == "ssh" ? (url.OriginalString, Ssh(source)) : (url.OriginalString, Https(url, source));
    }

    private GitClient.Access Https(Uri url, SourceSettings source)
    {
        var settings = new Dictionary<string, string>();
        if (options.CertificateAuthorityFile is { } authority)
        {
            settings["http.sslCAInfo"] = authority;
        }

        if (source.CredentialsRef is { } reference)
        {
            // "user:token", or only a token: GitHub and GitLab accept any user name with it.
            var secret = File.ReadAllText(SecretFile(reference)).Trim();
            var pair = secret.Contains(':', StringComparison.Ordinal) ? secret : $"oauth2:{secret}";
            settings[$"http.{url.GetLeftPart(UriPartial.Authority)}/.extraHeader"] =
                $"Authorization: Basic {Convert.ToBase64String(Encoding.UTF8.GetBytes(pair))}";
        }

        return new GitClient.Access("https", settings);
    }

    private GitClient.Access Ssh(SourceSettings source)
    {
        if (options.KnownHostsFile is not { } hosts)
        {
            throw new SourceException("The public keys of git servers are not configured (Sources:KnownHostsFile).", retryable: false);
        }

        var key = source.CredentialsRef is { } reference
            ? SecretFile(reference)
            : throw new SourceException("A source with ssh needs a key in credentialsRef.", retryable: false);
        return new GitClient.Access("ssh", new Dictionary<string, string>(), string.Join(
            ' ',
            "ssh -F /dev/null -o BatchMode=yes -o IdentitiesOnly=yes -o StrictHostKeyChecking=yes -o ForwardAgent=no",
            $"-o UserKnownHostsFile={Quote(hosts)}",
            $"-i {Quote(key)}"));
    }

    private string SecretFile(SecretRef reference)
    {
        // The name is a slug, it cannot contain a path.
        var file = options.SecretsDirectory is { } directory ? Path.Combine(directory, reference.Name) : null;
        return File.Exists(file)
            ? Path.GetFullPath(file)
            : throw new SourceException($"The credential '{reference.Name}' is not available on the server.", retryable: false);
    }

    /// <summary>Another address is another mirror: a new source with the same id must not see old commits.</summary>
    private string Mirror(WorkspaceId workspace, RepositorySettings repository)
    {
        var address = Encoding.UTF8.GetBytes(repository.Source.Path ?? repository.Source.Url!);
        return Path.Combine(_git.CacheDirectory, workspace.Value, $"{repository.Id}-{Convert.ToHexStringLower(SHA256.HashData(address))[..12]}.git");
    }

    private static string GitDirectory(string mirror) => $"--git-dir={mirror}";

    private static string Quote(string path) => $"'{path.Replace("'", @"'\''", StringComparison.Ordinal)}'";
}
