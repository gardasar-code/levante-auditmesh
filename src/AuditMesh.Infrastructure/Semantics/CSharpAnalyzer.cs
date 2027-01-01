using System.Collections.Frozen;
using System.Globalization;
using System.Text.RegularExpressions;
using Levante.AuditMesh.Application.Planning;
using Levante.AuditMesh.Application.Semantics;
using Levante.AuditMesh.Domain.Findings;
using Levante.AuditMesh.Infrastructure.Symbols;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Levante.AuditMesh.Infrastructure.Semantics;

/// <summary>
/// Gives the sources to the compiler as text. The project is not evaluated, nothing is emitted or loaded, and packages are not
/// restored: the only references are the libraries of the .NET this process runs on. What needs a package stays unknown.
/// </summary>
public sealed partial class CSharpAnalyzer : ICodeAnalyzer
{
    private const int MaxNotices = 50;


    /// <summary>
    /// Messages a reader can check in the text. All others are left out: without the packages most errors would only say that a
    /// type is unknown.
    /// </summary>
    private static readonly FrozenSet<string> Known =
        FrozenSet.Create("CS0162", "CS0251", "CS0652", "CS0665", "CS1717", "CS1718", "CS4014", "CS8509", "CS8600", "CS8602", "CS8603", "CS8604", "CS8629");

    private static readonly Lazy<IReadOnlyList<MetadataReference>> Libraries = new(static () =>
        [.. ((string?)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES") ?? string.Empty).Split(Path.PathSeparator)
            .Where(static path => FrameworkFolder().IsMatch(path.Replace('\\', '/')))
            .Select(static path => MetadataReference.CreateFromFile(path))]);

    public SourceLanguage Language => SourceLanguage.CSharp;

    public Task<(string? Tool, string? Problem)> DescribeAsync(CancellationToken ct) =>
        Task.FromResult<(string?, string?)>(($"roslyn {typeof(CSharpCompilation).Assembly.GetName().Version} on .NET {Environment.Version}, facts {CodeFacts.CurrentVersion}", null));

    public Task<AnalyzerAnswer> AnalyzeAsync(IReadOnlyList<AnalyzerFile> files, CancellationToken ct) => Task.Run(() => Analyze(files, ct), ct);

    private static AnalyzerAnswer Analyze(IReadOnlyList<AnalyzerFile> files, CancellationToken ct)
    {
        try
        {
            var settings = files.Where(static file => file.Path.EndsWith(".csproj", StringComparison.Ordinal) || file.Path.EndsWith(".props", StringComparison.Ordinal))
                // The nearest file wins: the project, then the shared settings from the inside out.
                .OrderByDescending(static file => file.Path.EndsWith(".csproj", StringComparison.Ordinal)).ThenByDescending(static file => file.Path.Length)
                .Select(static file => file.Text).ToList();
            var parsing = CSharpParseOptions.Default.WithLanguageVersion(LanguageVersion.Preview);
            Dictionary<SyntaxTree, AnalyzerFile> trees = [];
            foreach (var file in files.Where(static file => file.Path.EndsWith(".cs", StringComparison.OrdinalIgnoreCase)))
            {
                trees.Add(CSharpSyntaxTree.ParseText(file.Text, parsing, file.Path, cancellationToken: ct), file);
            }

            List<SyntaxTree> sources = [.. trees.Keys];
            if (IsOn(ImplicitUsings(), settings))
            {
                sources.Add(CSharpSyntaxTree.ParseText(Usings(settings.Any(static text => text.Contains("Microsoft.NET.Sdk.Web", StringComparison.Ordinal))), parsing, cancellationToken: ct));
            }

            var compilation = CSharpCompilation.Create(
                "Audited",
                sources,
                Libraries.Value,
                new CSharpCompilationOptions(
                    sources.Any(static tree => tree.GetRoot().ChildNodes().OfType<GlobalStatementSyntax>().Any()) ? OutputKind.ConsoleApplication : OutputKind.DynamicallyLinkedLibrary,
                    nullableContextOptions: IsOn(Nullable(), settings) ? NullableContextOptions.Enable : NullableContextOptions.Disable,
                    allowUnsafe: true,
                    concurrentBuild: false));
            List<FileFacts> facts = [];
            foreach (var (tree, file) in trees.Where(static item => item.Value.Subject))
            {
                ct.ThrowIfCancellationRequested();
                facts.Add(tree.GetDiagnostics(ct).FirstOrDefault(static item => item.Severity == DiagnosticSeverity.Error) is { } broken
                    ? new FileFacts { Path = file.Path, BrokenLine = Line(broken.Location) }
                    : Describe(file.Path, tree, compilation.GetSemanticModel(tree), trees, ct));
            }

            return new AnalyzerAnswer.Facts(facts);
        }
        catch (InsufficientExecutionStackException)
        {
            return new AnalyzerAnswer.Unavailable("The code is nested too deeply to analyze.");
        }
    }

    private static FileFacts Describe(string path, SyntaxTree tree, SemanticModel model, Dictionary<SyntaxTree, AnalyzerFile> trees, CancellationToken ct)
    {
        var root = tree.GetRoot(ct);
        List<MemberFacts> members = [];
        foreach (var node in root.DescendantNodes().Where(IsMember))
        {
            members.Add(Describe(SymbolReader.FullName(node), node, [node], model, trees, ct));
        }

        List<SyntaxNode> statements = [.. root.ChildNodes().OfType<GlobalStatementSyntax>()];
        if (statements.Count > 0)
        {
            members.Insert(0, Describe(EvidenceAnchor.TopLevel, statements[0], statements, model, trees, ct));
        }

        return new FileFacts
        {
            Path = path,
            Members = [.. members.OrderBy(static item => item.StartLine).ThenByDescending(static item => item.EndLine)],
            Notices = [.. model.GetDiagnostics(cancellationToken: ct).Where(static item => Known.Contains(item.Id)).OrderBy(static item => item.Location.SourceSpan.Start)
                .Take(MaxNotices).Select(static item => new NoticeFacts(Line(item.Location), item.Id, item.GetMessage(CultureInfo.InvariantCulture)))],
        };
    }

    private static MemberFacts Describe(
        string name, SyntaxNode first, IReadOnlyList<SyntaxNode> nodes, SemanticModel model, Dictionary<SyntaxTree, AnalyzerFile> trees, CancellationToken ct)
    {
        List<PlaceFacts> calls = [];
        List<StateFacts> state = [];
        var flow = new FlowFacts();
        // Local functions are described on their own.
        foreach (var node in nodes.SelectMany(root => root.DescendantNodes(item => item == root || !IsMember(item)).Where(static item => !IsMember(item))))
        {
            flow = Count(flow, node);
            if (node is not (SimpleNameSyntax or BaseObjectCreationExpressionSyntax or ConstructorInitializerSyntax))
            {
                continue;
            }

            // Without the packages an overload can stay undecided. One candidate is still a name in this code.
            var info = model.GetSymbolInfo(node, ct);
            var symbol = info.Symbol ?? (info.CandidateSymbols is [var only] ? only : null);
            switch (symbol?.OriginalDefinition)
            {
                case IMethodSymbol method when Find(method.ReducedFrom ?? method) is { } target:
                    calls.Add(new PlaceFacts(Line(node.GetLocation()), trees[target.SyntaxTree].Path, SymbolReader.FullName(target)));
                    break;
                case IFieldSymbol { IsConst: false } or IPropertySymbol when Find(symbol.OriginalDefinition) is { } target:
                    state.Add(new StateFacts(Line(node.GetLocation()), SymbolReader.FullName(target), IsWritten(node), node.Ancestors().TakeWhile(item => !IsMember(item)).OfType<LockStatementSyntax>().Any()));
                    break;
            }
        }

        return new MemberFacts
        {
            Name = name,
            StartLine = Line(first.GetLocation()),
            EndLine = nodes[^1].GetLocation().GetLineSpan().EndLinePosition.Line + 1,
            Flow = flow,
            Calls = [.. calls.Distinct()],
            State = [.. state.Distinct()],
        };

        // A constructor nobody wrote leads to its type.
        SyntaxNode? Find(ISymbol item) =>
            (item.DeclaringSyntaxReferences.FirstOrDefault() ?? (item is IMethodSymbol { MethodKind: MethodKind.Constructor } ? item.ContainingType.DeclaringSyntaxReferences.FirstOrDefault() : null))
                ?.GetSyntax(ct) is { } node && trees.ContainsKey(node.SyntaxTree) ? node : null;
    }

    /// <summary>Something with a body of its own.</summary>
    private static bool IsMember(SyntaxNode node) => node is BaseMethodDeclarationSyntax or BasePropertyDeclarationSyntax or LocalFunctionStatementSyntax && SymbolReader.Name(node) is not null;

    private static FlowFacts Count(FlowFacts flow, SyntaxNode node) => node switch
    {
        IfStatementSyntax or ConditionalExpressionSyntax or SwitchLabelSyntax or SwitchExpressionArmSyntax or ConditionalAccessExpressionSyntax => flow with { Branches = flow.Branches + 1 },
        BinaryExpressionSyntax { RawKind: (int)SyntaxKind.LogicalAndExpression or (int)SyntaxKind.LogicalOrExpression or (int)SyntaxKind.CoalesceExpression } => flow with { Branches = flow.Branches + 1 },
        CommonForEachStatementSyntax or ForStatementSyntax or WhileStatementSyntax or DoStatementSyntax => flow with { Loops = flow.Loops + 1 },
        ReturnStatementSyntax or ThrowStatementSyntax or ThrowExpressionSyntax => flow with { Exits = flow.Exits + 1 },
        AwaitExpressionSyntax => flow with { Awaits = flow.Awaits + 1 },
        CatchClauseSyntax => flow with { Catches = flow.Catches + 1 },
        LockStatementSyntax => flow with { Locks = flow.Locks + 1 },
        _ => flow,
    };

    /// <summary>The name is what an assignment changes: <c>count++</c>, <c>this.count = 1</c>, <c>ref count</c>.</summary>
    private static bool IsWritten(SyntaxNode name)
    {
        var target = name;
        while (target.Parent is MemberAccessExpressionSyntax access && access.Name == target)
        {
            target = access;
        }

        return target.Parent switch
        {
            AssignmentExpressionSyntax assignment => assignment.Left == target,
            PrefixUnaryExpressionSyntax { RawKind: (int)SyntaxKind.PreIncrementExpression or (int)SyntaxKind.PreDecrementExpression } => true,
            PostfixUnaryExpressionSyntax { RawKind: (int)SyntaxKind.PostIncrementExpression or (int)SyntaxKind.PostDecrementExpression } => true,
            ArgumentSyntax argument => argument.RefKindKeyword.RawKind is (int)SyntaxKind.RefKeyword or (int)SyntaxKind.OutKeyword,
            _ => false,
        };
    }

    private static int Line(Location location) => location.GetLineSpan().StartLinePosition.Line + 1;

    private static bool IsOn(Regex setting, IReadOnlyList<string> texts) =>
        texts.Select(text => setting.Match(text)).FirstOrDefault(static match => match.Success) is { } found && found.Groups[1].Value.Trim() is "enable" or "true";

    /// <summary>What the SDK would write.</summary>
    private static string Usings(bool web) => string.Concat(
        ((string[])["System", "System.Collections.Generic", "System.IO", "System.Linq", "System.Net.Http", "System.Threading", "System.Threading.Tasks",
            .. web ? (string[])["System.Net.Http.Json", "Microsoft.AspNetCore.Builder", "Microsoft.AspNetCore.Hosting", "Microsoft.AspNetCore.Http",
                "Microsoft.AspNetCore.Routing", "Microsoft.Extensions.Configuration", "Microsoft.Extensions.DependencyInjection", "Microsoft.Extensions.Hosting",
                "Microsoft.Extensions.Logging"] : []])
        .Select(static name => $"global using global::{name};\n"));

    [GeneratedRegex(@"/(shared/)?Microsoft\.(NETCore|AspNetCore)\.App(/|\.Ref/|\.Runtime)", RegexOptions.NonBacktracking)]
    private static partial Regex FrameworkFolder();

    [GeneratedRegex(@"<ImplicitUsings>([^<]*)</ImplicitUsings>", RegexOptions.NonBacktracking)]
    private static partial Regex ImplicitUsings();

    [GeneratedRegex(@"<Nullable>([^<]*)</Nullable>", RegexOptions.NonBacktracking)]
    private static partial Regex Nullable();
}
