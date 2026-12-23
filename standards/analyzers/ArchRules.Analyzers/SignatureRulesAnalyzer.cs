using System.Collections.Immutable;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;

namespace ArchRules.Analyzers;

/// <summary>ARCH012 (parameters per function), ARCH023 (no second result through <c>out</c>).</summary>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class SignatureRulesAnalyzer : DiagnosticAnalyzer
{
    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics { get; } =
        ImmutableArray.Create(Descriptors.TooManyParameters, Descriptors.SecondResult);

    public override void Initialize(AnalysisContext context)
    {
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
        context.EnableConcurrentExecution();
        context.RegisterSyntaxNodeAction(AnalyzeFunction, FunctionShapes.Kinds);
        context.RegisterSyntaxNodeAction(
            AnalyzeOut, SyntaxKind.MethodDeclaration, SyntaxKind.LocalFunctionStatement);
        context.RegisterSyntaxNodeAction(
            AnalyzePrimaryConstructor, SyntaxKind.ClassDeclaration, SyntaxKind.StructDeclaration);
    }

    private static void AnalyzeFunction(SyntaxNodeAnalysisContext context)
    {
        var info = FunctionShapes.Describe(context.Node);
        if (info is null)
        {
            return;
        }

        var config = ArchConfig.Read(context.Options, context.Node.SyntaxTree);
        var parameters = ParameterCount(context.Node);
        // WHY: an override or interface implementation takes the parameters its contract gives it.
        var symbol = parameters > config.MaxParameters
            ? context.SemanticModel.GetDeclaredSymbol(context.Node, context.CancellationToken)
            : null;
        if (symbol is not null && !symbol.IsOverride && !Symbols.ImplementsInterface(symbol))
        {
            context.ReportDiagnostic(Diagnostic.Create(
                Descriptors.TooManyParameters, info.Location, info.Name, parameters, config.MaxParameters));
        }
    }

    /// <summary>
    /// A status enum next to an <c>out</c>, or a reference next to a reference <c>out</c>: usually only one of them counts.
    /// <c>bool TryX(out x)</c> and a reference with a value <c>out</c> (an array and a count) are fine.
    /// </summary>
    private static void AnalyzeOut(SyntaxNodeAnalysisContext context)
    {
        if (context.SemanticModel.GetDeclaredSymbol(context.Node, context.CancellationToken) is not IMethodSymbol method
            || method.IsOverride || Symbols.ImplementsInterface(method))
        {
            return;
        }

        var result = method.ReturnType;
        var output = method.Parameters.FirstOrDefault(p => p.RefKind == RefKind.Out
            && (result.TypeKind == TypeKind.Enum || (result.IsReferenceType && p.Type.IsReferenceType)));
        if (output is not null)
        {
            context.ReportDiagnostic(Diagnostic.Create(
                Descriptors.SecondResult, method.Locations[0], method.Name, result.Name, output.Name));
        }
    }

    /// <summary>
    /// A class or struct primary constructor is a constructor and takes the same limit. A record's parameters are its
    /// data shape, the record the limit asks for, so records are not counted.
    /// </summary>
    private static void AnalyzePrimaryConstructor(SyntaxNodeAnalysisContext context)
    {
        var type = (TypeDeclarationSyntax)context.Node;
        var parameters = type.ParameterList?.Parameters.Count ?? 0;
        var config = ArchConfig.Read(context.Options, type.SyntaxTree);
        if (parameters > config.MaxParameters)
        {
            context.ReportDiagnostic(Diagnostic.Create(
                Descriptors.TooManyParameters,
                type.Identifier.GetLocation(),
                type.Identifier.ValueText,
                parameters,
                config.MaxParameters));
        }
    }

    private static int ParameterCount(SyntaxNode node)
    {
        var list = node switch
        {
            BaseMethodDeclarationSyntax m => m.ParameterList,
            LocalFunctionStatementSyntax f => f.ParameterList,
            IndexerDeclarationSyntax i => (BaseParameterListSyntax)i.ParameterList,
            _ => null,
        };
        return list?.Parameters.Count ?? 0;
    }
}
