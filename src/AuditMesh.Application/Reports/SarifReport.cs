using System.Globalization;
using System.Text;
using System.Text.Json.Nodes;
using Levante.AuditMesh.Domain.Findings;
using Levante.AuditMesh.Domain.Runs;

namespace Levante.AuditMesh.Application.Reports;

/// <summary>
/// The report for other tools, SARIF 2.1.0. Every repository is a run of its own, because readers expect paths of one repository. A
/// finding is listed once, at its first place; the places in other repositories are related locations. There are no lines of source.
/// </summary>
public static class SarifReport
{
    /// <summary>Version of the mapping. It grows when a reader would understand the same finding differently.</summary>
    public const int MappingVersion = 1;
    public const string ToolName = "Levante.AuditMesh";
    public const string MediaType = "application/sarif+json";

    /// <summary>Stays the same as long as AuditMesh treats the defect as one finding.</summary>
    public const string Fingerprint = "auditMeshFinding/v1";

    private const string Schema = "https://docs.oasis-open.org/sarif/sarif/v2.1.0/errata01/os/schemas/sarif-schema-2.1.0.json";

    public static byte[] Write(RunReport report) => Encoding.UTF8.GetBytes(new JsonObject
    {
        ["$schema"] = Schema,
        ["version"] = "2.1.0",
        ["runs"] = Array(report.Snapshots.Select(snapshot => Run(report, snapshot))),
    }.ToJsonString(AuditMeshJson.Options));

    private static JsonObject Run(RunReport report, Queries.SnapshotView snapshot)
    {
        var found = report.Findings.Where(item => item.Statement.Places[0].Repository == snapshot.Repository).ToList();
        var rules = found.Select(static item => item.Finding.Rule).Distinct().Order(StringComparer.Ordinal).ToList();
        return new JsonObject
        {
            ["tool"] = new JsonObject
            {
                ["driver"] = new JsonObject
                {
                    ["name"] = ToolName,
                    ["version"] = report.ProductVersion,
                    ["informationUri"] = "https://github.com/gardasar-code/levante-auditmesh",
                    ["rules"] = Array(rules.Select(static rule => new JsonObject { ["id"] = rule })),
                },
            },
            ["automationDetails"] = new JsonObject { ["id"] = $"auditmesh/{report.Workspace}/{snapshot.Repository}/{report.RunId}" },
            ["invocations"] = new JsonArray(new JsonObject
            {
                ["executionSuccessful"] = true,
                ["startTimeUtc"] = Time(report.CreatedAt),
                ["endTimeUtc"] = Time(report.GeneratedAt),
                ["toolExecutionNotifications"] = Array(Notifications(report, snapshot)),
            }),
            // The address can be internal, so the name inside the workspace stands for it.
            ["versionControlProvenance"] = new JsonArray(new JsonObject
            {
                ["repositoryUri"] = $"urn:auditmesh:{report.Workspace}:{snapshot.Repository}",
                ["revisionId"] = snapshot.Commit.Value,
                ["branch"] = snapshot.Ref,
            }),
            ["originalUriBaseIds"] = new JsonObject(report.Snapshots.Select(static item =>
                KeyValuePair.Create<string, JsonNode?>(item.Repository.Value, new JsonObject { ["description"] = Message($"Root of the repository {item.Repository}.") }))),
            ["columnKind"] = "utf16CodeUnits",
            ["results"] = Array(found.Select(item => Result(item, rules.IndexOf(item.Finding.Rule)))),
            ["properties"] = new JsonObject
            {
                ["reportSchemaVersion"] = report.SchemaVersion,
                ["mappingVersion"] = MappingVersion,
                ["complete"] = report.Incomplete is null,
                ["proposal"] = report.Proposal,
            },
        };
    }

    /// <summary>An empty list of results must not look like a promise.</summary>
    private static IEnumerable<JsonObject> Notifications(RunReport report, Queries.SnapshotView snapshot)
    {
        if (report.Incomplete is { } gap)
        {
            yield return Notification("warning", $"Not complete. {gap}");
        }

        foreach (var item in report.Coverage.Gaps.Where(item => item.Repository == snapshot.Repository))
        {
            yield return Notification("note", $"{item.Kind switch { GapKind.WithoutFacts => "Analyzed without a compiler", GapKind.NotRechecked => "Known findings not checked again", _ => "Not analyzed" }}: {item.Files} file(s). {item.Reason}");
        }

        static JsonObject Notification(string level, string text) => new() { ["level"] = level, ["message"] = Message(text) };
    }

    private static JsonObject Result(ReportFinding item, int rule)
    {
        var (change, finding, statement) = item;
        var primary = statement.Places[0];
        return new JsonObject
        {
            ["ruleId"] = finding.Rule,
            ["ruleIndex"] = rule,
            ["level"] = finding.Severity switch { Severity.Critical or Severity.High => "error", Severity.Medium => "warning", _ => "note" },
            ["message"] = Message($"{finding.Title}. Cause: {statement.RootCause} Trigger: {statement.Trigger} Expected: {statement.Expected} Observed: {statement.Observed} Impact: {statement.Impact}"),
            ["locations"] = new JsonArray(Location(primary)),
            ["relatedLocations"] = Array(statement.Places.Skip(1).Select((place, index) =>
            {
                var location = Location(place);
                location["id"] = index + 1;
                location["message"] = Message($"{place.Repository} at {place.Commit.Value[..12]}");
                return location;
            })),
            ["partialFingerprints"] = new JsonObject { [Fingerprint] = finding.Id.ToString() },
            ["baselineState"] = change switch
            {
                FindingChange.New or FindingChange.Regressed => "new",
                FindingChange.Resolved => "absent",
                FindingChange.Reopened => "updated",
                _ => "unchanged",
            },
            ["suppressions"] = finding.Status is FindingStatus.AcceptedRisk or FindingStatus.FalsePositive or FindingStatus.Suppressed
                ? new JsonArray(new JsonObject { ["kind"] = "external", ["status"] = "accepted" })
                : new JsonArray(),
            ["properties"] = new JsonObject
            {
                ["severity"] = Name(finding.Severity),
                ["confidence"] = Name(finding.Confidence),
                ["status"] = Name(finding.Status),
                ["evidenceSha256"] = statement.Artifact,
            },
        };
    }

    private static JsonObject Location(EvidenceAnchor place) => new()
    {
        ["physicalLocation"] = new JsonObject
        {
            ["artifactLocation"] = new JsonObject
            {
                ["uri"] = string.Join('/', place.Path.Split('/').Select(Uri.EscapeDataString)),
                ["uriBaseId"] = place.Repository.Value,
            },
            ["region"] = new JsonObject { ["startLine"] = place.StartLine, ["endLine"] = place.EndLine },
        },
    };

    /// <summary>In SARIF a pair of brackets is a link and a number in braces is an argument.</summary>
    public static string Escape(string text) => PlainText.Clean(text)
        .Replace(@"\", @"\\", StringComparison.Ordinal).Replace("[", @"\[", StringComparison.Ordinal).Replace("]", @"\]", StringComparison.Ordinal)
        .Replace("{", "{{", StringComparison.Ordinal).Replace("}", "}}", StringComparison.Ordinal);

    private static JsonObject Message(string text) => new() { ["text"] = Escape(text) };

    private static JsonArray Array(IEnumerable<JsonObject> items) => new([.. items]);

    private static string Name(Enum value) => System.Text.Json.JsonNamingPolicy.CamelCase.ConvertName(value.ToString());

    private static string Time(DateTimeOffset value) => value.UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture);
}
