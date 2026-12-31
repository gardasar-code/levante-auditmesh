using Levante.AuditMesh.Application.Reports;
using Levante.AuditMesh.Domain.Graph;

namespace Levante.AuditMesh.Application.Contracts;

/// <param name="Schema">The description.</param>
/// <param name="Place">Where it is.</param>
public sealed record PlacedSchema(ContractSchema Schema, SchemaPlace Place);

/// <summary>
/// Compares two descriptions of a contract for a consumer that knows only the first one. A pure function: the same two files always give
/// the same answer. What the rules cannot decide is <see cref="Compatibility.Unknown"/> and never compatible.
/// </summary>
public static class SchemaComparer
{
    /// <summary>Type of an answer of an operation.</summary>
    internal const string Answer = "answer";

    private const int MaxText = 200;

    /// <summary>The bytes of these types can be read as each other, the value can be another one.</summary>
    private static readonly string[][] SameBytes =
        [["int32", "int64", "uint32", "uint64", "bool", "enum"], ["sint32", "sint64"], ["fixed32", "sfixed32"], ["fixed64", "sfixed64"], ["string", "bytes"]];

    /// <summary>What an Avro reader accepts from a writer.</summary>
    private static readonly HashSet<(string Writer, string Reader)> Promotions =
        [("int", "long"), ("int", "float"), ("int", "double"), ("long", "float"), ("long", "double"), ("float", "double"), ("string", "bytes"), ("bytes", "string")];

    public static ContractComparison Compare(ComparisonBasis basis, PlacedSchema before, PlacedSchema after)
    {
        var (old, next) = (before.Schema.Elements, after.Schema.Elements);
        List<ContractChange> changes = [];
        List<string> notCompared = [];
        // The same file needs no understanding, except for what it refers to.
        if (before.Place.ObjectId != after.Place.ObjectId || before.Schema.Format == SchemaFormat.Protobuf)
        {
            if (before.Schema.Format == after.Schema.Format)
            {
                changes = Changes(before.Schema.Format, old, next);
                notCompared = [.. old.NotUnderstood.Union(next.NotUnderstood)];
            }
            else
            {
                notCompared.Add("The descriptions are written in different languages.");
            }
        }
        else
        {
            notCompared = [.. old.Outside.Union(next.Outside)];
        }

        return Result(basis, before.Place, after.Place, changes, notCompared);
    }

    /// <summary>The provider had the contract and does not describe it any more.</summary>
    public static ContractComparison Gone(PlacedSchema before) =>
        Result(ComparisonBasis.EarlierCommit, before.Place, null, [new(Compatibility.Breaking, before.Schema.Contract, "The provider does not offer it any more.")], []);

    /// <summary>There are descriptions, but it is not clear which one counts.</summary>
    public static ContractComparison Unclear(ComparisonBasis basis, SchemaPlace before, SchemaPlace? after, string reason) => Result(basis, before, after, [], [reason]);

    private static ContractComparison Result(ComparisonBasis basis, SchemaPlace before, SchemaPlace? after, List<ContractChange> changes, List<string> notCompared)
    {
        var worst = changes.Select(static change => change.Effect).Append(Compatibility.Unchanged).Max();
        return new ContractComparison
        {
            Basis = basis,
            // A break stays a break, whatever else could not be read.
            Result = notCompared.Count > 0 && worst < Compatibility.Unknown ? Compatibility.Unknown : worst,
            Before = before,
            After = after,
            Changes =
            [
                .. changes.OrderByDescending(static change => change.Effect).ThenBy(static change => change.Element, StringComparer.Ordinal).Take(ContractComparison.MaxChanges)
                    .Select(static change => new ContractChange(change.Effect, Shorten(change.Element), Shorten(change.Text))),
            ],
            MoreChanges = Math.Max(0, changes.Count - ContractComparison.MaxChanges),
            NotCompared = [.. notCompared.Select(Shorten).Order(StringComparer.Ordinal)],
        };
    }

    private static List<ContractChange> Changes(SchemaFormat format, SchemaElements before, SchemaElements after)
    {
        List<ContractChange> changes = [];
        // Parts of something that came, went or became another thing say nothing new.
        HashSet<string> settled = new(StringComparer.Ordinal);
        foreach (var old in before.Items)
        {
            if (old.Parent is { } parent && settled.Contains(parent))
            {
                settled.Add(old.Key);
            }
            else if (after.Find(old.Key) is not { } next)
            {
                settled.Add(old.Key);
                changes.Add(Removed(format, old));
            }
            else if (old.Type != next.Type)
            {
                settled.Add(old.Key);
                changes.Add(new(TypeChange(format, old.Role, old.Type, next.Type), next.Name, $"The type was {old.Type} and is {next.Type}."));
            }
            else
            {
                changes.AddRange(Changed(format, old, next));
            }
        }

        foreach (var next in after.Items.Where(item => before.Find(item.Key) is null))
        {
            var known = next.Parent is not { } parent || !settled.Contains(parent);
            settled.Add(next.Key);
            if (known)
            {
                changes.Add(next is { Role: SchemaRole.Input, Required: true }
                    ? new(Compatibility.Breaking, next.Name, "New and required.")
                    : new(Compatibility.Compatible, next.Name, "New."));
            }
        }

        return changes;
    }

    private static ContractChange Removed(SchemaFormat format, SchemaElement old)
    {
        if (old.Role == SchemaRole.Input)
        {
            return new(Compatibility.Unknown, old.Name, "Removed. Whether the provider ignores or refuses it is not described.");
        }

        var effect = format switch
        {
            SchemaFormat.Avro => old.HasDefault ? Compatibility.Compatible : Compatibility.Breaking,
            // The reader gets the empty value and does not notice.
            SchemaFormat.Protobuf => Compatibility.Breaking,
            _ => old.Required ? Compatibility.Breaking : old.Type == Answer ? Compatibility.Compatible : Compatibility.Unknown,
        };
        return new(effect, old.Name, effect == Compatibility.Unknown ? "Removed. It was optional, but a consumer can still need it." : "Removed.");
    }

    private static IEnumerable<ContractChange> Changed(SchemaFormat format, SchemaElement old, SchemaElement next)
    {
        // What is allowed now and was not allowed before hurts the one who reads.
        var isOutput = old.Role == SchemaRole.Output;
        var (more, less) = isOutput ? (Compatibility.Breaking, Compatibility.Compatible) : (Compatibility.Compatible, Compatibility.Breaking);
        if (old.Nullable != next.Nullable)
        {
            yield return new(next.Nullable ? more : less, next.Name, next.Nullable ? "Can be null now." : "Cannot be null any more.");
        }

        if (old.Required != next.Required)
        {
            yield return new(next.Required ? less : more, next.Name, next.Required ? "Required now." : "Can be missing now.");
        }

        var (added, removed) = Values(old, next);
        if (added is not null)
        {
            yield return new(
                !isOutput || old.AcceptsNewValues ? Compatibility.Compatible : format == SchemaFormat.Avro ? Compatibility.Breaking : Compatibility.Unknown,
                next.Name,
                $"New values: {added}.");
        }

        if (removed is not null)
        {
            yield return new(less, next.Name, $"Values are not allowed any more: {removed}.");
        }

        if (added is null && removed is null && old.Limits != next.Limits)
        {
            yield return new(Compatibility.Unknown, next.Name, format == SchemaFormat.Protobuf
                ? "A name or a group is different. The binary form is the same, JSON and generated code are not."
                : $"The limits were '{old.Limits}' and are '{next.Limits}'.");
        }
    }

    private static (string? Added, string? Removed) Values(SchemaElement old, SchemaElement next) => (old.Values.Count, next.Values.Count) switch
    {
        (0, 0) => (null, null),
        (0, _) => (null, "all but " + List(next.Values)),
        (_, 0) => ("any", null),
        _ => (List(next.Values.Except(old.Values)), List(old.Values.Except(next.Values))),
    };

    private static string? List(IEnumerable<string> values) => string.Join(", ", values.Take(6)) is { Length: > 0 } text ? text : null;

    private static Compatibility TypeChange(SchemaFormat format, SchemaRole role, string old, string next)
    {
        if (old == "recursive" || next == "recursive" || old.Split('/')[0] == next.Split('/')[0] || (old.StartsWith("one of ", StringComparison.Ordinal) && next.StartsWith("one of ", StringComparison.Ordinal)))
        {
            return Compatibility.Unknown;
        }

        // For a value of the consumer the provider is the reader.
        var (writer, reader) = role == SchemaRole.Output ? (next, old) : (old, next);
        return format switch
        {
            SchemaFormat.Avro => Promotions.Contains((writer.Split('/')[0], reader.Split('/')[0])) ? Compatibility.Compatible : Compatibility.Breaking,
            SchemaFormat.Protobuf => SameBytes.Any(group => group.Contains(old) && group.Contains(next)) ? Compatibility.Unknown : Compatibility.Breaking,
            _ => reader == "any" || (writer.Split('/')[0] == "integer" && reader == "number") ? Compatibility.Compatible
                : writer == "any" ? Compatibility.Unknown : Compatibility.Breaking,
        };
    }

    private static string Shorten(string text) => PlainText.Clean(text) is var clean && clean.Length > MaxText ? clean[..MaxText] + "…" : clean;
}
