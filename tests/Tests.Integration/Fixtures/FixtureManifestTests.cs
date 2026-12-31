using Levante.AuditMesh.Application.Security;
using Levante.AuditMesh.Tests.Fixtures;

namespace Levante.AuditMesh.Tests.Integration.Fixtures;

public sealed class FixtureManifestTests : IDisposable
{
    private static readonly FixtureLabels Labels = FixtureLabels.Load();

    private readonly TemporaryDirectory _directory = new();

    public static TheoryData<string> Repositories => [.. Labels.Commits.Keys];

    public static TheoryData<string> Cases => [.. Labels.Cases.Select(static item => item.Id)];

    [Theory]
    [MemberData(nameof(Repositories))]
    public async Task Should_Create_The_Recorded_Commits_When_A_Repository_Is_Built_Twice(string repository)
    {
        var ct = TestContext.Current.CancellationToken;

        var first = await SyntheticRepository.CreateAsync(repository, _directory.Combine("first"), ct);
        var second = await SyntheticRepository.CreateAsync(repository, _directory.Combine("second"), ct);

        Assert.Equal(Labels.Commits[repository], first);
        Assert.Equal(first, second);
        Assert.Empty(await SyntheticRepository.GitAsync(_directory.Combine("first"), ct, "status", "--porcelain"));
    }

    [Theory]
    [MemberData(nameof(Cases))]
    public async Task Should_Point_At_The_Recorded_Text_When_The_Commit_Is_Read(string id)
    {
        var ct = TestContext.Current.CancellationToken;
        var item = Labels[id];
        Assert.NotEmpty(item.Anchors);
        Assert.Equal(item.Kind == FixtureKind.Defect, item.Severity.Count > 0);

        foreach (var anchor in item.Anchors)
        {
            var target = _directory.Combine(anchor.Repository);
            var commits = Directory.Exists(target)
                ? Labels.Commits[anchor.Repository]
                : await SyntheticRepository.CreateAsync(anchor.Repository, target, ct);
            var file = await SyntheticRepository.GitAsync(
                target, ct, "show", $"{commits[item.Snapshot[anchor.Repository]]}:{anchor.Path}");

            Assert.Equal(anchor.Sha256, anchor.Hash(file));
            Assert.Contains(anchor.Symbol?.Split('.')[^1] ?? string.Empty, file, StringComparison.Ordinal);
            if (item.Kind == FixtureKind.Canary)
            {
                Assert.Contains("canary-", anchor.Text(file), StringComparison.Ordinal);
                Assert.DoesNotContain("canary-", Redactor.Redact(anchor.Text(file)), StringComparison.Ordinal);
            }
        }
    }

    /// <summary>A repository that names its own defects would test nothing.</summary>
    [Fact]
    public void Should_Not_Give_The_Answers_Away_When_An_Agent_Reads_The_Repositories()
    {
        string[] hints = ["labels.json", "seeded", "fixture", "defect", "bug", "race", "stale", "counterexample", .. Labels.Cases.Select(static item => item.Id)];
        foreach (var file in Directory.EnumerateFiles(
            Path.Combine(SyntheticRepository.DataDirectory, "repositories"), "*", SearchOption.AllDirectories))
        {
            var text = file + '\n' + File.ReadAllText(file);
            text = text[SyntheticRepository.DataDirectory.Length..];
            Assert.DoesNotContain(hints, hint => text.Contains(hint, StringComparison.OrdinalIgnoreCase));
        }
    }

    public void Dispose() => _directory.Dispose();
}
