using System.ComponentModel;
using Levante.AuditMesh.Application.Access;
using Levante.AuditMesh.Application.Queries;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;
using static Levante.AuditMesh.Host.Mcp.McpArguments;

namespace Levante.AuditMesh.Host.Mcp;

/// <summary>
/// Ready tasks for a client. They are not the prompts of the audit itself. Only checked ids are put into them, and the object has to be
/// visible to the caller. A prompt gives no rights and starts nothing.
/// </summary>
[McpServerPromptType]
internal sealed class AuditPrompts(AccessContext access, AuditQueries queries)
{
    [McpServerPrompt(Name = "review_finding", Title = "Review a finding"), Description("Explains a finding: evidence, objections and what is still assumed.")]
    public Task<PromptMessage> ReviewFindingAsync(string workspace, string finding, CancellationToken ct) => ForFindingAsync("review_finding", workspace, finding, ct);

    [McpServerPrompt(Name = "plan_remediation", Title = "Plan a fix"), Description("Proposes a plan to fix one finding. Nothing is changed.")]
    public Task<PromptMessage> PlanRemediationAsync(string workspace, string finding, CancellationToken ct) => ForFindingAsync("plan_remediation", workspace, finding, ct);

    [McpServerPrompt(Name = "verify_existing_finding", Title = "Check a finding again"), Description("Compares a finding with the current source and names gaps in the proof.")]
    public Task<PromptMessage> VerifyFindingAsync(string workspace, string finding, CancellationToken ct) => ForFindingAsync("verify_existing_finding", workspace, finding, ct);

    [McpServerPrompt(Name = "inspect_contract_impact", Title = "Inspect the impact of a contract"), Description("Compares provider and consumers after a change of one repository.")]
    public async Task<PromptMessage> InspectContractImpactAsync(string workspace, string run, [Description("The repository that changes.")] string repository, CancellationToken ct)
    {
        await queries.GetGraphAsync(access, Workspace(workspace), Id(run, "run"), Repository(repository), depth: null, ct);
        return PromptTexts.Create("inspect_contract_impact", ("workspace", workspace), ("run", run), ("repository", repository));
    }

    [McpServerPrompt(Name = "audit_overview", Title = "Overview of a workspace"), Description("Sums up the last audits and says what was not checked.")]
    public async Task<PromptMessage> GetOverviewAsync(string workspace, CancellationToken ct)
    {
        await queries.GetWorkspaceAsync(access, Workspace(workspace), ct);
        return PromptTexts.Create("audit_overview", ("workspace", workspace));
    }

    private async Task<PromptMessage> ForFindingAsync(string prompt, string workspace, string finding, CancellationToken ct)
    {
        await queries.GetFindingAsync(access, Workspace(workspace), Id(finding, "finding"), ct);
        return PromptTexts.Create(prompt, ("workspace", workspace), ("finding", finding));
    }
}

/// <summary>Texts of the prompts, embedded with a version in the name.</summary>
internal static class PromptTexts
{
    public const int Version = 1;

    public static PromptMessage Create(string name, params ReadOnlySpan<(string Name, string Value)> values)
    {
        var text = Read(name);
        foreach (var (key, value) in values)
        {
            text = text.Replace($"{{{{{key}}}}}", value, StringComparison.Ordinal);
        }

        return new PromptMessage { Role = Role.User, Content = new TextContentBlock { Text = text } };
    }

    public static string Read(string name)
    {
        using var stream = typeof(PromptTexts).Assembly.GetManifestResourceStream($"McpPrompts.{name}.v{Version}.md")
            ?? throw new InvalidOperationException($"The prompt '{name}' is not embedded.");
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd().ReplaceLineEndings("\n");
    }
}
