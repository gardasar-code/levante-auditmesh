using System.Globalization;
using Levante.AuditMesh.Domain.Graph;

namespace Levante.AuditMesh.Application.Contracts;

/// <summary>
/// Reads <c>.proto</c> files as text: no compiler is started and no file is loaded from anywhere. Messages can be declared in any file of
/// the repository, so contracts are put together when all files are read.
/// </summary>
public sealed class ProtoReader
{
    private const int MaxNesting = 32;

    private readonly Dictionary<string, Declaration> _types = new(StringComparer.Ordinal);
    private readonly List<Service> _services = [];

    /// <summary>Full names of the declared services.</summary>
    public IEnumerable<string> Services => _services.Select(static item => item.Name).Distinct();

    /// <exception cref="FormatException">The text is not a <c>.proto</c> file.</exception>
    public void Read(string path, string text) => new Parser(this, path, ProtoTokens.Read(text)).File();

    public IEnumerable<ContractSchema> Schemas()
    {
        var budget = new SchemaBudget();
        foreach (var service in _services)
        {
            var elements = new SchemaElements(budget);
            foreach (var method in service.Methods)
            {
                elements.Add(new SchemaElement
                {
                    Key = method.Name,
                    Name = method.Name,
                    Role = SchemaRole.Output,
                    Type = (method.StreamsIn, method.StreamsOut) switch
                    {
                        (false, false) => "method",
                        (true, false) => "method with a stream of requests",
                        (false, true) => "method with a stream of answers",
                        _ => "method with streams",
                    },
                    Required = true,
                });
                Fields(elements, method.Input, service.Name, method.Name + " request", method.Name, SchemaRole.Input, []);
                Fields(elements, method.Output, service.Name, method.Name + " response", method.Name, SchemaRole.Output, []);
            }

            yield return new ContractSchema { Type = ContractType.Grpc, Contract = service.Name, Format = SchemaFormat.Protobuf, Path = service.Path, Line = service.Line, Elements = elements };
        }
    }

    private void Fields(SchemaElements elements, string type, string scope, string key, string parent, SchemaRole role, List<string> open, string? name = null)
    {
        name ??= key;
        var declared = Find(type, scope);
        if (name == key && !elements.Add(new SchemaElement { Key = key, Parent = parent, Name = name, Role = role, Type = "message", Required = true, Limits = declared?.Name ?? type }))
        {
            return;
        }

        if (declared is null)
        {
            // The common types are the same everywhere.
            if (!type.TrimStart('.').StartsWith("google.protobuf.", StringComparison.Ordinal))
            {
                elements.Skip($"{name}: The type {type} is not declared in the repository.");
            }

            return;
        }

        foreach (var problem in declared.NotUnderstood)
        {
            elements.Skip($"{declared.Name}: {problem}");
        }

        if (open.Contains(declared.Name))
        {
            // Its fields are compared where it stands for the first time.
            return;
        }

        if (open.Count > SchemaElements.MaxDepth)
        {
            elements.Skip($"{name}: The message is nested too deeply.");
            return;
        }

        open.Add(declared.Name);
        foreach (var field in declared.Fields)
        {
            var target = ProtoTokens.IsScalar(field.Type) ? null : Find(field.Type, declared.Name);
            var kind = target is { IsEnum: true } ? "enum" : ProtoTokens.IsScalar(field.Type) ? field.Type : "message";
            var own = $"{key}.{field.Number.ToString(CultureInfo.InvariantCulture)}";
            var ownName = $"{name}.{field.Name}";
            var added = elements.Add(new SchemaElement
            {
                Key = own,
                Parent = key,
                Name = ownName,
                Role = role,
                Type = field.Label switch { "repeated" => $"repeated {kind}", "map" => $"map of {field.KeyType} to {kind}", _ => kind },
                Required = field.Label == "required",
                Values = target is { IsEnum: true } values ? [.. values.Fields.Select(static item => item.Number.ToString(CultureInfo.InvariantCulture))] : [],
                Limits = string.Join("; ", ((string?[])
                [
                    $"name {field.Name}",
                    field.OneOf is null ? null : $"one of {field.OneOf}",
                    kind == "message" ? $"type {target?.Name ?? field.Type}" : null,
                    .. target is { IsEnum: true } names ? names.Fields.Select(static item => $"{item.Number} {item.Name}") : [],
                ]).OfType<string>()),
            });
            if (added && kind == "message")
            {
                Fields(elements, field.Type, declared.Name, own, key, role, open, ownName);
            }
        }

        open.RemoveAt(open.Count - 1);
    }

    /// <summary>The innermost scope wins, as in the compiler.</summary>
    private Declaration? Find(string type, string scope)
    {
        if (type.StartsWith('.'))
        {
            return _types.GetValueOrDefault(type[1..]);
        }

        for (; ; scope = scope.Contains('.', StringComparison.Ordinal) ? scope[..scope.LastIndexOf('.')] : string.Empty)
        {
            if (_types.TryGetValue(scope.Length == 0 ? type : $"{scope}.{type}", out var found))
            {
                return found;
            }

            if (scope.Length == 0)
            {
                return null;
            }
        }
    }

    private sealed record Field(string Name, int Number, string Type, string? Label, string? KeyType, string? OneOf);

    private sealed record Declaration(string Name, bool IsEnum)
    {
        public List<Field> Fields { get; } = [];

        public HashSet<string> NotUnderstood { get; } = new(StringComparer.Ordinal);
    }

    private sealed record Method(string Name, string Input, bool StreamsIn, string Output, bool StreamsOut);

    private sealed record Service(string Name, string Path, int Line)
    {
        public List<Method> Methods { get; } = [];
    }

    private sealed class Parser(ProtoReader reader, string path, IReadOnlyList<ProtoToken> tokens)
    {
        private int _next;
        private string _package = string.Empty;

        private string Current => _next < tokens.Count ? tokens[_next].Text : string.Empty;

        public void File()
        {
            while (_next < tokens.Count)
            {
                switch (Take())
                {
                    case "package":
                        _package = Take();
                        Expect(";");
                        break;
                    case "message":
                        Message(_package, 0);
                        break;
                    case "enum":
                        Enumeration(_package);
                        break;
                    case "service":
                        ServiceBody();
                        break;
                    case "extend":
                        Take();
                        Block();
                        break;
                    case "syntax" or "edition" or "import" or "option":
                        Statement();
                        break;
                    case ";":
                        break;
                    default:
                        throw Unexpected();
                }
            }
        }

        private void Message(string scope, int depth)
        {
            if (depth > MaxNesting)
            {
                throw new FormatException("Messages are nested too deeply.");
            }

            var message = Declare(scope, isEnum: false);
            Expect("{");
            Body(message, null, depth);
        }

        private void Body(Declaration message, string? oneOf, int depth)
        {
            while (Current != "}")
            {
                switch (Current)
                {
                    case ";":
                        Take();
                        break;
                    case "message" when IsBlock():
                        Take();
                        Message(message.Name, depth + 1);
                        break;
                    case "enum" when IsBlock():
                        Take();
                        Enumeration(message.Name);
                        break;
                    case "oneof" when IsBlock():
                        Take();
                        var name = Take();
                        Expect("{");
                        Body(message, name, depth);
                        break;
                    case "extend" when Peek(2) == "{":
                        Take();
                        Take();
                        Block();
                        message.NotUnderstood.Add("Extensions are not compared.");
                        break;
                    case "extensions":
                        message.NotUnderstood.Add("Extensions are not compared.");
                        Statement();
                        break;
                    case "reserved" or "option":
                        Statement();
                        break;
                    default:
                        FieldLine(message, oneOf);
                        break;
                }
            }

            Take();
        }

        private void FieldLine(Declaration message, string? oneOf)
        {
            var label = Current is "optional" or "repeated" or "required" ? Take() : null;
            string? key = null;
            var type = Take();
            if (type == "map" && Current == "<")
            {
                Take();
                key = Take();
                Expect(",");
                type = Take();
                Expect(">");
                label = "map";
            }

            var name = Take();
            Expect("=");
            if (!int.TryParse(Take(), NumberStyles.None, CultureInfo.InvariantCulture, out var number))
            {
                throw Unexpected();
            }

            if (type == "group")
            {
                message.NotUnderstood.Add($"The group {name} is not compared.");
                Block();
                return;
            }

            Options();
            Expect(";");
            message.Fields.Add(new Field(name, number, type, label, key, oneOf));
        }

        private void Enumeration(string scope)
        {
            var values = Declare(scope, isEnum: true);
            Expect("{");
            while (Current != "}")
            {
                if (Current is "option" or "reserved" && Peek(1) != "=")
                {
                    Statement();
                    continue;
                }

                if (Current == ";")
                {
                    Take();
                    continue;
                }

                var name = Take();
                Expect("=");
                var sign = Current == "-" ? Take() : string.Empty;
                var number = Take();
                if (!int.TryParse(sign + number, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var value))
                {
                    // Written as a hexadecimal number, for example.
                    values.NotUnderstood.Add($"The number of {name} is not understood.");
                }

                Options();
                Expect(";");
                values.Fields.Add(new Field(name, value, "enum", null, null, null));
            }

            Take();
        }

        private void ServiceBody()
        {
            var line = tokens[_next - 1].Line;
            var service = new Service(Full(_package, Take()), path, line);
            Expect("{");
            while (Current != "}")
            {
                switch (Take())
                {
                    case "rpc":
                        var name = Take();
                        var (input, streamsIn) = Argument();
                        Expect("returns");
                        var (output, streamsOut) = Argument();
                        if (Current == "{")
                        {
                            Block();
                        }
                        else
                        {
                            Expect(";");
                        }

                        service.Methods.Add(new Method(name, input, streamsIn, output, streamsOut));
                        break;
                    case "option":
                        Statement();
                        break;
                    case ";":
                        break;
                    default:
                        throw Unexpected();
                }
            }

            Take();
            reader._services.Add(service);
        }

        private (string Type, bool Stream) Argument()
        {
            Expect("(");
            var stream = Current == "stream" && Peek(1) != ")";
            if (stream)
            {
                Take();
            }

            var type = Take();
            Expect(")");
            return (type, stream);
        }

        private Declaration Declare(string scope, bool isEnum)
        {
            var declared = new Declaration(Full(scope, Take()), isEnum);
            if (!reader._types.TryAdd(declared.Name, declared))
            {
                // Copies of a file in one repository. Which one a service means is not known here.
                reader._types[declared.Name].NotUnderstood.Add("It is declared more than once.");
            }

            return declared;
        }

        private static string Full(string scope, string name) => scope.Length == 0 ? name : $"{scope}.{name}";

        private bool IsBlock() => Peek(2) == "{";

        private string Peek(int offset) => _next + offset < tokens.Count ? tokens[_next + offset].Text : string.Empty;

        private string Take() => _next < tokens.Count ? tokens[_next++].Text : throw new FormatException("The file ends too early.");

        private void Expect(string text)
        {
            if (Take() != text)
            {
                throw Unexpected();
            }
        }

        private void Options()
        {
            if (Current == "[")
            {
                Skip("[", "]");
            }
        }

        private void Statement()
        {
            while (Current != ";")
            {
                if (Current == "{")
                {
                    Skip("{", "}");
                }
                else
                {
                    Take();
                }
            }

            Take();
        }

        private void Block()
        {
            while (Current != "{")
            {
                Take();
            }

            Skip("{", "}");
        }

        private void Skip(string open, string close)
        {
            var depth = 0;
            do
            {
                var text = Take();
                depth += text == open ? 1 : text == close ? -1 : 0;
            }
            while (depth > 0);
        }

        private FormatException Unexpected() => new($"Line {tokens[Math.Clamp(_next - 1, 0, tokens.Count - 1)].Line} is not understood.");
    }
}

/// <param name="Text">A word, a number, a sign, or a quote for any string.</param>
/// <param name="Line">Its line.</param>
internal readonly record struct ProtoToken(string Text, int Line);

internal static class ProtoTokens
{
    private static readonly HashSet<string> Scalars = new(StringComparer.Ordinal)
    {
        "double", "float", "int32", "int64", "uint32", "uint64", "sint32", "sint64", "fixed32", "fixed64", "sfixed32", "sfixed64", "bool", "string", "bytes",
    };

    public static bool IsScalar(string type) => Scalars.Contains(type);

    public static IReadOnlyList<ProtoToken> Read(string text)
    {
        List<ProtoToken> tokens = [];
        var line = 1;
        for (var index = 0; index < text.Length;)
        {
            var symbol = text[index];
            if (symbol == '\n')
            {
                line++;
                index++;
            }
            else if (char.IsWhiteSpace(symbol))
            {
                index++;
            }
            else if (text.AsSpan(index).StartsWith("//"))
            {
                index = text.IndexOf('\n', index) is var end and >= 0 ? end : text.Length;
            }
            else if (text.AsSpan(index).StartsWith("/*"))
            {
                var end = text.IndexOf("*/", index + 2, StringComparison.Ordinal);
                end = end < 0 ? throw new FormatException("A comment has no end.") : end + 2;
                line += text.AsSpan(index, end - index).Count('\n');
                index = end;
            }
            else if (symbol is '"' or '\'')
            {
                var end = index + 1;
                while (end < text.Length && text[end] != symbol && text[end] != '\n')
                {
                    end += text[end] == '\\' ? 2 : 1;
                }

                if (end >= text.Length || text[end] == '\n')
                {
                    throw new FormatException($"Line {line}: A text has no end.");
                }

                tokens.Add(new ProtoToken("\"", line));
                index = end + 1;
            }
            else if (IsWord(symbol))
            {
                var end = index;
                while (end < text.Length && IsWord(text[end]))
                {
                    end++;
                }

                tokens.Add(new ProtoToken(text[index..end], line));
                index = end;
            }
            else
            {
                tokens.Add(new ProtoToken(symbol.ToString(), line));
                index++;
            }
        }

        return tokens;
    }

    private static bool IsWord(char symbol) => char.IsAsciiLetterOrDigit(symbol) || symbol is '_' or '.';
}
