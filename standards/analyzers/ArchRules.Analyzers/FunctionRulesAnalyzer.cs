using System.Collections.Immutable;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;

namespace ArchRules.Analyzers;

/// <summary>ARCH001 (min body), ARCH002 (functions per file), ARCH003 (max body).</summary>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class FunctionRulesAnalyzer : DiagnosticAnalyzer
{
    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics { get; } =
        ImmutableArray.Create(
            Descriptors.BodyTooShort,
            Descriptors.TooManyFunctions,
            Descriptors.BodyTooLong,
            Descriptors.LambdaTooLong
        );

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
        if (info is null)
        {
            return;
        }

        var config = ArchConfig.Read(context.Options, context.Node.SyntaxTree);

        if (info.BodyLines > config.MaxBodyLines)
        {
            context.ReportDiagnostic(
                Diagnostic.Create(
                    Descriptors.BodyTooLong,
                    info.Location,
                    info.Name,
                    info.BodyLines,
                    config.MaxBodyLines
                )
            );
        }

        if (info.HasBlockBody && info.BodyLines < config.MinBodyLines && !IsExemptFromMinimum(context, config))
        {
            context.ReportDiagnostic(
                Diagnostic.Create(
                    Descriptors.BodyTooShort,
                    info.Location,
                    info.Name,
                    info.BodyLines,
                    config.MinBodyLines
                )
            );
        }
    }

    /// <summary>
    /// Members whose name is imposed from outside can't be inlined: constructors, destructors,
    /// overrides (allowed ones are Godot/R3 hooks; forbidden ones are already ARCH007),
    /// and interface implementations.
    /// </summary>
    private static bool IsExemptFromMinimum(SyntaxNodeAnalysisContext context, ArchConfig config)
    {
        var node = context.Node;
        if (
            node.IsKind(SyntaxKind.ConstructorDeclaration)
            || node.IsKind(SyntaxKind.DestructorDeclaration)
        )
        {
            return true;
        }

        var isPropertyLike =
            node.IsKind(SyntaxKind.PropertyDeclaration)
            || node.IsKind(SyntaxKind.IndexerDeclaration)
            || node.IsKind(SyntaxKind.EventDeclaration);
        if (isPropertyLike && !config.MinBodyAppliesToProperties)
        {
            return true;
        }

        var symbol = context.SemanticModel.GetDeclaredSymbol(node, context.CancellationToken);
        return symbol is not null && (symbol.IsOverride || Symbols.ImplementsInterface(symbol));
    }

    private static void AnalyzeFunctionCount(SyntaxTreeAnalysisContext context)
    {
        var config = ArchConfig.Read(context.Options, context.Tree);
        var functions = context
            .Tree.GetRoot(context.CancellationToken)
            .DescendantNodes()
            .Where(node => FunctionShapes.Kinds.Contains(node.Kind()))
            .Select(FunctionShapes.Describe)
            .OfType<FunctionInfo>()
            .ToList();

        if (functions.Count <= config.MaxFunctionsPerFile)
        {
            return;
        }

        var location = functions[config.MaxFunctionsPerFile].Location;
        context.ReportDiagnostic(
            Diagnostic.Create(
                Descriptors.TooManyFunctions,
                location,
                functions.Count,
                config.MaxFunctionsPerFile
            )
        );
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
