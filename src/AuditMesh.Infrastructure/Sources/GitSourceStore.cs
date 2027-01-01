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
        using var held = await MirrorCache.UseAsync(Mirror(workspace, repository), ct);
        // The branch can move at any moment: what was fetched counts, not what was listed.
        var fetched = await FetchAsync(workspace, repository, BranchOf(repository), NoBranch(repository), ct);
        return await KeepAsync(workspace, repository, repository.Branch, fetched, ct);
    }

    public async Task<SourceRevision> AcquireCommitAsync(WorkspaceId workspace, RepositorySettings repository, string reference, CommitSha commit, CancellationToken ct)
    {
        using var held = await MirrorCache.UseAsync(Mirror(workspace, repository), ct);
        var head = await FetchAsync(workspace, repository, reference, new SourceException("The branch or the change of this event does not exist.", retryable: true), ct);
        return (await _git.TryRunAsync(null, ct, GitDirectory(Mirror(workspace, repository)), "merge-base", "--is-ancestor", commit.Value, head.Value)).Code == 0
            ? await KeepAsync(workspace, repository, reference == BranchOf(repository) ? repository.Branch : reference, commit, ct)
            // A server shows a new commit to git a little later than it reports it.
            : throw new SourceException("The reported commit is not a part of its branch or change.", retryable: true);
    }

    public async Task<CommitSha?> FindCommonAsync(WorkspaceId workspace, RepositorySettings repository, CommitSha commit, CancellationToken ct)
    {
        using var held = await MirrorCache.UseAsync(Mirror(workspace, repository), ct);
        var head = await FetchAsync(workspace, repository, BranchOf(repository), NoBranch(repository), ct);
        var (code, output, _) = await _git.TryRunAsync(null, ct, GitDirectory(Mirror(workspace, repository)), "merge-base", commit.Value, head.Value);
        return code == 0 ? CommitSha.Parse(output.Split('\n')[0]) : null;
    }

    public async Task<string?> FindBaselineProblemAsync(
        WorkspaceId workspace, RepositorySettings repository, CommitSha baseline, CommitSha commit, CancellationToken ct)
    {
        using var held = await MirrorCache.UseAsync(Mirror(workspace, repository), ct);
        await EnsureAsync(workspace, repository, commit, ct);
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
        using var held = await MirrorCache.UseAsync(Mirror(workspace, repository), ct);
        await EnsureAsync(workspace, repository, commit, ct);
        var output = await _git.RunAsync(null, ct, GitDirectory(Mirror(workspace, repository)), "ls-tree", "-r", "-z", "--long", "--full-tree", commit.Value);
        return [.. output.Split('\0', StringSplitOptions.RemoveEmptyEntries).Select(ParseEntry).OrderBy(static item => item.Path, StringComparer.Ordinal)];
    }

    public async Task<IReadOnlyList<string>> ListChangesAsync(
        WorkspaceId workspace, RepositorySettings repository, CommitSha baseline, CommitSha commit, CancellationToken ct)
    {
        using var held = await MirrorCache.UseAsync(Mirror(workspace, repository), ct);
        await EnsureAsync(workspace, repository, commit, ct);
        var output = await _git.RunAsync(
            null, ct, GitDirectory(Mirror(workspace, repository)), "diff-tree", "-r", "-z", "--name-only", "--no-renames", baseline.Value, commit.Value);
        return [.. output.Split('\0', StringSplitOptions.RemoveEmptyEntries).Order(StringComparer.Ordinal)];
    }

    public async IAsyncEnumerable<SourceContent> ReadAsync(
        WorkspaceId workspace, RepositorySettings repository, IReadOnlyList<SourceEntry> entries, [EnumeratorCancellation] CancellationToken ct)
    {
        using var held = await MirrorCache.UseAsync(Mirror(workspace, repository), ct);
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

    private static string BranchOf(RepositorySettings repository) => $"refs/heads/{repository.Branch}";

    private static SourceException NoBranch(RepositorySettings repository) => new($"The branch '{repository.Branch}' does not exist.", retryable: false);

    /// <summary>
    /// The mirror is only a cache. Another process can have acquired the commit into a mirror of its own, or the cache was removed. Then
    /// exactly this commit is fetched again, with its history.
    /// </summary>
    private async Task EnsureAsync(WorkspaceId workspace, RepositorySettings repository, CommitSha commit, CancellationToken ct)
    {
        var mirror = Mirror(workspace, repository);
        if ((await _git.TryRunAsync(null, ct, GitDirectory(mirror), "cat-file", "-e", $"{commit}^{{commit}}")).Code == 0)
        {
            return;
        }

        var (address, access) = Open(repository.Source);
        await InitializeAsync(mirror, commit.Value, ct);
        await _git.RunAsync(
            access, ct, GitDirectory(mirror), "fetch", "--quiet", "--no-tags", "--no-write-fetch-head", "--no-auto-maintenance", "--", address,
            $"{commit}:refs/snapshots/{commit}");
    }

    /// <summary>Several tasks and processes can need the same mirror at once. It appears complete or not at all.</summary>
    private async Task InitializeAsync(string mirror, string commit, CancellationToken ct)
    {
        if (Directory.Exists(mirror))
        {
            return;
        }

        var temporary = $"{mirror}.{Guid.NewGuid():N}";
        await _git.RunAsync(null, ct, "init", "--quiet", "--bare", "--template=", $"--object-format={(commit.Length == 64 ? "sha256" : "sha1")}", temporary);
        try
        {
            Directory.Move(temporary, mirror);
        }
        catch (IOException) when (Directory.Exists(mirror))
        {
            Directory.Delete(temporary, recursive: true);
        }
    }

    /// <summary>Brings the objects of a reference into the mirror.</summary>
    private async Task<CommitSha> FetchAsync(WorkspaceId workspace, RepositorySettings repository, string reference, SourceException missing, CancellationToken ct)
    {
        var (address, access) = Open(repository.Source);
        var heads = await _git.RunAsync(access, ct, "ls-remote", "--", address, reference);
        var head = heads.Split('\n').Select(static line => line.Split('\t')).FirstOrDefault(item => item is [_, var name] && name == reference)?[0]
            ?? throw missing;

        var mirror = Mirror(workspace, repository);
        await InitializeAsync(mirror, head, ct);

        // The name is unique for parallel runs.
        var fetched = $"refs/fetched/{Guid.NewGuid():N}";
        await _git.RunAsync(
            access, ct, GitDirectory(mirror), "fetch", "--quiet", "--no-tags", "--no-write-fetch-head", "--no-auto-maintenance", "--", address, $"{reference}:{fetched}");
        var id = await _git.RunAsync(null, ct, GitDirectory(mirror), "rev-parse", "--verify", "--end-of-options", $"{fetched}^{{commit}}");
        await _git.RunAsync(null, ct, GitDirectory(mirror), "update-ref", "-d", fetched);
        return CommitSha.Parse(id.Split('\n')[0]);
    }

    /// <summary>The commit gets its own reference and survives a rewritten branch.</summary>
    private async Task<SourceRevision> KeepAsync(WorkspaceId workspace, RepositorySettings repository, string name, CommitSha commit, CancellationToken ct)
    {
        var mirror = GitDirectory(Mirror(workspace, repository));
        var tree = await _git.RunAsync(null, ct, mirror, "rev-parse", "--verify", "--end-of-options", $"{commit}^{{tree}}");
        await _git.RunAsync(null, ct, mirror, "update-ref", $"refs/snapshots/{commit}", commit.Value);
        return new SourceRevision(name, commit, CommitSha.Parse(tree.Split('\n')[0]));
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
