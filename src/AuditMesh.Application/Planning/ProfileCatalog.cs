using Levante.AuditMesh.Domain;

namespace Levante.AuditMesh.Application.Planning;

public enum SourceLanguage
{
    CSharp,

    /// <summary>JavaScript included.</summary>
    TypeScript,
}

/// <param name="Id">One of <see cref="AuditProfiles"/>.</param>
/// <param name="Language">Files it is made for.</param>
/// <param name="Version">Grows when the focus or the prompt changes. Files checked with an older version are checked again.</param>
/// <param name="Focus">What to look for.</param>
public sealed record ProfileDefinition(string Id, SourceLanguage Language, int Version, IReadOnlyList<string> Focus);

/// <summary>What the profiles mean for each language.</summary>
public static class ProfileCatalog
{
    public static IReadOnlyList<ProfileDefinition> All { get; } =
    [
        new(AuditProfiles.Correctness, SourceLanguage.CSharp, 1,
            ["null values that the types do not show", "boundary conditions and empty collections", "arithmetic, rounding and overflow", "serialization and dates"]),
        new(AuditProfiles.Correctness, SourceLanguage.TypeScript, 1,
            ["values that are absent at run time although the type says otherwise", "stale closures and derived state", "server and client rendering that differ", "dates and time zones"]),
        new(AuditProfiles.Reliability, SourceLanguage.CSharp, 1,
            ["shared state without synchronization", "cancellation, timeouts and lifetime of tasks", "retries without idempotency", "transactions and the order of messages"]),
        new(AuditProfiles.Reliability, SourceLanguage.TypeScript, 1,
            ["answers that arrive out of order", "requests that are not cancelled", "endless retries", "work after unmount"]),
        new(AuditProfiles.Security, SourceLanguage.CSharp, 1,
            ["missing checks of the tenant or the owner", "input in SQL, paths and addresses", "secrets in code, logs and answers"]),
        new(AuditProfiles.Security, SourceLanguage.TypeScript, 1,
            ["input written into HTML", "tokens that a script can read", "secrets of the server in the client bundle"]),
    ];

    public static ProfileDefinition? Find(string id, SourceLanguage language) =>
        All.FirstOrDefault(item => item.Id == id && item.Language == language);
}
