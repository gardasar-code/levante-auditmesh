namespace Levante.AuditMesh.Application.Reproduction;

/// <param name="Path">Relative, with '/'.</param>
/// <param name="Content">Bytes of the file.</param>
public sealed record TestFile(string Path, ReadOnlyMemory<byte> Content);

/// <summary>How a run of a recipe ended.</summary>
public abstract record TestRun
{
    /// <param name="Image">Digest of the image that ran.</param>
    /// <param name="Output">Standard output of the program. Untrusted text.</param>
    public sealed record Finished(string Image, string Output) : TestRun;

    /// <summary>There is no result, and trying again would not change that.</summary>
    public sealed record Useless(string Reason, string? Image = null) : TestRun;

    /// <summary>All places are taken.</summary>
    public sealed record Busy : TestRun;

    /// <summary>The executor or the connection failed.</summary>
    public sealed record Interrupted(string Reason) : TestRun;
}

/// <summary>Runs code of a repository in isolation and without a network. There is no other way to run it.</summary>
public interface ITestSandbox
{
    /// <summary>Why the recipe cannot be used now. Null: it can.</summary>
    Task<string?> FindProblemAsync(string recipe, CancellationToken ct);

    Task<TestRun> RunAsync(string recipe, IReadOnlyCollection<TestFile> files, CancellationToken ct);
}
