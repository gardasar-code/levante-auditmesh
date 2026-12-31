using System.Xml;
using Levante.AuditMesh.Application.Security;

namespace Levante.AuditMesh.Application.Reproduction;

public enum TestCaseResult
{
    Passed,
    Failed,

    /// <summary>Not executed, or it broke outside of the test itself.</summary>
    Other,
}

public sealed record TestCase(string Name, TestCaseResult Result, string? Message);

public enum TestOutcome
{
    /// <summary>The control passed, and the test of the defect failed.</summary>
    Reproduced,

    /// <summary>Both passed. This does not refute the defect: the test can miss it.</summary>
    NotReproduced,

    /// <summary>There is no usable result, for example no test, no build or no sandbox.</summary>
    Inconclusive,
}

/// <summary>Reads the JUnit report of a recipe. The code under test can write into it, so it is a hint and never a proof of absence.</summary>
public static class TestReport
{
    public const int MaxCharacters = 4 * 1024 * 1024;
    public const int MaxMessage = 2000;

    private const int MaxCases = 10_000;

    /// <summary>Null: it is not a report.</summary>
    public static IReadOnlyList<TestCase>? Read(string xml)
    {
        List<TestCase> cases = [];
        try
        {
            using var reader = XmlReader.Create(
                new StringReader(xml.TrimStart()),
                new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null, CheckCharacters = false, MaxCharactersInDocument = MaxCharacters });
            reader.MoveToContent();
            if (reader.LocalName is not ("testsuites" or "testsuite"))
            {
                return null;
            }

            while (reader.Read())
            {
                if (reader.NodeType != XmlNodeType.Element)
                {
                    continue;
                }

                if (reader.LocalName == "testcase")
                {
                    if (cases.Count == MaxCases)
                    {
                        return null;
                    }

                    cases.Add(new TestCase(reader.GetAttribute("name") ?? string.Empty, TestCaseResult.Passed, null));
                }
                else if (reader.LocalName is "failure" or "error" or "skipped" && cases is [.., { Result: TestCaseResult.Passed } last])
                {
                    var failed = reader.LocalName == "failure";
                    cases[^1] = last with { Result = failed ? TestCaseResult.Failed : TestCaseResult.Other, Message = Clean(reader.GetAttribute("message")) };
                }
            }
        }
        catch (XmlException)
        {
            return null;
        }

        return cases;
    }

    public static (TestOutcome Outcome, string Reason) Judge(IReadOnlyList<TestCase>? report, string control, string defect)
    {
        if (report is null)
        {
            return (TestOutcome.Inconclusive, "The recipe gave no report.");
        }

        if (Find(report, control) is not { } first || Find(report, defect) is not { } second)
        {
            return (TestOutcome.Inconclusive, "The report does not have both tests exactly once.");
        }

        return (first.Result, second.Result) switch
        {
            (TestCaseResult.Passed, TestCaseResult.Failed) => (TestOutcome.Reproduced, "The test of the defect fails, the control passes."),
            (TestCaseResult.Passed, TestCaseResult.Passed) => (TestOutcome.NotReproduced, "Both tests pass. This does not refute the defect."),
            (not TestCaseResult.Passed, _) => (TestOutcome.Inconclusive, "The control did not pass, so the other test proves nothing."),
            _ => (TestOutcome.Inconclusive, "The test of the defect was not executed."),
        };
    }

    /// <summary>Some frameworks write the names of the groups or the class before the name of the test.</summary>
    public static TestCase? Find(IReadOnlyList<TestCase> report, string name)
    {
        var found = report.Where(item => item.Name.EndsWith(name, StringComparison.Ordinal)
            && (item.Name.Length == name.Length || item.Name[^(name.Length + 1)] is ' ' or '.' or '>' or '/' or ':')).Take(2).ToList();
        return found.Count == 1 ? found[0] : null;
    }

    private static string? Clean(string? message)
    {
        if (message is null)
        {
            return null;
        }

        // Redacted before it is cut: half of a credential is not recognized any more.
        var text = Redactor.Redact(string.Concat(message.Select(static symbol => char.IsControl(symbol) && symbol != '\n' ? ' ' : symbol)));
        return text.Length <= MaxMessage ? text : text[..MaxMessage];
    }
}
