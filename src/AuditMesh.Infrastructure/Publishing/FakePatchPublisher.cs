using System.Collections.Concurrent;
using Levante.AuditMesh.Application.Repairs;
using Levante.AuditMesh.Application.Settings;

namespace Levante.AuditMesh.Infrastructure.Publishing;

/// <summary>A git server in the memory of the process. It shows the whole way, writes nothing and is empty after a restart.</summary>
public sealed class FakePatchPublisher : IPatchPublisher
{
    private readonly ConcurrentDictionary<string, PatchContent> _branches = [];

    public PublishKind Kind => PublishKind.Fake;

    public IReadOnlyDictionary<string, PatchContent> Branches => _branches;

    public string Describe(RepairPublishSettings target) => "fake:repairs";

    public Task<PublishedPatch> PublishAsync(RepairPublishSettings target, PatchContent patch, CancellationToken ct)
    {
        _branches[patch.Branch] = patch;
        return Task.FromResult(new PublishedPatch(patch.Branch, $"https://git.invalid/{patch.Branch}", patch.Files[0].AfterId));
    }

    public Task<PatchRemoval> WithdrawAsync(RepairPublishSettings target, string baseBranch, string branch, PatchContent? patch, string? commit, CancellationToken ct)
    {
        _branches.TryRemove(branch, out _);
        return Task.FromResult(PatchRemoval.Removed);
    }
}
