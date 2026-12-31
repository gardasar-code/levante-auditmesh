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
            .Select(static node => string.Join('.', node.AncestorsAndSelf().Select(Name).OfType<string>().Reverse()))
            // The full name ends with the quoted one: "Take", "Stock.Take" and "Shop.Stock.Take" are the same place.
            .Where(name => name.Split('.').TakeLast(wanted.Length).SequenceEqual(wanted))
            .OrderByDescending(static name => name.Length)
            .FirstOrDefault();
    }

    private static bool Touches(FileLinePositionSpan span, int startLine, int endLine) =>
        span.StartLinePosition.Line + 1 <= endLine && span.EndLinePosition.Line + 1 >= startLine;

    private static string? Name(SyntaxNode node) => node switch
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
