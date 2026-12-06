using System;
using System.Collections.Immutable;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;

namespace ArchRules.Analyzers;

/// <summary>ARCH010 (role names such as *Manager), ARCH011 (pure folders: no engine, clock or console).</summary>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class OwnershipRulesAnalyzer : DiagnosticAnalyzer
{
    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics { get; } =
        ImmutableArray.Create(Descriptors.BannedTypeName, Descriptors.ImpureCore);

    public override void Initialize(AnalysisContext context)
    {
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
        context.EnableConcurrentExecution();
        context.RegisterSymbolAction(AnalyzeTypeName, SymbolKind.NamedType);
        context.RegisterSemanticModelAction(AnalyzePureFile);
    }

    /// <summary>A name that needs Manager/Service/Helper... has no clear owner.</summary>
    private static void AnalyzeTypeName(SymbolAnalysisContext context)
    {
        var type = context.Symbol;
        var location = type.Locations.FirstOrDefault(l => l.IsInSource);
        if (location?.SourceTree is null || type.IsImplicitlyDeclared)
        {
            return;
        }

        var config = ArchConfig.Read(context.Options, location.SourceTree);
        var suffix = config.BannedTypeSuffixes.FirstOrDefault(
            s => type.Name.Length > s.Length && type.Name.EndsWith(s, StringComparison.Ordinal));
        if (suffix is not null)
        {
            context.ReportDiagnostic(Diagnostic.Create(Descriptors.BannedTypeName, location, type.Name, suffix));
        }
    }

    /// <summary>Every name in a file under a pure folder is resolved and checked against the forbidden lists.</summary>
    private static void AnalyzePureFile(SemanticModelAnalysisContext context)
    {
        var tree = context.SemanticModel.SyntaxTree;
        var config = ArchConfig.Read(context.Options, tree);
        var folder = PureFolder(tree.FilePath, config.PureFolders);
        if (folder is null)
        {
            return;
        }

        foreach (var name in tree.GetRoot(context.CancellationToken).DescendantNodes().OfType<SimpleNameSyntax>())
        {
            var symbol = context.SemanticModel.GetSymbolInfo(name, context.CancellationToken).Symbol;
            var banned = symbol is null ? null : Forbidden(symbol, name, config);
            if (banned is not null)
            {
                context.ReportDiagnostic(Diagnostic.Create(Descriptors.ImpureCore, name.GetLocation(), banned, folder));
            }
        }
    }

    /// <summary>The pure folder this file sits in (any directory segment), or null.</summary>
    private static string? PureFolder(string path, ImmutableArray<string> folders)
    {
        var segments = path.Split('/', '\\');
        for (var i = segments.Length - 2; i >= 0; i--)
        {
            if (folders.Contains(segments[i], StringComparer.Ordinal))
            {
                return segments[i];
            }
        }

        return null;
    }

    /// <summary>
    /// What a name refers to, if it is forbidden: anything in a forbidden namespace (a using directive, a type, a
    /// member), a listed type (any use or member) or a listed member. A type on the left of a member access is
    /// skipped so that <c>Vector2.Zero</c> reports once.
    /// </summary>
    private static string? Forbidden(ISymbol symbol, SimpleNameSyntax name, ArchConfig config)
    {
        var type = symbol as INamedTypeSymbol ?? symbol.ContainingType;
        if (Skipped(symbol, type, name))
        {
            return null;
        }

        var typeName = type?.OriginalDefinition.ToDisplayString() ?? string.Empty;
        var shown = symbol is INamespaceSymbol ? symbol.ToDisplayString()
            : symbol is ITypeSymbol ? typeName
            : typeName + "." + symbol.Name;
        var space = symbol is INamespaceSymbol ? shown : type?.ContainingNamespace?.ToDisplayString() ?? string.Empty;
        var listed = type is not null && config.PureForbiddenSymbols.Any(e => e == typeName || e == shown);
        var inForbidden = config.PureForbiddenNamespaces.Any(
            f => space == f || space.StartsWith(f + ".", StringComparison.Ordinal));
        return listed || inForbidden ? shown : null;
    }

    /// <summary>
    /// A namespace counts only in a using directive. A type on the left of a member access lets the member report;
    /// in System.Console.WriteLine the name Console sits inside that left side (System.Console).
    /// </summary>
    private static bool Skipped(ISymbol symbol, INamedTypeSymbol? type, SimpleNameSyntax name)
    {
        if (symbol is INamespaceSymbol)
        {
            return name.FirstAncestorOrSelf<UsingDirectiveSyntax>() is null;
        }

        ExpressionSyntax whole = name.Parent is MemberAccessExpressionSyntax inner && inner.Name == name ? inner : name;
        var leftOfAccess = whole.Parent is MemberAccessExpressionSyntax access && access.Expression == whole;
        return type is null || (symbol is ITypeSymbol && leftOfAccess);
    }
}
