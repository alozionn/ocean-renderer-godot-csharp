using System.Collections.Immutable;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;

namespace ArchRules.Analyzers;

/// <summary>ARCH007 (override only of allowed-namespace members), ARCH008 (no own virtual/abstract members).</summary>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class InheritanceRulesAnalyzer : DiagnosticAnalyzer
{
    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics { get; } = ImmutableArray.Create(
        Descriptors.ForbiddenOverride,
        Descriptors.ForbiddenVirtual);

    public override void Initialize(AnalysisContext context)
    {
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
        context.EnableConcurrentExecution();
        context.RegisterSymbolAction(AnalyzeMember, SymbolKind.Method, SymbolKind.Property, SymbolKind.Event);
    }

    private static void AnalyzeMember(SymbolAnalysisContext context)
    {
        var symbol = context.Symbol;

        // WHY: record-synthesized members (Equals, PrintMembers, EqualityContract...) are implicit; accessors are
        // covered by their property/event.
        if (symbol.IsImplicitlyDeclared || symbol is IMethodSymbol { MethodKind: not MethodKind.Ordinary })
        {
            return;
        }

        var location = symbol.Locations.FirstOrDefault(l => l.IsInSource);
        if (location?.SourceTree is null)
        {
            return;
        }

        var config = ArchConfig.Read(context.Options, location.SourceTree);

        var origin = symbol.IsOverride
            ? Symbols.ForbiddenOverrideOrigin(symbol, config.AllowedOverrideNamespaces)
            : null;
        if (origin is not null)
        {
            var allowed = string.Join(", ", config.AllowedOverrideNamespaces);
            context.ReportDiagnostic(Diagnostic.Create(
                Descriptors.ForbiddenOverride, location, symbol.Name, origin, allowed));
        }

        // WHY: interface members are implicitly abstract/virtual; they're contracts, not inheritance.
        if ((symbol.IsVirtual || symbol.IsAbstract) && symbol.ContainingType.TypeKind != TypeKind.Interface)
        {
            context.ReportDiagnostic(Diagnostic.Create(
                Descriptors.ForbiddenVirtual, location, symbol.Name, symbol.IsAbstract ? "abstract" : "virtual"));
        }
    }
}
