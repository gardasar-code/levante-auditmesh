using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.RegularExpressions;
using Levante.AuditMesh.Application;
using Levante.AuditMesh.Application.Agents;
using Levante.AuditMesh.Domain;
using Levante.AuditMesh.Domain.Agents;
using Levante.AuditMesh.Domain.Findings;

namespace Levante.AuditMesh.Infrastructure.Agents;

/// <summary>
/// Answers without a model: it knows a few patterns of code, so that the whole path can be tested and shown at no cost. The same
/// question always gets the same answer. **It is not an audit.** On purpose it also reports correct code, for the check to refute.
/// </summary>
public sealed partial class FakeAgentProvider : IAgentProvider
{
    private const string Version = "1";

    public string Id => "fake";

    public Task<AgentCapabilities> ProbeAsync(CancellationToken ct) => Task.FromResult(new AgentCapabilities(Version, StructuredOutput: true, Usage: false));

    public async IAsyncEnumerable<AgentEvent> ExecuteAsync(AgentRequest request, [EnumeratorCancellation] CancellationToken ct)
    {
        yield return new AgentEvent.Started(Version, Model: null);
        await Task.Yield();
        ct.ThrowIfCancellationRequested();
        var documents = Read(request.Evidence);
        if (request.Instructions.Prompt == PromptCatalog.Verifier)
        {
            yield return new AgentEvent.Output(JsonSerializer.Serialize(Verify(request.Evidence, documents), AuditMeshJson.Options));
            yield return new AgentEvent.Completed();
            yield break;
        }

        yield return new AgentEvent.Output(JsonSerializer.Serialize(
            new CandidateBatch
            {
                SchemaVersion = CandidateBatch.CurrentVersion,
                Candidates = request.Instructions.Prompt == PromptCatalog.Reliability ? [.. documents.Where(static item => item.Subject).SelectMany(Analyze)] : [],
            },
            AuditMeshJson.Options));
        yield return new AgentEvent.Completed();
    }

    /// <summary>Reads the place again and looks for a lock. It knows nothing about the analysis before.</summary>
    private static VerificationAnswer Verify(string evidence, List<Document> documents)
    {
        using var json = JsonDocument.Parse(evidence);
        var statement = json.RootElement.GetProperty("statement");
        var place = statement.GetProperty("places")[0].Deserialize<EvidenceAnchor>(AuditMeshJson.Options)!;
        var document = documents.First(item => item.Repository == place.Repository && item.Path == place.Path);
        var claim = new EvidenceClaim { Repository = place.Repository, Path = place.Path, Symbol = place.Symbol, StartLine = place.StartLine, EndLine = place.EndLine };
        var lines = document.Text.Split('\n').Index().Skip(place.StartLine - 1).Take(place.EndLine - place.StartLine + 1).ToList();
        var guard = lines.Where(static line => line.Item.Contains("lock (", StringComparison.Ordinal)).Select(static line => line.Index + 1).FirstOrDefault(place.StartLine);
        var verdict = statement.GetProperty("rule").GetString() switch
        {
            "reliability.lost-update" => lines.Exists(static line => line.Item.Contains("lock (", StringComparison.Ordinal)) ? Verdict.Refuted : Verdict.Confirmed,
            "reliability.cancellation" => lines.Exists(static line => PlainDelay().IsMatch(line.Item)) ? Verdict.Confirmed : Verdict.Refuted,
            "reliability.stale-response" => lines.Exists(static line => AwaitedField().IsMatch(line.Item)) ? Verdict.Confirmed : Verdict.Refuted,
            _ => Verdict.Inconclusive,
        };
        return new VerificationAnswer
        {
            SchemaVersion = VerificationAnswer.CurrentVersion,
            Verdict = verdict,
            Reasoning = verdict switch
            {
                Verdict.Confirmed => "The place shows the described steps, and nothing around it prevents them.",
                Verdict.Refuted => "The place is protected against it.",
                _ => "This kind of defect is not known here.",
            },
            Severity = Severity.Medium,
            Confidence = Confidence.High,
            Evidence = verdict == Verdict.Confirmed ? [claim] : [],
            Contradictions = verdict == Verdict.Refuted ? [claim with { StartLine = guard, EndLine = guard }] : [],
            Missing = verdict == Verdict.Inconclusive ? ["A person or another agent has to look at it."] : [],
        };
    }

    private static IEnumerable<CandidateStatement> Analyze(Document document)
    {
        foreach (Match match in ReadThenWrite().Matches(document.Text))
        {
            yield return Statement(
                document, "reliability.lost-update", "Two parallel calls can use the same value", match, "The value is read and written in two steps.",
                "Every call sees the result of the previous one.", "Both calls read the same value, and one change is lost.",
                "Two calls at the same time.", "The same item is given out twice.", "Looked for a lock around both steps.");
        }

        foreach (Match match in DelayWithoutToken().Matches(document.Text))
        {
            yield return Statement(
                document, "reliability.cancellation", "The wait ignores the cancellation", match, "The token of the method is not passed to the wait.",
                "The work stops soon after a cancellation.", "The work goes on until its end.",
                "The caller cancels during the wait.", "Work continues for a caller that is gone.", "Looked for another use of the token.");
        }

        foreach (Match match in AwaitedAssignment().Matches(document.Text))
        {
            yield return Statement(
                document, "reliability.stale-response", "A late answer replaces a newer one", match, "The answer is stored without a check that it is still wanted.",
                "The state belongs to the last request.", "A slow earlier answer is written over the later one.",
                "Two requests, the first of which takes longer.", "The user sees results of another query.", "Looked for a number or a signal of the request.");
        }
    }

    private static CandidateStatement Statement(
        Document document, string rule, string title, Match match, string cause, string expected, string observed, string trigger, string impact, string counter) => new()
        {
            Rule = rule,
            Title = title,
            Severity = Severity.Medium,
            Confidence = Confidence.Medium,
            RootCause = cause,
            Expected = expected,
            Observed = observed,
            Trigger = trigger,
            Impact = impact,
            CounterEvidence = [counter],
            Evidence =
            [
                new EvidenceClaim
                {
                    Repository = document.Repository,
                    Path = document.Path,
                    Symbol = $"{Type().Match(document.Text).Groups[1].Value}.{match.Groups["member"].Value}",
                    StartLine = Line(document.Text, match.Groups["member"].Index),
                    EndLine = Line(document.Text, match.Index + match.Length - 1),
                },
            ],
        };

    private static int Line(string text, int index) => text.AsSpan(0, index).Count('\n') + 1;

    /// <summary>Removes the line numbers again.</summary>
    private static List<Document> Read(string evidence)
    {
        using var json = JsonDocument.Parse(evidence);
        return
        [
            .. json.RootElement.GetProperty("documents").EnumerateArray().Select(static item => new Document(
                RepositoryId.Parse(item.GetProperty("repository").GetString()!),
                item.GetProperty("path").GetString()!,
                item.GetProperty("role").GetString() == "subject",
                string.Join('\n', item.GetProperty("text").GetString()!.Split('\n').Select(static line => line[(line.IndexOf('\t', StringComparison.Ordinal) + 1)..])))),
        ];
    }

    private sealed record Document(RepositoryId Repository, string Path, bool Subject, string Text);

    [GeneratedRegex(@"await Task\.Delay\([^,()]+\);")]
    private static partial Regex PlainDelay();

    [GeneratedRegex(@"this\.\w+ = await ")]
    private static partial Regex AwaitedField();

    [GeneratedRegex(@"\bclass\s+(\w+)")]
    private static partial Regex Type();

    /// <summary>A method that keeps a field in a variable and writes the field from it.</summary>
    [GeneratedRegex(@"\b(?<member>\w+)\([^()\n]*\)\s*\n\s*\{(?:(?!\n    \}).)*?\bvar (?<copy>\w+) = (?<field>_\w+);(?:(?!\n    \}).)*?\k<field> = \k<copy>\b[^\n]*", RegexOptions.Singleline, 1000)]
    private static partial Regex ReadThenWrite();

    [GeneratedRegex(@"\b(?<member>\w+)\([^()\n]*CancellationToken (?<token>\w+)\)\s*\n\s*\{(?:(?!\n    \}).)*?await Task\.Delay\([^,()\n]+\);", RegexOptions.Singleline, 1000)]
    private static partial Regex DelayWithoutToken();

    [GeneratedRegex(@"\basync (?<member>\w+)\([^()\n]*\)[^\n]*\{\s*\n\s*this\.\w+ = await [^\n]*")]
    private static partial Regex AwaitedAssignment();
}
