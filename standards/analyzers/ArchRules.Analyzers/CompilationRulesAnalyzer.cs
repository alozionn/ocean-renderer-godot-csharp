using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Diagnostics;

namespace ArchRules.Analyzers;

/// <summary>
/// Rules that need the whole compilation: ARCH019 (a short private helper with one caller), ARCH020 (an interface with
/// one implementation). Each build sees its own compilation: an interface a test double implements in the test
/// project still has one implementation in the game, so a test seam gets a reasoned per-file override.
/// </summary>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class CompilationRulesAnalyzer : DiagnosticAnalyzer
{
    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics { get; } =
        ImmutableArray.Create(Descriptors.SingleCaller, Descriptors.SingleImplementation);

    public override void Initialize(AnalysisContext context)
    {
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
        context.EnableConcurrentExecution();
        context.RegisterCompilationStartAction(Start);
    }

    private static void Start(CompilationStartAnalysisContext context)
    {
        var callers = new SingleCallers();
        context.RegisterSyntaxNodeAction(
            callers.AddCandidate, SyntaxKind.MethodDeclaration, SyntaxKind.LocalFunctionStatement);
        context.RegisterOperationAction(callers.CountUse, OperationKind.Invocation, OperationKind.MethodReference);
        context.RegisterCompilationEndAction(callers.Report);
        context.RegisterCompilationEndAction(ReportSingleImplementations);
    }

    /// <summary>
    /// Own interfaces implemented by exactly one own class, struct or record. A type counts for the interfaces it
    /// adds, not for those its base class already brings.
    /// </summary>
    private static void ReportSingleImplementations(CompilationAnalysisContext context)
    {
        var types = OwnTypes(context.Compilation.Assembly.GlobalNamespace).ToList();
        var implementers = types
            .Where(type => type.TypeKind is TypeKind.Class or TypeKind.Struct && !type.IsImplicitlyDeclared)
            .SelectMany(type => type.AllInterfaces
                .Where(iface => type.BaseType is null
                    || !type.BaseType.AllInterfaces.Contains(iface, SymbolEqualityComparer.Default))
                .Select(iface => (Interface: iface.OriginalDefinition, Type: type)))
            .ToLookup(pair => pair.Interface, pair => pair.Type, SymbolEqualityComparer.Default);
        foreach (var iface in types.Where(type => type.TypeKind == TypeKind.Interface))
        {
            var found = implementers[iface].ToList();
            var location = iface.Locations.FirstOrDefault(l => l.IsInSource);
            if (found.Count == 1 && location is not null)
            {
                context.ReportDiagnostic(
                    Diagnostic.Create(Descriptors.SingleImplementation, location, iface.Name, found[0].Name));
            }
        }
    }

    /// <summary>Every type declared in source in this assembly, nested types included.</summary>
    private static IEnumerable<INamedTypeSymbol> OwnTypes(INamespaceSymbol root)
    {
        var pending = new Stack<INamespaceOrTypeSymbol>();
        pending.Push(root);
        while (pending.Count > 0)
        {
            var current = pending.Pop();
            foreach (var member in current.GetMembers().OfType<INamespaceOrTypeSymbol>())
            {
                pending.Push(member);
            }

            if (current is INamedTypeSymbol type && type.Locations.Any(l => l.IsInSource))
            {
                yield return type;
            }
        }
    }
}
