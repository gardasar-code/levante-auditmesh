using System.Globalization;
using System.Text;
using Levante.AuditMesh.Application.Commands;
using Levante.AuditMesh.Domain.Findings;

namespace Levante.AuditMesh.Application.Queries;

/// <param name="Items">In a fixed order.</param>
/// <param name="NextCursor">Null on the last page. The text has no meaning for the caller.</param>
public sealed record Page<T>(IReadOnlyList<T> Items, string? NextCursor)
{
    public Page<TOther> Select<TOther>(Func<T, TOther> change) => new([.. Items.Select(change)], NextCursor);
}

public sealed record PageRequest
{
    public const int DefaultLimit = 50;
    public const int MaxLimit = 200;
    private const int MaxCursor = 4096;

    private PageRequest(string? after, int limit) => (After, Limit) = (after, limit);

    public string? After { get; }

    public int Limit { get; }

    /// <summary>Position in a list ordered by an id.</summary>
    public Guid? AfterId => After is null ? null : Guid.TryParse(After, out var id) ? id : throw InvalidCursor();

    /// <summary>Position in a list ordered by a number.</summary>
    public long? AfterNumber => After is null ? null : long.TryParse(After, NumberStyles.None, CultureInfo.InvariantCulture, out var number) ? number : throw InvalidCursor();

    /// <summary>Position in a list ordered by severity and id.</summary>
    public (Severity Severity, Guid Id)? AfterSeverity => After?.Split('/') switch
    {
        null => null,
        [var name, var text] when Enum.TryParse<Severity>(name, out var severity) && Enum.IsDefined(severity) && Guid.TryParse(text, out var id) => (severity, id),
        _ => throw InvalidCursor(),
    };

    /// <summary>Throws for a limit out of bounds. A silently smaller page would look like the end of the list.</summary>
    public static PageRequest Create(string? cursor, int? limit)
    {
        if (limit is < 1 or > MaxLimit)
        {
            throw new InvalidCommandException($"The limit has to be from 1 to {MaxLimit}.");
        }

        return new PageRequest(string.IsNullOrEmpty(cursor) ? null : Decode(cursor), limit ?? DefaultLimit);
    }

    /// <param name="read">One item more than asked for, when there are more.</param>
    /// <param name="position">What the next page starts after.</param>
    public Page<T> Cut<T>(IReadOnlyList<T> read, Func<T, string> position) => read.Count > Limit
        ? new Page<T>([.. read.Take(Limit)], Encode(position(read[Limit - 1])))
        : new Page<T>(read, null);

    private static string Encode(string position) => System.Buffers.Text.Base64Url.EncodeToString(Encoding.UTF8.GetBytes(position));

    private static string Decode(string cursor)
    {
        try
        {
            var text = cursor.Length > MaxCursor ? throw InvalidCursor() : Encoding.UTF8.GetString(System.Buffers.Text.Base64Url.DecodeFromChars(cursor));
            return text.Any(char.IsControl) ? throw InvalidCursor() : text;
        }
        catch (FormatException)
        {
            throw InvalidCursor();
        }
    }

    private static InvalidCommandException InvalidCursor() => new("The cursor is not valid.");
}
