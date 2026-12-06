using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;

namespace ArchRules.Analyzers;

/// <summary>ARCH012 (parameters per function).</summary>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class SignatureRulesAnalyzer : DiagnosticAnalyzer
{
    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics { get; } =
        ImmutableArray.Create(Descriptors.TooManyParameters);

    public override void Initialize(AnalysisContext context)
    {
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
        context.EnableConcurrentExecution();
        context.RegisterSyntaxNodeAction(AnalyzeFunction, FunctionShapes.Kinds);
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
