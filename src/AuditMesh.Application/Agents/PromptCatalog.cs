using System.Collections.Frozen;
using System.Security.Cryptography;
using System.Text;

namespace Levante.AuditMesh.Application.Agents;

/// <param name="Prompt">Id in the catalog.</param>
/// <param name="Version">Version of the prompt.</param>
/// <param name="Text">Complete text: the common rules, the prompt and its parameters.</param>
public sealed record AgentInstructions(string Prompt, int Version, string Text)
{
    public string Hash { get; } = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(Text)));

    /// <summary>Adds what is only needed when the evidence has answers of other systems. All other questions stay as they are.</summary>
    public AgentInstructions WithSources() => new(Prompt, Version, $"{Text}\n{PromptCatalog.Text(PromptCatalog.Sources, PromptCatalog.CurrentVersion(PromptCatalog.Sources))}");
}

/// <summary>
/// Prompts are files of this assembly. A new text is a new version: the old one stays, so an old run can be explained. Nothing
/// from an audited repository is ever inserted here.
/// </summary>
public static class PromptCatalog
{
    public const string Rules = "rules";
    public const string Correctness = "correctness";
    public const string Reliability = "reliability";
    public const string Security = "security";
    public const string Contracts = "contracts";
    public const string Verifier = "verifier";
    public const string RegressionTest = "regression-test";
    public const string Repair = "repair";
    public const string Sources = "sources";

    private const string Folder = "Prompts.";

    private static readonly FrozenDictionary<(string Id, int Version), string> Texts = Load();

    public static IReadOnlyCollection<(string Id, int Version)> All => Texts.Keys;

    /// <summary>The current version of each prompt.</summary>
    public static int CurrentVersion(string id) => Texts.Keys.Where(key => key.Id == id).Max(static key => key.Version);

    public static string Text(string id, int version) => Texts[(id, version)];

    /// <param name="id">Prompt.</param>
    /// <param name="sections">Lists from our own catalogs, for example the allowed rules.</param>
    public static AgentInstructions Compose(string id, params (string Title, IReadOnlyList<string> Items)[] sections)
    {
        var version = CurrentVersion(id);
        var text = new StringBuilder(Text(Rules, CurrentVersion(Rules))).Append('\n').Append(Text(id, version));
        foreach (var (title, items) in sections)
        {
            text.Append("\n## ").Append(title).Append("\n\n").AppendJoin('\n', items.Select(static item => $"- {item}")).Append('\n');
        }

        return new AgentInstructions(id, version, text.ToString());
    }

    private static FrozenDictionary<(string, int), string> Load()
    {
        var assembly = typeof(PromptCatalog).Assembly;
        Dictionary<(string, int), string> texts = [];
        foreach (var name in assembly.GetManifestResourceNames().Where(static name => name.StartsWith(Folder, StringComparison.Ordinal)))
        {
            using var reader = new StreamReader(assembly.GetManifestResourceStream(name)!);
            var parts = name[Folder.Length..].Split('.');
            texts.Add((parts[0], int.Parse(parts[1].AsSpan(1), System.Globalization.CultureInfo.InvariantCulture)), reader.ReadToEnd().ReplaceLineEndings("\n"));
        }

        return texts.ToFrozenDictionary();
    }
}
