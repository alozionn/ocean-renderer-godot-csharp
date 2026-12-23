using System.Collections.Immutable;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Operations;

namespace ArchRules.Analyzers;

/// <summary>ARCH024 (a type switch over our own family doesn't report "unknown case" at run time).</summary>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class TypeSwitchRulesAnalyzer : DiagnosticAnalyzer
{
    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics { get; } =
        ImmutableArray.Create(Descriptors.UnknownCaseArm);

    public override void Initialize(AnalysisContext context)
    {
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
        context.EnableConcurrentExecution();
        context.RegisterOperationAction(AnalyzeExpression, OperationKind.SwitchExpression);
        context.RegisterOperationAction(AnalyzeStatement, OperationKind.Switch);
    }

    private static void AnalyzeExpression(OperationAnalysisContext context)
    {
        var node = (ISwitchExpressionOperation)context.Operation;
        var catchAll = node.Arms.FirstOrDefault(a => a.Pattern is IDiscardPatternOperation && a.Guard is null);
        if (catchAll is not null && ReportsUnknown(catchAll.Value))
        {
            Check(context, node.Value.Type, node.Arms.Any(a => TestsType(a.Pattern)), catchAll.Syntax);
        }
    }

    private static void AnalyzeStatement(OperationAnalysisContext context)
    {
        var node = (ISwitchOperation)context.Operation;
        var catchAll = node.Cases.FirstOrDefault(c => c.Clauses.Any(k => k.CaseKind == CaseKind.Default));
        var first = catchAll?.Body.FirstOrDefault();
        if (catchAll is not null && first is not null
            && (first is IReturnOperation r ? ReportsUnknown(r.ReturnedValue) : ReportsUnknown(first)))
        {
            var clauses = node.Cases.SelectMany(c => c.Clauses).OfType<IPatternCaseClauseOperation>();
            Check(context, node.Value.Type, clauses.Any(c => TestsType(c.Pattern)), catchAll.Syntax);
        }
    }

    private static void Check(OperationAnalysisContext context, ITypeSymbol? type, bool testsTypes, SyntaxNode arm)
    {
        if (testsTypes && type is INamedTypeSymbol family && IsOwnFamily(family))
        {
            context.ReportDiagnostic(Diagnostic.Create(Descriptors.UnknownCaseArm, arm.GetLocation(), family.Name));
        }
    }

    // WHY: the analyzer is built against a Roslyn older than C# 15. It sees a closed type as abstract, and a union as
    // a struct that implements IUnion.
    private static bool IsOwnFamily(INamedTypeSymbol type) =>
        type.Locations.Any(l => l.IsInSource)
        && (type.TypeKind == TypeKind.Interface || type.IsAbstract || type.AllInterfaces.Any(i => i.Name == "IUnion"));

    private static bool TestsType(IPatternOperation pattern) => pattern.DescendantsAndSelf().Any(p =>
        p is ITypePatternOperation or IDeclarationPatternOperation { MatchedType: not null }
            or IRecursivePatternOperation { DeconstructionSubpatterns.Length: > 0 });

    /// <summary>A throw or an enum constant. null, an empty value or a break ignore the other cases on
    /// purpose.</summary>
    private static bool ReportsUnknown(IOperation? value)
    {
        while (value is IConversionOperation conversion)
        {
            value = conversion.Operand;
        }

        return value is IThrowOperation or IFieldReferenceOperation { Field.ContainingType.TypeKind: TypeKind.Enum }
            || value is IExpressionStatementOperation { Operation: IThrowOperation };
    }
}
