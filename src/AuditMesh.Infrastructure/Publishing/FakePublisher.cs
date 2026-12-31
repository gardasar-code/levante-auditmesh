using System.Collections.Concurrent;
using Levante.AuditMesh.Application.Publishing;
using Levante.AuditMesh.Application.Settings;

namespace Levante.AuditMesh.Infrastructure.Publishing;

/// <summary>A tracker in the memory of the process. It shows the whole way without a server and is empty after a restart.</summary>
public sealed class FakePublisher : IIssuePublisher
{
    private readonly ConcurrentDictionary<(string Destination, string Id), IssueContent> _issues = [];

    public PublishKind Kind => PublishKind.Fake;

    public string Describe(PublishTargetSettings target) => $"fake:{target.Id}";

    public IReadOnlyDictionary<(string Destination, string Id), IssueContent> Issues => _issues;

    public Task<PublishedIssue?> FindAsync(PublishTargetSettings target, Guid findingId, CancellationToken ct)
    {
        var marker = IssueText.Marker(findingId);
        return Task.FromResult(_issues.Where(item => item.Key.Destination == Describe(target) && item.Value.Body.Contains(marker, StringComparison.Ordinal))
            .Select(item => Show(target, item.Key.Id, item.Value)).FirstOrDefault());
    }

    public Task<PublishedIssue?> GetAsync(PublishTargetSettings target, string id, CancellationToken ct) =>
        Task.FromResult(_issues.TryGetValue((Describe(target), id), out var content) ? Show(target, id, content) : null);

    public Task<PublishedIssue> CreateAsync(PublishTargetSettings target, IssueContent content, CancellationToken ct) =>
        UpdateAsync(target, Guid.NewGuid().ToString("N")[..8], content, ct);

    public Task<PublishedIssue> UpdateAsync(PublishTargetSettings target, string id, IssueContent content, CancellationToken ct)
    {
        _issues[(Describe(target), id)] = content;
        return Task.FromResult(Show(target, id, content));
    }

    private static PublishedIssue Show(PublishTargetSettings target, string id, IssueContent content) => new(id, $"https://tracker.invalid/{target.Id}/{id}", content.Closed);
}
