using System;
using System.Collections.Immutable;
using System.Linq;
using System.Text.RegularExpressions;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Text;

namespace ArchRules.Analyzers;

/// <summary>
/// ARCH014 (a comment is a tagged reason or reference, never a note, a work marker or dead code), ARCH015 (a
/// preprocessor condition with a literal, such as <c>#if false</c>), ARCH025 (a doc comment is short). XML doc comments
/// need no tag, but may not carry a work marker either. Comments inside directives (a <c>#pragma</c> reason) are not
/// visited.
/// </summary>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class CommentRulesAnalyzer : DiagnosticAnalyzer
{
    private static readonly ImmutableHashSet<SyntaxKind> CommentKinds = ImmutableHashSet.Create(
        SyntaxKind.SingleLineCommentTrivia,
        SyntaxKind.MultiLineCommentTrivia,
        SyntaxKind.SingleLineDocumentationCommentTrivia,
        SyntaxKind.MultiLineDocumentationCommentTrivia);

    /// <summary>
    /// <c>///</c> or <c>/** */</c>, read from the text: without a documentation file Roslyn parses them as plain
    /// comments.
    /// </summary>
    private static readonly Regex DocStart = new(@"^(///(?!/)|/\*\*(?!/))", RegexOptions.CultureInvariant);

    private static readonly Regex DocTag = new("</?summary>", RegexOptions.CultureInvariant);

    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics { get; } =
        ImmutableArray.Create(Descriptors.UntaggedComment, Descriptors.ConstantCondition, Descriptors.DocTooLong);

    public override void Initialize(AnalysisContext context)
    {
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
        context.EnableConcurrentExecution();
        context.RegisterSyntaxTreeAction(AnalyzeTree);
    }

    /// <summary>
    /// Walks the trivia in order. A plain comment right under a tagged one (no blank line between) continues it.
    /// </summary>
    private static void AnalyzeTree(SyntaxTreeAnalysisContext context)
    {
        var config = ArchConfig.Read(context.Options, context.Tree);
        var text = context.Tree.GetText(context.CancellationToken);
        var taggedEnd = -1;
        foreach (var trivia in context.Tree.GetRoot(context.CancellationToken).DescendantTrivia())
        {
            ReportConstantCondition(context, trivia);
            if (!CommentKinds.Contains(trivia.Kind()))
            {
                continue;
            }

            var gap = taggedEnd < 0 ? string.Empty : text.ToString(TextSpan.FromBounds(taggedEnd, trivia.SpanStart));
            var body = trivia.ToFullString();
            var isDoc = DocStart.IsMatch(body);
            var problem = Problem(body, config, gap, isDoc);
            if (problem is not null)
            {
                context.ReportDiagnostic(
                    Diagnostic.Create(Descriptors.UntaggedComment, trivia.GetLocation(), problem));
            }

            var lines = isDoc ? body.Split('\n').Count(HasText) : 0;
            if (lines > config.MaxDocLines)
            {
                context.ReportDiagnostic(
                    Diagnostic.Create(Descriptors.DocTooLong, trivia.GetLocation(), lines, config.MaxDocLines));
            }

            taggedEnd = problem is null && !isDoc ? trivia.Span.End : -1;
        }
    }

    /// <summary>Whether a doc comment line says something: a line with only <c>summary</c> tags does not.</summary>
    private static bool HasText(string line) => DocTag.Replace(line, string.Empty).Trim('/', '*', ' ', '\t', '\r').Length > 0;

    /// <summary>
    /// What is wrong with a comment, or null when it is fine. <paramref name="gap"/> is the text since the previous
    /// tagged comment: only whitespace with one line break makes this comment its continuation.
    /// </summary>
    private static string? Problem(string body, ArchConfig config, string gap, bool isDoc)
    {
        var marker = config.CommentBannedMarkers.FirstOrDefault(m => HasWord(body, m));
        if (marker is not null)
        {
            return "'" + marker + "' in a comment; track work in docs/decisions or an issue";
        }

        var start = body.TrimStart('/', '*', ' ', '\t');
        var tagged = config.CommentTags.Any(tag => start.StartsWith(tag + ":", StringComparison.Ordinal));
        var continues = gap.Length > 0 && string.IsNullOrWhiteSpace(gap) && gap.Count(c => c == '\n') == 1;
        var tags = string.Join(" or ", config.CommentTags.Select(tag => "// " + tag + ":"));
        return isDoc || tagged || continues ? null
            : "Comment is not tagged " + tags + "; say it in code, or tag a reason the code can't say";
    }

    /// <summary>The marker as a whole word and case-sensitive: "TEMPO" or "temp" do not match it.</summary>
    private static bool HasWord(string body, string word)
    {
        for (var at = body.IndexOf(word, StringComparison.Ordinal); at >= 0;
             at = body.IndexOf(word, at + 1, StringComparison.Ordinal))
        {
            var end = at + word.Length;
            var wordStart = at == 0 || !char.IsLetterOrDigit(body[at - 1]);
            if (wordStart && (end == body.Length || !char.IsLetterOrDigit(body[end])))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// <c>#if false</c>, <c>#if true</c>, <c>#elif false || X</c>: a literal switches code off (or on) by hand.
    /// </summary>
    private static void ReportConstantCondition(SyntaxTreeAnalysisContext context, SyntaxTrivia trivia)
    {
        var condition = trivia.GetStructure() switch
        {
            IfDirectiveTriviaSyntax d => d.Condition,
            ElifDirectiveTriviaSyntax d => d.Condition,
            _ => null,
        };
        var literal = condition?.DescendantNodesAndSelf().OfType<LiteralExpressionSyntax>().Any() ?? false;
        if (literal)
        {
            var directive = trivia.ToString().Trim().TrimStart('#').Trim();
            context.ReportDiagnostic(Diagnostic.Create(Descriptors.ConstantCondition, trivia.GetLocation(), directive));
        }
    }
}
