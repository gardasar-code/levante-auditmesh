using System.Globalization;
using System.Text.Json;
using Levante.AuditMesh.Application.Contracts;
using YamlDotNet.Core;
using YamlDotNet.Core.Events;

namespace Levante.AuditMesh.Infrastructure.Contracts;

/// <summary>
/// Goes through the events of the parser and never builds its object tree: a few brackets could end the process there, and a few aliases
/// could describe gigabytes.
/// </summary>
public sealed class YamlDocuments : IYamlDocuments
{
    /// <summary>The limit of a JSON document.</summary>
    private const int MaxDepth = 64;

    public JsonElement ToJson(string text)
    {
        var buffer = new MemoryStream();
        try
        {
            using var json = new Utf8JsonWriter(buffer);
            var parser = new Parser(new StringReader(text));
            // For every open mapping: whether a key comes next. Null for a sequence.
            var open = new Stack<bool?>();
            var documents = 0;
            while (parser.MoveNext())
            {
                switch (parser.Current)
                {
                    case AnchorAlias or NodeEvent { Anchor.IsEmpty: false }:
                        throw new FormatException("Anchors and aliases are not supported.");
                    case DocumentStart when ++documents > 1:
                        throw new FormatException("One document is expected.");
                    case MappingStart or SequenceStart when open.Count >= MaxDepth:
                        throw new FormatException("The document is nested too deeply.");
                    case MappingStart:
                        BeginValue(open);
                        json.WriteStartObject();
                        open.Push(true);
                        break;
                    case SequenceStart:
                        BeginValue(open);
                        json.WriteStartArray();
                        open.Push(null);
                        break;
                    case MappingEnd:
                        open.Pop();
                        json.WriteEndObject();
                        break;
                    case SequenceEnd:
                        open.Pop();
                        json.WriteEndArray();
                        break;
                    case Scalar scalar when open.TryPeek(out var isKey) && isKey == true:
                        open.Pop();
                        open.Push(false);
                        json.WritePropertyName(scalar.Value);
                        break;
                    case Scalar scalar:
                        BeginValue(open);
                        WriteValue(json, scalar);
                        break;
                }
            }
        }
        catch (YamlException exception)
        {
            throw new FormatException($"Line {exception.Start.Line} is not valid YAML.", exception);
        }

        if (buffer.Length == 0)
        {
            throw new FormatException("The document is empty.");
        }

        using var document = JsonDocument.Parse(buffer.GetBuffer().AsMemory(0, (int)buffer.Length), new JsonDocumentOptions { MaxDepth = MaxDepth + 1 });
        return document.RootElement.Clone();
    }

    /// <summary>After a value of a mapping a key comes next.</summary>
    private static void BeginValue(Stack<bool?> open)
    {
        if (open.TryPeek(out var isKey) && isKey is { } expected)
        {
            if (expected)
            {
                throw new FormatException("A key that is not a text is not supported.");
            }

            open.Pop();
            open.Push(true);
        }
    }

    private static void WriteValue(Utf8JsonWriter json, Scalar scalar)
    {
        var text = scalar.Value;
        if (scalar.Style != ScalarStyle.Plain)
        {
            json.WriteStringValue(text);
        }
        else if (text is "" or "~" or "null" or "Null" or "NULL")
        {
            json.WriteNullValue();
        }
        else if (text is "true" or "True" or "TRUE" or "false" or "False" or "FALSE")
        {
            json.WriteBooleanValue(text[0] is 't' or 'T');
        }
        else if (long.TryParse(text, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var number))
        {
            json.WriteNumberValue(number);
        }
        else
        {
            // A version such as 1.10 must stay a text. Limits are compared as texts too.
            json.WriteStringValue(text);
        }
    }
}
