using Levante.AuditMesh.Domain;

namespace Levante.AuditMesh.Application.Planning;

public enum SourceLanguage
{
    CSharp,

    /// <summary>JavaScript included.</summary>
    TypeScript,
}

/// <param name="Id">One of <see cref="AuditProfiles"/>.</param>
/// <param name="Language">Files it is made for. Null: any, the profile looks at a link.</param>
/// <param name="Version">Grows when the focus or the prompt changes. Files checked with an older version are checked again.</param>
/// <param name="Focus">What to look for.</param>
public sealed record ProfileDefinition(string Id, SourceLanguage? Language, int Version, IReadOnlyList<string> Focus);

/// <summary>What the profiles mean for each language.</summary>
public static class ProfileCatalog
{
    public static ProfileDefinition Contracts { get; } = new(AuditProfiles.Contracts, Language: null, 2,
        ["values that the provider can leave out and the consumer needs", "names and types of fields", "status codes the consumer does not expect", "versions of packages"]);

    public static IReadOnlyList<ProfileDefinition> All { get; } =
    [
        Contracts,
        new(AuditProfiles.Correctness, SourceLanguage.CSharp, 3,
            ["null values that the types do not show", "boundary conditions and empty collections", "arithmetic, rounding and overflow", "serialization and dates"]),
        new(AuditProfiles.Correctness, SourceLanguage.TypeScript, 3,
            ["values that are absent at run time although the type says otherwise", "stale closures and derived state", "server and client rendering that differ", "dates and time zones"]),
        new(AuditProfiles.Reliability, SourceLanguage.CSharp, 3,
            ["shared state without synchronization", "cancellation, timeouts and lifetime of tasks", "retries without idempotency", "transactions and the order of messages"]),
        new(AuditProfiles.Reliability, SourceLanguage.TypeScript, 3,
            ["answers that arrive out of order", "requests that are not cancelled", "endless retries", "work after unmount"]),
        new(AuditProfiles.Security, SourceLanguage.CSharp, 3,
            ["missing checks of the tenant or the owner", "input in SQL, paths and addresses", "secrets in code, logs and answers"]),
        new(AuditProfiles.Security, SourceLanguage.TypeScript, 3,
            ["input written into HTML", "tokens that a script can read", "secrets of the server in the client bundle"]),
    ];

    public static ProfileDefinition? Find(string id, SourceLanguage language) =>
        All.FirstOrDefault(item => item.Id == id && item.Language == language);

    /// <summary>What the other enabled profiles look for in the same files. A link belongs to one profile alone.</summary>
    public static IReadOnlyList<string> Besides(ProfileDefinition profile, IReadOnlyList<string> enabled) =>
        profile.Language is null
            ? []
            : [.. All.Where(item => item.Language == profile.Language && item.Id != profile.Id && enabled.Contains(item.Id)).SelectMany(static item => item.Focus)];
}
