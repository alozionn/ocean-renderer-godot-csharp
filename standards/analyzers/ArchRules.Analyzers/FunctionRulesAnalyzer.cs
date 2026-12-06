using System.Collections.Immutable;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;

namespace ArchRules.Analyzers;

/// <summary>ARCH002 (functions per file), ARCH003 (max body), ARCH009 (max lambda).</summary>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class FunctionRulesAnalyzer : DiagnosticAnalyzer
{
    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics { get; } =
        ImmutableArray.Create(Descriptors.TooManyFunctions, Descriptors.BodyTooLong, Descriptors.LambdaTooLong);

    public override void Initialize(AnalysisContext context)
    {
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
        context.EnableConcurrentExecution();
        context.RegisterSyntaxNodeAction(AnalyzeFunction, FunctionShapes.Kinds);
        context.RegisterSyntaxNodeAction(
            AnalyzeLambda,
            SyntaxKind.SimpleLambdaExpression,
            SyntaxKind.ParenthesizedLambdaExpression,
            SyntaxKind.AnonymousMethodExpression
        );
        context.RegisterSyntaxTreeAction(AnalyzeFunctionCount);
    }

    private static void AnalyzeFunction(SyntaxNodeAnalysisContext context)
    {
        var info = FunctionShapes.Describe(context.Node);
        var config = ArchConfig.Read(context.Options, context.Node.SyntaxTree);
        if (info is null || info.BodyLines <= config.MaxBodyLines)
        {
            return;
        }

        context.ReportDiagnostic(
            Diagnostic.Create(Descriptors.BodyTooLong, info.Location, info.Name, info.BodyLines, config.MaxBodyLines));
    }

    /// <summary>Every hand-written function counts the same, '=>' or '{ }': the budget is names per file.</summary>
    private static void AnalyzeFunctionCount(SyntaxTreeAnalysisContext context)
    {
        var config = ArchConfig.Read(context.Options, context.Tree);
        var functions = context
            .Tree.GetRoot(context.CancellationToken)
            .DescendantNodes()
            .Where(node => FunctionShapes.Kinds.Contains(node.Kind()))
            .Select(FunctionShapes.Describe)
            .OfType<FunctionInfo>()
            .ToArray();
        if (functions.Length <= config.MaxFunctionsPerFile)
        {
            return;
        }

        context.ReportDiagnostic(Diagnostic.Create(
            Descriptors.TooManyFunctions,
            functions[config.MaxFunctionsPerFile].Location,
            functions.Length,
            config.MaxFunctionsPerFile));
    }

    /// <summary>A lambda longer than max_lambda_lines should be a named function.</summary>
    private static void AnalyzeLambda(SyntaxNodeAnalysisContext context)
    {
        var lambda = (AnonymousFunctionExpressionSyntax)context.Node;
        var config = ArchConfig.Read(context.Options, lambda.SyntaxTree);
        var lines = LineCounter.BodyLines(lambda.Body);
        if (lines <= config.MaxLambdaLines)
        {
            return;
        }

        context.ReportDiagnostic(
            Diagnostic.Create(
                Descriptors.LambdaTooLong,
                lambda.GetFirstToken().GetLocation(),
                lines,
                config.MaxLambdaLines
            )
        );
    }
}
