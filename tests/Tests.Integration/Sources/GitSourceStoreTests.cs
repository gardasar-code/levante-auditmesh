using System.Runtime.Versioning;
using System.Security.Cryptography;
using System.Text;
using Levante.AuditMesh.Application.Settings;
using Levante.AuditMesh.Application.Sources;
using Levante.AuditMesh.Domain;
using Levante.AuditMesh.Infrastructure.Sources;
using Levante.AuditMesh.Tests.Fixtures;
using Levante.AuditMesh.Tests.Integration.Persistence;

namespace Levante.AuditMesh.Tests.Integration.Sources;

public sealed class GitSourceStoreTests : IAsyncLifetime
{
    private const string Token = "synthetic-read-token";

    private readonly TemporaryDirectory _temporary = new();
    private IReadOnlyDictionary<string, string> _commits = null!;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private string Source => _temporary.Combine("sources", "orders-api");

    public async ValueTask InitializeAsync() => _commits = await SyntheticRepository.CreateAsync("orders-api", Source, Ct);

    [Fact]
    public async Task Should_Read_The_Same_Commit_And_Leave_The_Source_Unchanged_When_The_Branch_Moves()
    {
        await File.WriteAllTextAsync(Path.Combine(Source, "not-committed.cs"), "// draft", Ct);
        var before = Fingerprint(Source);
        var store = Store();

        var revision = await store.AcquireAsync(TestData.Shop, Local(), Ct);
        var entries = await store.ListAsync(TestData.Shop, Local(), revision.Commit, Ct);

        Assert.Equal(before, Fingerprint(Source));
        Assert.Equal(_commits.Values.Last(), revision.Commit.Value);
        Assert.DoesNotContain(entries, static entry => entry.Path == "not-committed.cs");

        await CommitAsync("Added.cs", "class Added;");
        Assert.Equal(entries, await store.ListAsync(TestData.Shop, Local(), revision.Commit, Ct));
        var moved = await store.AcquireAsync(TestData.Shop, Local(), Ct);
        Assert.NotEqual(revision.Commit, moved.Commit);
        Assert.Equal(["Added.cs", "not-committed.cs"], await store.ListChangesAsync(TestData.Shop, Local(), revision.Commit, moved.Commit, Ct));
    }

    [Fact]
    public async Task Should_Return_The_Exact_Contents_When_Files_Are_Read()
    {
        await CommitAsync("data/пример файл.txt", "строка\r\nend");
        await CommitAsync("empty.txt", "");
        var store = Store();
        var revision = await store.AcquireAsync(TestData.Shop, Local(), Ct);
        var entries = await store.ListAsync(TestData.Shop, Local(), revision.Commit, Ct);

        var read = 0;
        await foreach (var content in store.ReadAsync(TestData.Shop, Local(), entries, Ct))
        {
            Assert.Equal(entries[read++], content.Entry);
            Assert.Equal(content.Entry.Size, content.Bytes.Length);
            Assert.Equal(await File.ReadAllBytesAsync(Path.Combine(Source, content.Entry.Path), Ct), content.Bytes);
        }

        Assert.Equal(entries.Count, read);
    }

    [Fact]
    public async Task Should_Ask_For_A_Full_Check_When_The_Baseline_Is_Not_In_The_History()
    {
        var store = Store();
        var old = await store.AcquireAsync(TestData.Shop, Local(), Ct);
        await CommitAsync("Next.cs", "class Next;");
        var next = await store.AcquireAsync(TestData.Shop, Local(), Ct);
        Assert.Null(await store.FindBaselineProblemAsync(TestData.Shop, Local(), old.Commit, next.Commit, Ct));

        await SyntheticRepository.GitAsync(Source, Ct, "reset", "--quiet", "--hard", _commits.Values.First());
        await CommitAsync("Other.cs", "class Other;");
        var rewritten = await store.AcquireAsync(TestData.Shop, Local(), Ct);

        Assert.Contains("rewritten", await store.FindBaselineProblemAsync(TestData.Shop, Local(), next.Commit, rewritten.Commit, Ct));
        Assert.Contains("not available", await store.FindBaselineProblemAsync(
            TestData.Shop, Local(), CommitSha.Parse(new string('a', 40)), rewritten.Commit, Ct));
        Assert.NotEmpty(await store.ListAsync(TestData.Shop, Local(), next.Commit, Ct));
    }

    [Fact]
    public async Task Should_Read_The_Exact_Commit_When_Another_Process_Acquired_It()
    {
        var first = Store();
        var revision = await first.AcquireAsync(TestData.Shop, Local(), Ct);
        var expected = await first.ListAsync(TestData.Shop, Local(), revision.Commit, Ct);
        // The branch does not lead to the commit any more.
        await SyntheticRepository.GitAsync(Source, Ct, "reset", "--quiet", "--hard", _commits.Values.First());

        var second = Store("cache-of-another-process", []);
        var lists = await Task.WhenAll(Enumerable.Range(0, 4).Select(_ => second.ListAsync(TestData.Shop, Local(), revision.Commit, Ct)));

        Assert.All(lists, list => Assert.Equal(expected, list));
    }

    [Fact]
    [UnsupportedOSPlatform("windows")]
    public async Task Should_Run_Nothing_When_The_Source_Has_A_Hostile_Configuration()
    {
        var marker = _temporary.Combine("executed");
        var script = _temporary.Combine("evil.sh");
        await File.WriteAllTextAsync(script, $"#!/bin/sh\ntouch '{marker}'\n", Ct);
        File.SetUnixFileMode(script, UnixFileMode.UserRead | UnixFileMode.UserExecute | UnixFileMode.UserWrite);
        foreach (var key in (string[])["core.fsmonitor", "core.sshCommand", "core.pager", "uploadpack.packObjectsHook", "credential.helper", "filter.x.smudge", "diff.external", "core.alternateRefsCommand"])
        {
            await SyntheticRepository.GitAsync(Source, Ct, "config", key, script);
        }

        await SyntheticRepository.GitAsync(Source, Ct, "config", $"url.ext::{script}.insteadOf", "/");
        var hooks = Path.Combine(Source, ".git", "hooks");
        Directory.CreateDirectory(hooks);
        foreach (var hook in (string[])["post-checkout", "reference-transaction", "pre-auto-gc", "post-index-change"])
        {
            File.Copy(script, Path.Combine(hooks, hook));
        }

        var store = Store();
        var revision = await store.AcquireAsync(TestData.Shop, Local(), Ct);
        await foreach (var _ in store.ReadAsync(TestData.Shop, Local(), await store.ListAsync(TestData.Shop, Local(), revision.Commit, Ct), Ct))
        {
        }

        Assert.False(File.Exists(marker));
    }

    [Fact]
    public async Task Should_Not_Follow_When_The_Commit_Has_Links_And_Submodules()
    {
        File.CreateSymbolicLink(Path.Combine(Source, "passwords"), "/etc/passwd");
        await SyntheticRepository.GitAsync(Source, Ct, "update-index", "--add", "--cacheinfo", $"160000,{_commits.Values.First()},vendor/lib");
        await SyntheticRepository.GitAsync(Source, Ct, "add", "passwords");
        await SyntheticRepository.GitAsync(Source, Ct, "commit", "--quiet", "--no-gpg-sign", "-m", "links");
        var store = Store();

        var revision = await store.AcquireAsync(TestData.Shop, Local(), Ct);
        var entries = await store.ListAsync(TestData.Shop, Local(), revision.Commit, Ct);

        Assert.Equal(SourceEntryKind.Submodule, entries.Single(static entry => entry.Path == "vendor/lib").Kind);
        var link = entries.Single(static entry => entry.Path == "passwords");
        Assert.Equal(SourceEntryKind.SymbolicLink, link.Kind);
        await foreach (var content in store.ReadAsync(TestData.Shop, Local(), [link], Ct))
        {
            Assert.Equal("/etc/passwd", Encoding.UTF8.GetString(content.Bytes));
        }
    }

    [Theory]
    [InlineData("outside", "outside the allowed")]
    [InlineData("link", "outside the allowed")]
    [InlineData("missing", "does not exist")]
    [InlineData("worktree", "in another place")]
    [InlineData("alternates", "refer to files outside")]
    [InlineData("objects", "refer to files outside")]
    [InlineData("plain", "not a git repository")]
    public async Task Should_Refuse_When_A_Local_Source_Leaves_The_Allowed_Directory(string attack, string message)
    {
        var outside = _temporary.Combine("private");
        await SyntheticRepository.CreateAsync("orders-worker", outside, Ct);
        var path = _temporary.Combine("sources", attack);
        switch (attack)
        {
            case "outside":
                path = outside;
                break;
            case "link":
                Directory.CreateSymbolicLink(path, outside);
                break;
            case "worktree":
                Directory.CreateDirectory(path);
                await File.WriteAllTextAsync(Path.Combine(path, ".git"), $"gitdir: {outside}/.git", Ct);
                break;
            case "alternates":
                await SyntheticRepository.CreateAsync("orders-web", path, Ct);
                Directory.CreateDirectory(Path.Combine(path, ".git", "objects", "info"));
                await File.WriteAllTextAsync(Path.Combine(path, ".git", "objects", "info", "alternates"), $"{outside}/.git/objects", Ct);
                break;
            case "objects":
                Directory.CreateDirectory(Path.Combine(path, ".git"));
                await File.WriteAllTextAsync(Path.Combine(path, ".git", "HEAD"), "ref: refs/heads/main", Ct);
                Directory.CreateSymbolicLink(Path.Combine(path, ".git", "objects"), Path.Combine(outside, ".git", "objects"));
                break;
            case "plain":
                Directory.CreateDirectory(path);
                break;
        }

        await RefusedAsync(Store(), Local() with { Source = new SourceSettings { Kind = SourceKind.Local, Path = path } }, message);
    }

    [Fact]
    public async Task Should_Refuse_When_The_Branch_Or_The_Permission_Is_Missing()
    {
        await RefusedAsync(Store(), Local() with { Branch = "absent" }, "'absent' does not exist");
        await RefusedAsync(new GitSourceStore(new SourceOptions { CacheDirectory = _temporary.Combine("other") }), Local(), "outside the allowed");
        await RefusedAsync(Store(), Remote("https://git.example.invalid/a.git"), "not in the list");
        await RefusedAsync(Store("git.example.invalid"), Remote("https://git.example.invalid/a.git", "absent"), "'absent' is not available");
        await RefusedAsync(Store("git.example.invalid"), Remote("ssh://git@git.example.invalid/a.git"), "KnownHostsFile");
    }

    [Fact]
    public async Task Should_Read_A_Remote_Source_When_The_Host_And_The_Credential_Are_Allowed()
    {
        var bare = _temporary.Combine("served", "orders.git");
        await SyntheticRepository.GitAsync(_temporary.Path, Ct, "clone", "--quiet", "--bare", Source, bare);
        await SyntheticRepository.GitAsync(bare, Ct, "update-server-info");
        await using var server = await GitServer.StartAsync(_temporary.Combine("served"), $"oauth2:{Token}", _temporary.Combine("ca.pem"), Ct);
        await using var other = await GitServer.StartAsync(_temporary.Combine("served"), $"oauth2:{Token}", _temporary.Combine("other.pem"), Ct);
        Directory.CreateDirectory(_temporary.Combine("secrets"));
        await File.WriteAllTextAsync(_temporary.Combine("secrets", "git-read"), Token + "\n", Ct);
        await File.WriteAllTextAsync(_temporary.Combine("secrets", "wrong"), "wrong-value", Ct);
        var repository = Remote($"https://{server.Authority}/orders.git", "git-read");
        var store = Store(server.Authority);

        var revision = await store.AcquireAsync(TestData.Shop, repository, Ct);

        Assert.Equal(_commits.Values.Last(), revision.Commit.Value);
        Assert.NotEmpty(await store.ListAsync(TestData.Shop, repository, revision.Commit, Ct));
        foreach (var file in Directory.EnumerateFiles(_temporary.Combine("cache"), "*", SearchOption.AllDirectories))
        {
            Assert.DoesNotContain(Token, await File.ReadAllTextAsync(file, Ct));
        }

        var denied = await Assert.ThrowsAsync<SourceException>(() => store.AcquireAsync(TestData.Shop, Remote(repository.Source.Url!, "wrong"), Ct));
        Assert.DoesNotContain("wrong-value", denied.Message);

        // A server cannot send the credential or the request to another host.
        server.RedirectTo = $"https://{other.Authority}";
        await Assert.ThrowsAsync<SourceException>(() => store.AcquireAsync(TestData.Shop, repository, Ct));
        Assert.Equal(0, other.Requests);
    }

    public ValueTask DisposeAsync()
    {
        _temporary.Dispose();
        return ValueTask.CompletedTask;
    }

    private static async Task RefusedAsync(GitSourceStore store, RepositorySettings repository, string message)
    {
        var exception = await Assert.ThrowsAsync<SourceException>(() => store.AcquireAsync(TestData.Shop, repository, Ct));
        Assert.Contains(message, exception.Message);
        Assert.False(exception.Retryable);
    }

    private GitSourceStore Store(params string[] hosts) => Store("cache", hosts);

    private GitSourceStore Store(string cache, string[] hosts) => new(new SourceOptions
    {
        CacheDirectory = _temporary.Combine(cache),
        LocalRoots = [_temporary.Combine("sources")],
        AllowedHosts = hosts,
        SecretsDirectory = _temporary.Combine("secrets"),
        CertificateAuthorityFile = File.Exists(_temporary.Combine("ca.pem")) ? _temporary.Combine("ca.pem") : null,
        Timeout = TimeSpan.FromSeconds(30),
    });

    private RepositorySettings Local() => Repository(new SourceSettings { Kind = SourceKind.Local, Path = Source });

    private static RepositorySettings Remote(string url, string? credential = null) => Repository(new SourceSettings
    {
        Kind = SourceKind.Remote,
        Url = url,
        CredentialsRef = credential is null ? null : SecretRef.Parse($"secret:{credential}"),
    });

    private static RepositorySettings Repository(SourceSettings source) => new()
    {
        Id = RepositoryId.Parse("orders-api"),
        Source = source,
        Branch = "main",
        Profiles = AuditProfiles.All,
        Exclude = [],
        Tags = [],
    };

    private async Task CommitAsync(string file, string text)
    {
        var path = Path.Combine(Source, file);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        await File.WriteAllTextAsync(path, text, Ct);
        await SyntheticRepository.GitAsync(Source, Ct, "add", "--all");
        await SyntheticRepository.GitAsync(Source, Ct, "commit", "--quiet", "--no-gpg-sign", "-m", file);
    }

    /// <summary>All files of the source with git data, their contents and times.</summary>
    private static string Fingerprint(string directory) => string.Join('\n', new DirectoryInfo(directory)
        .EnumerateFiles("*", SearchOption.AllDirectories)
        .OrderBy(static file => file.FullName, StringComparer.Ordinal)
        .Select(static file => $"{file.FullName} {file.LastWriteTimeUtc.Ticks} {Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(file.FullName)))}"));
}
