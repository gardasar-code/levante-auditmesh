using System.Text;
using Levante.AuditMesh.Application.Reproduction;
using Levante.AuditMesh.Sandbox;

namespace Levante.AuditMesh.Infrastructure.Execution;

/// <summary>Runs a recipe of the executor that has no network and no credential. A recipe of an agent is refused.</summary>
public sealed class SandboxedTests(SandboxClient sandbox) : ITestSandbox
{
    public async Task<string?> FindProblemAsync(string recipe, CancellationToken ct)
    {
        try
        {
            return await sandbox.FindRecipeAsync(recipe, ct) switch
            {
                null => "The executor has no such recipe for tests.",
                { HasProvider: true } => "The recipe can call a provider. Tests need one without a network.",
                { Problem: not null } => "The recipe for tests cannot be used now.",
                _ => null,
            };
        }
        catch (SandboxException)
        {
            return "There is no executor for tests.";
        }
    }

    public async Task<TestRun> RunAsync(string recipe, IReadOnlyCollection<TestFile> files, CancellationToken ct)
    {
        // Checked again: the operator can have changed the recipe since the test was written.
        if (await FindProblemAsync(recipe, ct) is { } problem)
        {
            return new TestRun.Interrupted(problem);
        }

        string? image = null;
        var output = new StringBuilder();
        try
        {
            await foreach (var item in sandbox.RunAsync(Guid.CreateVersion7(), recipe, [.. files.Select(static file => new InputFile(file.Path, file.Content))], ct))
            {
                switch (item)
                {
                    case SandboxEvent.Started started:
                        image = started.Image;
                        break;
                    case SandboxEvent.Output line when output.Length + line.Line.Length >= TestReport.MaxCharacters:
                        return new TestRun.Useless("The report of the tests is too large.", image);
                    case SandboxEvent.Output line:
                        output.Append(line.Line).Append('\n');
                        break;
                    case SandboxEvent.Finished finished:
                        return finished.Outcome switch
                        {
                            // The exit code says nothing: every framework ends with an error when a test fails.
                            SandboxOutcome.Exited => new TestRun.Finished(image!, output.ToString()),
                            SandboxOutcome.TimedOut => new TestRun.Useless("The tests took too long.", image),
                            SandboxOutcome.OutOfMemory => new TestRun.Useless("The tests needed too much memory.", image),
                            SandboxOutcome.TooMuchOutput => new TestRun.Useless("The report of the tests is too large.", image),
                            _ => new TestRun.Interrupted("The sandbox disappeared."),
                        };
                }
            }

            return new TestRun.Interrupted("The sandbox disappeared.");
        }
        catch (SandboxException exception)
        {
            return exception.Failure switch
            {
                SandboxFailure.Busy => new TestRun.Busy(),
                SandboxFailure.InvalidInput => new TestRun.Useless("The executor did not accept the files of the repository."),
                _ => new TestRun.Interrupted("The executor stopped the tests."),
            };
        }
    }
}
