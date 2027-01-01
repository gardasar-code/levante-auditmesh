using System.Runtime.Versioning;
using Levante.AuditMesh.Application.Settings;
using Levante.AuditMesh.Application.Sources;
using Levante.AuditMesh.Domain;
using Levante.AuditMesh.Infrastructure.Sources;
using Levante.AuditMesh.Tests.Fixtures;
using Levante.AuditMesh.Tests.Integration.Persistence;

namespace Levante.AuditMesh.Tests.Integration.Sources;

public sealed class MirrorCacheTests : IAsyncLifetime
{
    private readonly TemporaryDirectory _temporary = new();
    private SourceOptions _options = null!;
    private GitSourceStore _store = null!;
    private MirrorCache _cache = null!;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static DateTimeOffset LongAgo => DateTimeOffset.UtcNow.AddDays(-30);

    public async ValueTask InitializeAsync()
    {
        await SyntheticRepository.CreateAsync("orders-api", _temporary.Combine("sources", "orders-api"), Ct);
        _options = new SourceOptions { CacheDirectory = _temporary.Combine("cache"), LocalRoots = [_temporary.Combine("sources")], Timeout = TimeSpan.FromSeconds(30) };
        (_store, _cache) = (new GitSourceStore(_options), new MirrorCache(_options));
    }

    [Fact]
    public async Task Should_Measure_The_Mirrors_And_Remove_Only_The_Unused_One()
    {
        Assert.Equal(0, _cache.Measure(Ct).Mirrors);
        var old = await _store.AcquireAsync(TestData.Shop, Repository("old"), Ct);
        await _store.AcquireAsync(TestData.Shop, Repository("used"), Ct);
        var before = _cache.Measure(Ct);
        Assert.Equal(2, before.Mirrors);
        Assert.True(before is { Bytes: > 1000, FreeBytes: > 0 });

        Age(Lock("old"));
        Assert.Equal(1, _cache.RemoveUnused(LongAgo, Ct));

        var after = _cache.Measure(Ct);
        Assert.Equal(1, after.Mirrors);
        Assert.True(after.Bytes < before.Bytes);
        Assert.NotEmpty(Directory.GetDirectories(_temporary.Combine("cache", "shop"), "used-*.git"));

        // The next task gets exactly the same commit again.
        Assert.NotEmpty(await _store.ListAsync(TestData.Shop, Repository("old"), old.Commit, Ct));
        Assert.Equal(0, _cache.RemoveUnused(LongAgo, Ct));
    }

    [Fact]
    public async Task Should_Keep_A_Mirror_When_Somebody_Reads_It()
    {
        var revision = await _store.AcquireAsync(TestData.Shop, Repository("used"), Ct);
        var entries = await _store.ListAsync(TestData.Shop, Repository("used"), revision.Commit, Ct);
        await using (var reader = _store.ReadAsync(TestData.Shop, Repository("used"), entries, Ct).GetAsyncEnumerator(Ct))
        {
            Assert.True(await reader.MoveNextAsync());
            Age(Lock("used"));
            Assert.Equal(0, _cache.RemoveUnused(LongAgo, Ct));
            Assert.True(await reader.MoveNextAsync());
        }

        Assert.Equal(1, _cache.RemoveUnused(LongAgo, Ct));
    }

    [Fact]
    public async Task Should_Let_A_Reader_Wait_When_A_Mirror_Is_Being_Removed()
    {
        var revision = await _store.AcquireAsync(TestData.Shop, Repository("used"), Ct);
        Task<IReadOnlyList<SourceEntry>> reading;
        await using (new FileStream(Lock("used"), FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            reading = _store.ListAsync(TestData.Shop, Repository("used"), revision.Commit, Ct);
            await Task.Delay(200, Ct);
            Assert.False(reading.IsCompleted);
        }

        Assert.NotEmpty(await reading);
    }

    [Fact]
    public async Task Should_Start_The_Time_Of_An_Older_Mirror_And_Remove_What_A_Killed_Process_Left()
    {
        await _store.AcquireAsync(TestData.Shop, Repository("used"), Ct);
        File.Delete(Lock("used"));
        var rest = Directory.CreateDirectory(_temporary.Combine("cache", "shop", "used-0123456789ab.git.0123"));
        rest.LastWriteTimeUtc = LongAgo.AddDays(-1).UtcDateTime;
        var fresh = Directory.CreateDirectory(_temporary.Combine("cache", "shop", "used-0123456789ab.git.4567"));

        Assert.Equal(0, _cache.RemoveUnused(LongAgo, Ct));

        Assert.Equal((1, false, true), (_cache.Measure(Ct).Mirrors, Directory.Exists(rest.FullName), Directory.Exists(fresh.FullName)));
        Age(Lock("used"));
        Assert.Equal(1, _cache.RemoveUnused(LongAgo, Ct));
    }

    [Fact]
    [UnsupportedOSPlatform("windows")]
    public async Task Should_Remove_The_Others_And_Say_So_When_One_Cannot_Be_Removed()
    {
        await _store.AcquireAsync(TestData.Shop, Repository("used"), Ct);
        Age(Lock("used"));
        var rest = Directory.CreateDirectory(_temporary.Combine("cache", "earlier", "a.git.0123"));
        await File.WriteAllTextAsync(Path.Combine(rest.FullName, "HEAD"), "", Ct);
        rest.LastWriteTimeUtc = LongAgo.AddDays(-1).UtcDateTime;
        File.SetUnixFileMode(rest.FullName, UnixFileMode.UserRead | UnixFileMode.UserExecute);
        try
        {
            Assert.Throws<IOException>(() => _cache.RemoveUnused(LongAgo, Ct));
            Assert.Equal(0, _cache.Measure(Ct).Mirrors);
        }
        finally
        {
            File.SetUnixFileMode(rest.FullName, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }
    }

    public ValueTask DisposeAsync()
    {
        _temporary.Dispose();
        return ValueTask.CompletedTask;
    }

    private static void Age(string file) => File.SetLastWriteTimeUtc(file, LongAgo.AddDays(-1).UtcDateTime);

    private string Lock(string repository)
    {
        var directory = _temporary.Combine("cache", "shop");
        return Path.Combine(directory, Path.GetFileName(Directory.GetDirectories(directory, $"{repository}-*.git").Single()) + ".lock");
    }

    private RepositorySettings Repository(string id) => new()
    {
        Id = RepositoryId.Parse(id),
        Source = new SourceSettings { Kind = SourceKind.Local, Path = _temporary.Combine("sources", "orders-api") },
        Branch = "main",
        Profiles = AuditProfiles.All,
        Exclude = [],
        Tags = [],
    };
}
