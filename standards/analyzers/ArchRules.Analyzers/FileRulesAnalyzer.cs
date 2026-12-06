using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Text;

namespace ArchRules.Analyzers;

/// <summary>ARCH004 (line length), ARCH005/ARCH006 (file length).</summary>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class FileRulesAnalyzer : DiagnosticAnalyzer
{
    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics { get; } = ImmutableArray.Create(
        Descriptors.LineTooLong,
        Descriptors.FileLong,
        Descriptors.FileTooLong);

    public override void Initialize(AnalysisContext context)
    {
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
        context.EnableConcurrentExecution();
        context.RegisterSyntaxTreeAction(AnalyzeTree);
    }

    private static void AnalyzeTree(SyntaxTreeAnalysisContext context)
    {
        var config = ArchConfig.Read(context.Options, context.Tree);
        var text = context.Tree.GetText(context.CancellationToken);

        foreach (var line in text.Lines)
        {
            var width = 0;
            for (var i = line.Start; i < line.End; i++)
            {
                width += text[i] == '\t' ? config.TabWidth - (width % config.TabWidth) : 1;
            }

            if (width > config.MaxLineLength)
            {
                var location = Location.Create(context.Tree, line.Span);
                context.ReportDiagnostic(Diagnostic.Create(
                    Descriptors.LineTooLong, location, width, config.MaxLineLength));
            }
        }

        ReportFileLength(context, text, config);
    }

    /// <summary>File LoC counts every line, blank and comment lines included.</summary>
    private static void ReportFileLength(SyntaxTreeAnalysisContext context, SourceText text, ArchConfig config)
    {
        var count = text.Lines.Count;
        if (count > 0 && text.Lines[count - 1].Span.Length == 0)
        {
            count--; // WHY: a trailing newline creates an empty final "line"
        }

        var location = Location.Create(context.Tree, new TextSpan(0, 0));
        if (count > config.FileErrorLines)
        {
            context.ReportDiagnostic(Diagnostic.Create(
                Descriptors.FileTooLong, location, count, config.FileErrorLines));
        }
        else if (count > config.FileWarnLines)
        {
            context.ReportDiagnostic(Diagnostic.Create(
                Descriptors.FileLong, location, count, config.FileWarnLines));
        }
    }
}
