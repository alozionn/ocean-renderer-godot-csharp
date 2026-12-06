using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using System.Threading;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;

namespace ArchRules.Analyzers;

/// <summary>
/// ARCH018: a method or property whose whole body is one call to our own code, passing on only parameters, fields,
/// properties and constants (or a new object made of those). It adds a name and a hop, nothing else.
/// </summary>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class ForwardingRulesAnalyzer : DiagnosticAnalyzer
{
    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics { get; } =
        ImmutableArray.Create(Descriptors.Forwarding);

    public override void Initialize(AnalysisContext context)
    {
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
        context.EnableConcurrentExecution();
        context.RegisterSyntaxNodeAction(
            AnalyzeMember,
            SyntaxKind.MethodDeclaration,
            SyntaxKind.LocalFunctionStatement,
            SyntaxKind.PropertyDeclaration,
            SyntaxKind.IndexerDeclaration);
    }

    /// <summary>Overrides and interface implementations are exempt: their signature is imposed.</summary>
    private static void AnalyzeMember(SyntaxNodeAnalysisContext context)
    {
        var expression = OnlyExpression(context.Node);
        var target = expression is null ? null : Target(expression, context.SemanticModel, context.CancellationToken);
        var info = FunctionShapes.Describe(context.Node);
        if (target is null || info is null)
        {
            return;
        }

        var symbol = context.SemanticModel.GetDeclaredSymbol(context.Node, context.CancellationToken);
        if (symbol is not null && !symbol.IsOverride && !Symbols.ImplementsInterface(symbol))
        {
            context.ReportDiagnostic(Diagnostic.Create(Descriptors.Forwarding, info.Location, info.Name, target.Name));
        }
    }

    /// <summary>
    /// The single expression a body evaluates: <c>=> x</c>, <c>{ return x; }</c>, <c>{ x; }</c> or a lone getter.
    /// </summary>
    private static ExpressionSyntax? OnlyExpression(SyntaxNode node)
    {
        var body = node switch
        {
            BaseMethodDeclarationSyntax m => m.Body ?? (SyntaxNode?)m.ExpressionBody,
            LocalFunctionStatementSyntax f => f.Body ?? (SyntaxNode?)f.ExpressionBody,
            PropertyDeclarationSyntax { ExpressionBody: { } arrow } => arrow,
            IndexerDeclarationSyntax { ExpressionBody: { } arrow } => arrow,
            BasePropertyDeclarationSyntax { AccessorList.Accessors: { Count: 1 } accessors }
                when accessors[0].IsKind(SyntaxKind.GetAccessorDeclaration)
                => accessors[0].Body ?? (SyntaxNode?)accessors[0].ExpressionBody,
            _ => null,
        };
        var only = body is BlockSyntax { Statements.Count: 1 } block ? block.Statements[0] : body;
        return Unwrapped(only switch
        {
            ArrowExpressionClauseSyntax arrow => arrow.Expression,
            ReturnStatementSyntax ret => ret.Expression,
            ExpressionStatementSyntax statement => statement.Expression,
            _ => null,
        });
    }

    /// <summary><c>await</c>, a cast or parentheses around the call change nothing: it still only forwards.</summary>
    private static ExpressionSyntax? Unwrapped(ExpressionSyntax? expression) => expression switch
    {
        AwaitExpressionSyntax wait => Unwrapped(wait.Expression),
        CastExpressionSyntax cast => Unwrapped(cast.Expression),
        ParenthesizedExpressionSyntax parens => Unwrapped(parens.Expression),
        _ => expression,
    };

    /// <summary>
    /// The own method or property the expression calls, when the call adds no logic: its receiver and arguments are
    /// all plain. Calls into other assemblies (BCL, Godot, R3) are what a function is for.
    /// </summary>
    private static ISymbol? Target(ExpressionSyntax expression, SemanticModel model, CancellationToken token)
    {
        var symbol = model.GetSymbolInfo(expression, token).Symbol;
        var own = symbol is IMethodSymbol or IPropertySymbol
            && SymbolEqualityComparer.Default.Equals(symbol.ContainingAssembly, model.Compilation.Assembly);
        IEnumerable<ExpressionSyntax?>? parts = expression switch
        {
            InvocationExpressionSyntax call => call.ArgumentList.Arguments
                .Select(argument => (ExpressionSyntax?)argument.Expression)
                .Append((call.Expression as MemberAccessExpressionSyntax)?.Expression),
            MemberAccessExpressionSyntax access => new[] { access.Expression },
            SimpleNameSyntax => Enumerable.Empty<ExpressionSyntax?>(),
            _ => null,
        };
        return own && parts is not null && parts.All(part => part is null || Plain(part, model, token)) ? symbol : null;
    }

    /// <summary>
    /// No logic: a literal or constant, <c>this</c>, a parameter, local, field, property or type (and member chains
    /// of those), or a new object built from plain arguments.
    /// </summary>
    private static bool Plain(ExpressionSyntax expression, SemanticModel model, CancellationToken token)
    {
        if (expression is BaseObjectCreationExpressionSyntax { Initializer: null } creation)
        {
            return creation.ArgumentList?.Arguments.All(a => Plain(a.Expression, model, token)) ?? true;
        }

        if (expression is MemberAccessExpressionSyntax access && !Plain(access.Expression, model, token))
        {
            return false;
        }

        var named = expression is SimpleNameSyntax or MemberAccessExpressionSyntax
            && model.GetSymbolInfo(expression, token).Symbol is IParameterSymbol or ILocalSymbol or IFieldSymbol
                or IPropertySymbol or INamedTypeSymbol or INamespaceSymbol;
        return named
            || expression is ThisExpressionSyntax or BaseExpressionSyntax or LiteralExpressionSyntax
            || model.GetConstantValue(expression, token).HasValue;
    }
}
