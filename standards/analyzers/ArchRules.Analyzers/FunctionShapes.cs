using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace ArchRules.Analyzers;

internal sealed class FunctionInfo
{
    public FunctionInfo(string name, Location location, int bodyLines)
    {
        Name = name;
        Location = location;
        BodyLines = bodyLines;
    }

    public string Name { get; }
    public Location Location { get; }
    public int BodyLines { get; }
}

/// <summary>
/// A "function" is a named, hand-written body: methods, local functions, operators, constructors,
/// destructors, and properties/indexers/events with written accessor bodies.
/// Lambdas, anonymous methods, auto-properties and bodiless declarations are not functions.
/// </summary>
internal static class FunctionShapes
{
    public static readonly ImmutableArray<SyntaxKind> Kinds = ImmutableArray.Create(
        SyntaxKind.MethodDeclaration,
        SyntaxKind.LocalFunctionStatement,
        SyntaxKind.OperatorDeclaration,
        SyntaxKind.ConversionOperatorDeclaration,
        SyntaxKind.ConstructorDeclaration,
        SyntaxKind.DestructorDeclaration,
        SyntaxKind.PropertyDeclaration,
        SyntaxKind.IndexerDeclaration,
        SyntaxKind.EventDeclaration);

    public static FunctionInfo? Describe(SyntaxNode node)
    {
        var bodies = Bodies(node).OfType<SyntaxNode>().ToList();
        if (bodies.Count == 0)
        {
            return null;
        }

        var token = NameToken(node);
        var lines = bodies.Sum(body => LineCounter.BodyLines(body));
        return new FunctionInfo(token.ValueText, token.GetLocation(), lines);
    }

    private static IEnumerable<SyntaxNode?> Bodies(SyntaxNode node) => node switch
    {
        BaseMethodDeclarationSyntax m => new[] { m.Body ?? (SyntaxNode?)m.ExpressionBody },
        LocalFunctionStatementSyntax f => new[] { f.Body ?? (SyntaxNode?)f.ExpressionBody },
        PropertyDeclarationSyntax { ExpressionBody: { } arrow } => new SyntaxNode?[] { arrow },
        IndexerDeclarationSyntax { ExpressionBody: { } arrow } => new SyntaxNode?[] { arrow },
        BasePropertyDeclarationSyntax { AccessorList: { } list } =>
            list.Accessors.Select(a => a.Body ?? (SyntaxNode?)a.ExpressionBody),
        _ => Enumerable.Empty<SyntaxNode?>(),
    };

    private static SyntaxToken NameToken(SyntaxNode node) => node switch
    {
        MethodDeclarationSyntax m => m.Identifier,
        LocalFunctionStatementSyntax f => f.Identifier,
        OperatorDeclarationSyntax o => o.OperatorToken,
        ConversionOperatorDeclarationSyntax c => c.ImplicitOrExplicitKeyword,
        ConstructorDeclarationSyntax c => c.Identifier,
        DestructorDeclarationSyntax d => d.Identifier,
        PropertyDeclarationSyntax p => p.Identifier,
        IndexerDeclarationSyntax i => i.ThisKeyword,
        EventDeclarationSyntax e => e.Identifier,
        _ => node.GetFirstToken(),
    };
}
