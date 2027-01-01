namespace Levante.AuditMesh.Application.Agents;

public enum ProviderKind
{
    /// <summary>A part of AuditMesh. No model is called.</summary>
    BuiltIn,

    /// <summary>A command-line program of a vendor.</summary>
    Program,

    /// <summary>The API of a model without a program in between.</summary>
    Api,
}

/// <summary>What a provider cannot do. A closed list, so that nobody has to find it out during an audit.</summary>
public enum ProviderGap
{
    /// <summary>It has no default model: the settings have to name one.</summary>
    ModelRequired,

    /// <summary>It does not say which model answered.</summary>
    ModelNotReported,

    /// <summary>It gets the schema of the answer and may ignore it. A wrong answer is refused and asked again.</summary>
    SchemaNotGuaranteed,

    /// <summary>Tokens can be missing. Then the estimate counts.</summary>
    UsageNotGuaranteed,

    /// <summary>It does not say when it answers again after too many calls.</summary>
    RetryTimeUnknown,

    /// <summary>An answer the model declined looks like a missing one.</summary>
    RefusalNotReported,

    /// <summary>It can cut a long question without a word. The installation has to know how much the model reads.</summary>
    TruncationNotReported,

    /// <summary>AuditMesh cannot update it.</summary>
    NoUpdates,
}

/// <param name="Id">The name used in the settings.</param>
/// <param name="Kind">What is behind it.</param>
/// <param name="Gaps">What it cannot do.</param>
public sealed record ProviderTraits(string Id, ProviderKind Kind, IReadOnlyList<ProviderGap> Gaps)
{
    public bool Has(ProviderGap gap) => Gaps.Contains(gap);
}

/// <summary>Every provider this version knows. Which of them may be used is decided by the installation (<see cref="AgentOptions.Enabled"/>).</summary>
public static class ProviderCatalog
{
    public const string Fake = "fake";
    public const string Codex = "codex";
    public const string Claude = "claude";
    public const string ModelServer = "modelserver";
    public const string OpenCode = "opencode";

    public static IReadOnlyList<ProviderTraits> All { get; } =
    [
        new(Fake, ProviderKind.BuiltIn, []),
        new(Codex, ProviderKind.Program, [ProviderGap.ModelNotReported, ProviderGap.RefusalNotReported]),
        new(Claude, ProviderKind.Program, [ProviderGap.RetryTimeUnknown]),
        new(ModelServer, ProviderKind.Api,
            [ProviderGap.ModelRequired, ProviderGap.SchemaNotGuaranteed, ProviderGap.UsageNotGuaranteed, ProviderGap.TruncationNotReported, ProviderGap.NoUpdates]),
        new(OpenCode, ProviderKind.Program,
            [ProviderGap.ModelRequired, ProviderGap.ModelNotReported, ProviderGap.SchemaNotGuaranteed, ProviderGap.UsageNotGuaranteed, ProviderGap.RefusalNotReported, ProviderGap.TruncationNotReported]),
    ];

    public static IReadOnlyList<string> Ids { get; } = [.. All.Select(static item => item.Id)];

    public static ProviderTraits? Find(string id) => All.FirstOrDefault(item => item.Id == id);
}
