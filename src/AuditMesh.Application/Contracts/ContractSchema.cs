using Levante.AuditMesh.Domain.Graph;

namespace Levante.AuditMesh.Application.Contracts;

/// <summary>Who writes the value. A new required field is harmless in an answer and not in a request.</summary>
public enum SchemaRole
{
    /// <summary>The consumer writes, the provider reads.</summary>
    Input,

    /// <summary>The provider writes, the consumer reads.</summary>
    Output,
}

/// <summary>The format decides what a change means.</summary>
public enum SchemaFormat
{
    Json,
    Protobuf,
    Avro,
}

/// <summary>One value of a contract. Nested values are elements of their own.</summary>
public sealed record SchemaElement
{
    /// <summary>What makes it the same element in another version: names in JSON, numbers in Protobuf.</summary>
    public required string Key { get; init; }

    /// <summary>Key of the element around it.</summary>
    public string? Parent { get; init; }

    /// <summary>Name for people.</summary>
    public required string Name { get; init; }

    public required SchemaRole Role { get; init; }

    /// <summary>A format is written after a slash: <c>string/date-time</c>.</summary>
    public required string Type { get; init; }

    public bool Required { get; init; }

    public bool Nullable { get; init; }

    /// <summary>A reader has a value of its own when the field is missing.</summary>
    public bool HasDefault { get; init; }

    /// <summary>Allowed values. Empty: any.</summary>
    public IReadOnlyList<string> Values { get; init; } = [];

    /// <summary>A reader accepts values it does not know.</summary>
    public bool AcceptsNewValues { get; init; }

    /// <summary>Everything else that is compared only as a text: limits, patterns, names.</summary>
    public string? Limits { get; init; }
}

/// <summary>A description of one contract in one file, with everything it refers to.</summary>
public sealed record ContractSchema
{
    public required ContractType Type { get; init; }

    /// <summary>Same form as in <see cref="GraphEdge.Contract"/>.</summary>
    public required string Contract { get; init; }

    public required SchemaFormat Format { get; init; }

    public string? Version { get; init; }

    public required string Path { get; init; }

    public int Line { get; init; } = 1;

    public required SchemaElements Elements { get; init; }
}

/// <summary>Collects elements within limits: a small file can describe an endless tree.</summary>
/// <param name="budget">Elements left for the whole file.</param>
public sealed class SchemaElements(SchemaBudget budget)
{
    public const int MaxDepth = 20;
    private const int MaxElements = 5000;

    private readonly Dictionary<string, SchemaElement> _items = new(StringComparer.Ordinal);
    private readonly HashSet<string> _notUnderstood = new(StringComparer.Ordinal);
    private readonly HashSet<string> _outside = new(StringComparer.Ordinal);

    /// <summary>An outer element stands before its parts.</summary>
    public IReadOnlyCollection<SchemaElement> Items => _items.Values;

    /// <summary>Parts that a comparison cannot judge.</summary>
    public IReadOnlyCollection<string> NotUnderstood => _notUnderstood;

    /// <summary>The part of them that other files describe.</summary>
    public IReadOnlyCollection<string> Outside => _outside;

    public SchemaElement? Find(string key) => _items.GetValueOrDefault(key);

    /// <returns>False when there is no room, so nothing inside has to be read.</returns>
    public bool Add(SchemaElement element)
    {
        if (_items.Count >= MaxElements || !budget.Take())
        {
            Skip("The contract is too large to be compared completely.");
            return false;
        }

        return _items.TryAdd(element.Key, element);
    }

    public void Skip(string reason, bool outside = false)
    {
        if (_notUnderstood.Count < 20)
        {
            _notUnderstood.Add(reason);
        }

        if (outside && _outside.Count < 20)
        {
            _outside.Add(reason);
        }
    }
}

/// <summary>Shared by all contracts of a file.</summary>
public sealed class SchemaBudget
{
    private int _left = 100_000;

    public bool Take() => _left-- > 0;
}
