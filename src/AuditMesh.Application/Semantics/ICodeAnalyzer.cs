using Levante.AuditMesh.Application.Planning;

namespace Levante.AuditMesh.Application.Semantics;

/// <param name="Path">Path in the repository.</param>
/// <param name="Text">Content.</param>
/// <param name="Subject">Facts are wanted about it. Otherwise it is only needed to understand the others.</param>
public sealed record AnalyzerFile(string Path, string Text, bool Subject);

public abstract record AnalyzerAnswer
{
    public sealed record Facts(IReadOnlyList<FileFacts> Files) : AnalyzerAnswer;

    /// <summary>There are no facts about the module. The reason is safe to show.</summary>
    public sealed record Unavailable(string Reason) : AnalyzerAnswer;
}

/// <summary>
/// Reads source code without building it: no script, generator, analyzer or setting of the repository runs, and nothing is downloaded.
/// </summary>
public interface ICodeAnalyzer
{
    SourceLanguage Language { get; }

    /// <returns>Name and version, or the reason why it cannot be used now.</returns>
    Task<(string? Tool, string? Problem)> DescribeAsync(CancellationToken ct);

    /// <param name="files">Sources and project files.</param>
    /// <param name="ct">Cancellation.</param>
    Task<AnalyzerAnswer> AnalyzeAsync(IReadOnlyList<AnalyzerFile> files, CancellationToken ct);
}
