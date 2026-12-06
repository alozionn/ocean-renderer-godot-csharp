using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace ArchRules.Analyzers;

internal static class LineCounter
{
    /// <summary>Closers and separators: a line holding only these doesn't count, so brace style can't pad.</summary>
    private static readonly ImmutableHashSet<SyntaxKind> PunctuationOnly = ImmutableHashSet.Create(
        SyntaxKind.OpenBraceToken,
        SyntaxKind.CloseBraceToken,
        SyntaxKind.CloseParenToken,
        SyntaxKind.SemicolonToken,
        SyntaxKind.CommaToken);

    /// <summary>
    /// Counts lines inside a body that hold at least one meaningful token.
    /// The signature, blank lines, comment-only lines and punctuation-only lines (`{`, `}`, `});`) don't count.
    /// Multi-line tokens (verbatim/raw strings) count every line they span.
    /// </summary>
    public static int BodyLines(SyntaxNode body)
    {
        var text = body.SyntaxTree.GetText();
        var tokens = body is ArrowExpressionClauseSyntax arrow
            ? arrow.Expression.DescendantTokens()
            : body.DescendantTokens();
        var lines = new HashSet<int>();

        foreach (var token in tokens.Where(t => t.Span.Length > 0 && !PunctuationOnly.Contains(t.Kind())))
        {
            var first = text.Lines.GetLineFromPosition(token.SpanStart).LineNumber;
            var last = text.Lines.GetLineFromPosition(token.Span.End - 1).LineNumber;
            for (var line = first; line <= last; line++)
            {
                lines.Add(line);
            }
        }

        return lines.Count;
    }
}
