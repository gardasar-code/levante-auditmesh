using System.Text;
using System.Text.Json;
using Levante.AuditMesh.Application;
using Levante.AuditMesh.Application.Planning;
using Levante.AuditMesh.Application.Reproduction;
using Levante.AuditMesh.Application.Semantics;
using Levante.AuditMesh.Infrastructure.Execution;
using Levante.AuditMesh.Sandbox;

namespace Levante.AuditMesh.Infrastructure.Semantics;

/// <summary>The compiler of TypeScript is a program for Node.js, so it runs in a sandbox of the executor, without a network.</summary>
public sealed class TypeScriptAnalyzer(SandboxClient executor, ITestSandbox sandbox, SemanticOptions options) : ICodeAnalyzer
{
    public SourceLanguage Language => SourceLanguage.TypeScript;

    public async Task<(string? Tool, string? Problem)> DescribeAsync(CancellationToken ct)
    {
        if (options.TypeScriptRecipe is not { } name)
        {
            return (null, "No analyzer of TypeScript is set up.");
        }

        try
        {
            return await executor.FindRecipeAsync(name, ct) switch
            {
                null => (null, "The executor has no recipe for the analyzer of TypeScript."),
                { HasProvider: true } or { Problem: not null } => (null, "The recipe for the analyzer of TypeScript cannot be used."),
                // The digest stands for the compiler and for our program around it.
                { } recipe => ($"typescript {recipe.Image}", null),
            };
        }
        catch (SandboxException)
        {
            return (null, "The executor for the analyzer of TypeScript did not answer.");
        }
    }

    public async Task<AnalyzerAnswer> AnalyzeAsync(IReadOnlyList<AnalyzerFile> files, CancellationToken ct)
    {
        List<TestFile> input = [new("request.json", JsonSerializer.SerializeToUtf8Bytes(new { files = files.Where(static file => file.Subject).Select(static file => file.Path), others = files.Where(static file => !file.Subject).Select(static file => file.Path) }, AuditMeshJson.Options))];
        input.AddRange(files.Select(static file => new TestFile($"repository/{file.Path}", Encoding.UTF8.GetBytes(file.Text))));
        return await sandbox.RunAsync(options.TypeScriptRecipe!, input, ct) switch
        {
            TestRun.Finished run => Read(run.Output),
            TestRun.Busy => new AnalyzerAnswer.Unavailable("The executor had no free place for the analyzer."),
            _ => new AnalyzerAnswer.Unavailable("The analyzer of TypeScript did not finish."),
        };
    }

    /// <summary>The analyzer read untrusted code, so its answer is not trusted either. It has to have exactly the expected form.</summary>
    internal static AnalyzerAnswer Read(string output)
    {
        try
        {
            List<FileFacts> files = [.. output.Split('\n', StringSplitOptions.RemoveEmptyEntries)
                .Select(static line => JsonSerializer.Deserialize<FileFacts>(line, AuditMeshJson.Options) ?? throw new JsonException("The line is empty."))];
            return files.Count == 0 || files.DistinctBy(static file => file.Path).Count() != files.Count
                ? new AnalyzerAnswer.Unavailable("The answer of the analyzer cannot be read.")
                : new AnalyzerAnswer.Facts(files);
        }
        catch (JsonException)
        {
            return new AnalyzerAnswer.Unavailable("The answer of the analyzer cannot be read.");
        }
    }
}
