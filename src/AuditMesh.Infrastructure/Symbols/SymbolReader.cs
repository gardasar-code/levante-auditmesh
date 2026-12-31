using Levante.AuditMesh.Application.Agents;
using Levante.AuditMesh.Application.Planning;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Levante.AuditMesh.Infrastructure.Symbols;

/// <summary>Reads the syntax only. Nothing is compiled or loaded.</summary>
public sealed class SymbolReader : ISymbolReader
{
    public string? Find(string path, string text, string symbol, int startLine, int endLine)
    {
        if (FileClassifier.LanguageOf(path) != SourceLanguage.CSharp)
        {
            // There is no parser for other languages yet. The name was already found in the text.
            return symbol;
        }

        var tree = CSharpSyntaxTree.ParseText(text);
        var wanted = symbol.Split('.', StringSplitOptions.RemoveEmptyEntries);
        return tree.GetRoot().DescendantNodes()
            .Where(node => Name(node) is not null && Touches(tree.GetLineSpan(node.FullSpan), startLine, endLine))
            .Select(static node => FullName(node))
            // The full name ends with the quoted one: "Take", "Stock.Take" and "Shop.Stock.Take" are the same place.
            .Where(name => name.Split('.').TakeLast(wanted.Length).SequenceEqual(wanted))
            .OrderByDescending(static name => name.Length)
            .FirstOrDefault();
    }

    public (int StartLine, int EndLine)? Locate(string path, string text, string symbol)
    {
        if (FileClassifier.LanguageOf(path) != SourceLanguage.CSharp)
        {
            // Without a parser: from the first line with the name to the end of the file.
            var name = symbol[(symbol.LastIndexOf('.') + 1)..];
            var lines = text.TrimEnd().Split('\n');
            var start = Array.FindIndex(lines, line => line.Contains(name, StringComparison.Ordinal));
            return start < 0 ? null : (start + 1, Math.Min(lines.Length, start + 200));
        }

        var tree = CSharpSyntaxTree.ParseText(text);
        var node = tree.GetRoot().DescendantNodes().FirstOrDefault(item => Name(item) is not null
            && FullName(item) == symbol);
        if (node is null)
        {
            return null;
        }

        var span = tree.GetLineSpan(node.Span);
        return (span.StartLinePosition.Line + 1, span.EndLinePosition.Line + 1);
    }

    private static bool Touches(FileLinePositionSpan span, int startLine, int endLine) =>
        span.StartLinePosition.Line + 1 <= endLine && span.EndLinePosition.Line + 1 >= startLine;

    /// <summary>The name of the innermost declaration around a node, the way a finding quotes it.</summary>
    internal static string FullName(SyntaxNode node) => string.Join('.', node.AncestorsAndSelf().Select(Name).OfType<string>().Reverse());

    internal static string? Name(SyntaxNode node) => node switch
    {
        BaseNamespaceDeclarationSyntax item => item.Name.ToString(),
        BaseTypeDeclarationSyntax item => item.Identifier.ValueText,
        DelegateDeclarationSyntax item => item.Identifier.ValueText,
        MethodDeclarationSyntax item => item.Identifier.ValueText,
        ConstructorDeclarationSyntax item => item.Identifier.ValueText,
        PropertyDeclarationSyntax item => item.Identifier.ValueText,
        EventDeclarationSyntax item => item.Identifier.ValueText,
        LocalFunctionStatementSyntax item => item.Identifier.ValueText,
        EnumMemberDeclarationSyntax item => item.Identifier.ValueText,
        VariableDeclaratorSyntax { Parent.Parent: BaseFieldDeclarationSyntax } item => item.Identifier.ValueText,
        _ => null,
    };
}
