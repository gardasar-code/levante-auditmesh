using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.RegularExpressions;
using Levante.AuditMesh.Application;
using Levante.AuditMesh.Application.Agents;
using Levante.AuditMesh.Application.Repairs;
using Levante.AuditMesh.Application.Reproduction;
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

    public bool UsesModel => false;

    public Task<AgentCapabilities> ProbeAsync(CancellationToken ct) => Task.FromResult(new AgentCapabilities(Version));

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

        if (request.Instructions.Prompt == PromptCatalog.RegressionTest)
        {
            yield return new AgentEvent.Output(JsonSerializer.Serialize(WriteTest(request.Evidence), AuditMeshJson.Options));
            yield return new AgentEvent.Completed();
            yield break;
        }

        if (request.Instructions.Prompt == PromptCatalog.Repair)
        {
            yield return new AgentEvent.Output(JsonSerializer.Serialize(WriteRepair(request.Evidence, documents), AuditMeshJson.Options));
            yield return new AgentEvent.Completed();
            yield break;
        }

        yield return new AgentEvent.Output(JsonSerializer.Serialize(
            new CandidateBatch
            {
                SchemaVersion = CandidateBatch.CurrentVersion,
                Candidates = request.Instructions.Prompt switch
                {
                    PromptCatalog.Reliability => [.. documents.Where(static item => item.Subject).SelectMany(Analyze)],
                    AuditProfiles.Contracts => [.. AnalyzeContract(documents)],
                    _ => [],
                },
            },
            AuditMeshJson.Options));
        yield return new AgentEvent.Completed();
    }

    /// <summary>Reads the place again and looks for a lock. It knows nothing about the analysis before.</summary>
    private static VerificationAnswer Verify(string evidence, List<Document> documents)
    {
        using var json = JsonDocument.Parse(evidence);
        var statement = json.RootElement.GetProperty("statement");
        if (statement.GetProperty("rule").GetString() == "contract.response-nullability")
        {
            return VerifyContract([.. statement.GetProperty("places").Deserialize<IReadOnlyList<EvidenceAnchor>>(AuditMeshJson.Options)!], documents);
        }

        var place = statement.GetProperty("places")[0].Deserialize<EvidenceAnchor>(AuditMeshJson.Options)!;
        var document = documents.First(item => item.Repository == place.Repository && item.Path == place.Path);
        var claim = Claim(place);
        var lines = document.Text.Split('\n').Index().Skip(place.StartLine - 1).Take(place.EndLine - place.StartLine + 1).ToList();
        var guard = lines.Where(static line => line.Item.Contains("lock (", StringComparison.Ordinal)).Select(static line => line.Index + 1).FirstOrDefault(place.StartLine);
        var verdict = statement.GetProperty("rule").GetString() switch
        {
            "reliability.lost-update" => lines.Exists(static line => line.Item.Contains("lock (", StringComparison.Ordinal)) ? Verdict.Refuted : Verdict.Confirmed,
            "reliability.cancellation" => lines.Exists(static line => PlainDelay().IsMatch(line.Item)) ? Verdict.Confirmed : Verdict.Refuted,
            "reliability.stale-response" => lines.Exists(static line => AwaitedField().IsMatch(line.Item)) ? Verdict.Confirmed : Verdict.Refuted,
            _ => Verdict.Inconclusive,
        };
        return Answer(verdict, [claim], [claim with { StartLine = guard, EndLine = guard }]);
    }

    /// <summary>It knows how to show a late answer in TypeScript, for the runner of Node.js.</summary>
    private static TestProposal WriteTest(string evidence)
    {
        using var json = JsonDocument.Parse(evidence);
        var statement = json.RootElement.GetProperty("statement");
        var place = statement.GetProperty("places")[0].Deserialize<EvidenceAnchor>(AuditMeshJson.Options)!;
        if (statement.GetProperty("rule").GetString() != "reliability.stale-response" || place.Symbol?.Split('.') is not [.., var type, var method])
        {
            return new TestProposal { SchemaVersion = TestProposal.CurrentVersion, Feasible = false, Reason = "This kind of defect is not known here." };
        }

        const string Control = "shows the answer of a single request";
        const string Defect = "keeps the newer answer when an older one is late";
        var root = string.Concat(statement.GetProperty("test").GetProperty("directory").GetString()!.Split('/').Select(static _ => "../"));
        return new TestProposal
        {
            SchemaVersion = TestProposal.CurrentVersion,
            Feasible = true,
            Reason = "The older request is answered last.",
            FileName = $"{type}.regression.test.ts",
            Code = $$"""
                import assert from 'node:assert/strict';
                import { test } from 'node:test';
                import { {{type}} } from '{{root}}{{place.Path}}';

                test('{{Control}}', async () => {
                  const subject = new {{type}}(async (text) => [text]);
                  await subject.{{method}}('only');
                  assert.deepEqual(subject.results, ['only']);
                });

                test('{{Defect}}', async () => {
                  const answers = new Map<string, () => void>();
                  const subject = new {{type}}((text) => new Promise((resolve) => answers.set(text, () => resolve([text]))));
                  const older = subject.{{method}}('older');
                  const newer = subject.{{method}}('newer');
                  answers.get('newer')!();
                  await newer;
                  answers.get('older')!();
                  await older;
                  assert.deepEqual(subject.results, ['newer']);
                });

                """,
            ControlTest = Control,
            DefectTest = Defect,
        };
    }

    /// <summary>It knows how to ignore a late answer: only the last request may write the field.</summary>
    private static RepairProposal WriteRepair(string evidence, List<Document> documents)
    {
        using var json = JsonDocument.Parse(evidence);
        var statement = json.RootElement.GetProperty("statement");
        var place = statement.GetProperty("places")[0].Deserialize<EvidenceAnchor>(AuditMeshJson.Options)!;
        var lines = documents.First(item => item.Repository == place.Repository && item.Path == place.Path).Text.Split('\n');
        var index = Array.FindIndex(lines, place.StartLine - 1, place.EndLine - place.StartLine + 1, static line => AwaitedField().IsMatch(line));
        if (statement.GetProperty("rule").GetString() != "reliability.stale-response" || index < 0 || lines[index].Split(" = ", 2) is not [var field, var request])
        {
            return new RepairProposal { SchemaVersion = RepairProposal.CurrentVersion, Feasible = false, Reason = "This kind of defect is not known here.", Edits = [] };
        }

        var indent = field[..^field.TrimStart().Length];
        // The line with the name of the method comes first.
        var head = place.StartLine;
        return new RepairProposal
        {
            SchemaVersion = RepairProposal.CurrentVersion,
            Feasible = true,
            Reason = "Every request gets a number, and only the answer of the last one is kept.",
            Edits =
            [
                new RepairEdit(place.Path, head, head, [$"{indent[..(indent.Length / 2)]}private last = 0;", string.Empty, lines[head - 1]]),
                new RepairEdit(place.Path, index + 1, index + 1,
                [
                    $"{indent}const current = ++this.last;",
                    $"{indent}const answer = {request}",
                    $"{indent}if (current === this.last) {{",
                    $"{indent}  {field.TrimStart()} = answer;",
                    $"{indent}}}",
                ]),
            ],
        };
    }

    /// <summary>The provider can give null, and the consumer calls something on the value without a check.</summary>
    private static VerificationAnswer VerifyContract(List<EvidenceAnchor> places, List<Document> documents)
    {
        var lines = places.ConvertAll(place => string.Join('\n', documents.First(item => item.Repository == place.Repository && item.Path == place.Path)
            .Text.Split('\n')[(place.StartLine - 1)..place.EndLine]));
        var provider = lines.FindIndex(static text => NullableProperty().IsMatch(text));
        var consumer = places.FindIndex(static place => !place.Path.EndsWith(".cs", StringComparison.Ordinal));
        var property = places.Find(static place => place.Path.EndsWith(".cs", StringComparison.Ordinal))?.Symbol?.Split('.')[^1];
        if (consumer < 0 || property is null)
        {
            return Answer(Verdict.Inconclusive, [], []);
        }

        return provider >= 0 && IsUnguarded(lines[consumer], JsonNamingPolicy.CamelCase.ConvertName(property))
            ? Answer(Verdict.Confirmed, [.. places.Select(Claim)], [])
            : Answer(Verdict.Refuted, [], [Claim(places[provider < 0 ? places.FindIndex(static place => place.Path.EndsWith(".cs", StringComparison.Ordinal)) : consumer])]);
    }

    private static bool IsUnguarded(string text, string property) =>
        text.Contains($".{property}.", StringComparison.Ordinal) && !text.Contains($".{property} ?", StringComparison.Ordinal);

    private static EvidenceClaim Claim(EvidenceAnchor place) =>
        new() { Repository = place.Repository, Path = place.Path, Symbol = place.Symbol, StartLine = place.StartLine, EndLine = place.EndLine };

    private static VerificationAnswer Answer(Verdict verdict, IReadOnlyList<EvidenceClaim> evidence, IReadOnlyList<EvidenceClaim> contradictions) =>
        new()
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
            Evidence = verdict == Verdict.Confirmed ? evidence : [],
            Contradictions = verdict == Verdict.Refuted ? contradictions : [],
            Missing = verdict == Verdict.Inconclusive ? ["A person or another agent has to look at it."] : [],
        };

    /// <summary>Every use of a field that can be null, guarded or not.</summary>
    private static IEnumerable<CandidateStatement> AnalyzeContract(List<Document> documents)
    {
        foreach (var provider in documents.Where(static item => item.Subject && item.Path.EndsWith(".cs", StringComparison.Ordinal)))
        {
            foreach (Match declared in NullableProperty().Matches(provider.Text))
            {
                var name = JsonNamingPolicy.CamelCase.ConvertName(declared.Groups["member"].Value);
                foreach (var consumer in documents.Where(item => item.Subject && item.Repository != provider.Repository && !item.Path.EndsWith(".cs", StringComparison.Ordinal)))
                {
                    var use = consumer.Text.IndexOf($".{name}.", StringComparison.Ordinal);
                    if (use < 0 || Function().Matches(consumer.Text).LastOrDefault(match => match.Index < use) is not { } function)
                    {
                        continue;
                    }

                    var line = Line(consumer.Text, use);
                    var statement = Statement(
                        provider, "contract.response-nullability", "A field that can be null is used without a check", declared,
                        "The provider lets the field be null, the consumer relies on a value.", "The consumer handles a missing value.",
                        "A call on null ends with an error.", "An answer without the value.", "The user sees an error instead of the data.",
                        "Looked for a check in the same function.");
                    yield return statement with
                    {
                        Evidence =
                        [
                            .. statement.Evidence,
                            new EvidenceClaim
                            {
                                Repository = consumer.Repository, Path = consumer.Path, Symbol = function.Groups["member"].Value, StartLine = line, EndLine = line,
                            },
                        ],
                    };
                }
            }
        }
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

    [GeneratedRegex(@"\bpublic\s+(?:required\s+)?\w+\?\s+(?<member>\w+)\s*\{\s*get;[^\n]*")]
    private static partial Regex NullableProperty();

    [GeneratedRegex(@"\bfunction\s+(?<member>\w+)")]
    private static partial Regex Function();

    [GeneratedRegex(@"\b(?:class|record)\s+(\w+)")]
    private static partial Regex Type();

    /// <summary>A method that keeps a field in a variable and writes the field from it.</summary>
    [GeneratedRegex(@"\b(?<member>\w+)\([^()\n]*\)\s*\n\s*\{(?:(?!\n    \}).)*?\bvar (?<copy>\w+) = (?<field>_\w+);(?:(?!\n    \}).)*?\k<field> = \k<copy>\b[^\n]*", RegexOptions.Singleline, 1000)]
    private static partial Regex ReadThenWrite();

    [GeneratedRegex(@"\b(?<member>\w+)\([^()\n]*CancellationToken (?<token>\w+)\)\s*\n\s*\{(?:(?!\n    \}).)*?await Task\.Delay\([^,()\n]+\);", RegexOptions.Singleline, 1000)]
    private static partial Regex DelayWithoutToken();

    [GeneratedRegex(@"\basync (?<member>\w+)\([^()\n]*\)[^\n]*\{\s*\n\s*this\.\w+ = await [^\n]*")]
    private static partial Regex AwaitedAssignment();
}
