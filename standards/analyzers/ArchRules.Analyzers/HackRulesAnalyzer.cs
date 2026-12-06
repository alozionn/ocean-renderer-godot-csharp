using System.Collections.Immutable;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;

namespace ArchRules.Analyzers;

/// <summary>
/// The quick hacks a machine can see: ARCH016 (an empty catch, or a catch-all that neither rethrows nor touches the
/// exception), ARCH017 (the null-forgiving operator). Shortcuts that need judgment stay a review matter.
/// </summary>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class HackRulesAnalyzer : DiagnosticAnalyzer
{
    private static readonly ImmutableHashSet<string> CatchAllTypes =
        ImmutableHashSet.Create("System.Exception", "System.SystemException");

    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics { get; } =
        ImmutableArray.Create(Descriptors.SwallowedException, Descriptors.NullForgiving);

    public override void Initialize(AnalysisContext context)
    {
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
        context.EnableConcurrentExecution();
        context.RegisterSyntaxNodeAction(AnalyzeCatch, SyntaxKind.CatchClause);
        context.RegisterSyntaxNodeAction(
            c => c.ReportDiagnostic(Diagnostic.Create(
                Descriptors.NullForgiving,
                c.Node.GetLocation(),
                ((PostfixUnaryExpressionSyntax)c.Node).Operand.ToString())),
            SyntaxKind.SuppressNullableWarningExpression);
    }

    /// <summary>
    /// Empty is always a finding. A catch-all (no type, Exception, SystemException) without a <c>when</c> filter must
    /// rethrow or use its variable: passing it to a log or a report counts, dropping it on the floor does not.
    /// </summary>
    private static void AnalyzeCatch(SyntaxNodeAnalysisContext context)
    {
        var clause = (CatchClauseSyntax)context.Node;
        string? problem = null;
        if (clause.Block.Statements.Count == 0)
        {
            problem = "Empty catch block";
        }
        else if (DropsException(clause, context.SemanticModel))
        {
            problem = "This catch-all drops the exception";
        }

        if (problem is not null)
        {
            context.ReportDiagnostic(
                Diagnostic.Create(Descriptors.SwallowedException, clause.CatchKeyword.GetLocation(), problem));
        }
    }

    private static bool DropsException(CatchClauseSyntax clause, SemanticModel model)
    {
        var declaration = clause.Declaration;
        var type = declaration is null ? null : model.GetTypeInfo(declaration.Type).Type;
        var catchesAll = declaration is null || (type is not null && CatchAllTypes.Contains(type.ToDisplayString()));
        if (clause.Filter is not null || !catchesAll)
        {
            return false;
        }

        var name = declaration?.Identifier.ValueText ?? string.Empty;
        var nodes = clause.Block.DescendantNodes();
        var rethrows = nodes.Any(n => n is ThrowStatementSyntax or ThrowExpressionSyntax);
        var used = name.Length > 0
            && nodes.OfType<IdentifierNameSyntax>().Any(id => id.Identifier.ValueText == name);
        return !rethrows && !used;
    }
}
