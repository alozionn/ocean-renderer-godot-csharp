using System.Collections.Concurrent;
using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Operations;

namespace ArchRules.Analyzers;

/// <summary>
/// ARCH019 bookkeeping for one compilation: short private methods and local functions, and who calls them. A use as a
/// method group (a delegate, an event handler) counts as a use with no caller, so such a method is never reported:
/// whether a lambda would read better there is a judgment call.
/// </summary>
internal sealed class SingleCallers
{
    private readonly ConcurrentDictionary<ISymbol, FunctionInfo> _candidates = new(SymbolEqualityComparer.Default);
    private readonly ConcurrentDictionary<ISymbol, ImmutableList<string?>> _callers =
        new(SymbolEqualityComparer.Default);

    /// <summary>
    /// Private or local, hand-written, not imposed by a contract, under inline_single_caller_lines lines.
    /// </summary>
    public void AddCandidate(SyntaxNodeAnalysisContext context)
    {
        var model = context.SemanticModel;
        var info = FunctionShapes.Describe(context.Node);
        var config = ArchConfig.Read(context.Options, context.Node.SyntaxTree);
        if (model.GetDeclaredSymbol(context.Node, context.CancellationToken) is not IMethodSymbol symbol
            || info is null || info.BodyLines >= config.InlineSingleCallerLines)
        {
            return;
        }

        var hidden = symbol.MethodKind == MethodKind.LocalFunction
            || symbol.DeclaredAccessibility == Accessibility.Private;
        var imposed = symbol.IsOverride || symbol.IsExtern || symbol.IsPartialDefinition
            || symbol.PartialDefinitionPart is not null || Symbols.ImplementsInterface(symbol);
        if (hidden && !imposed)
        {
            _candidates[symbol.OriginalDefinition] = info;
        }
    }

    public void CountUse(OperationAnalysisContext context)
    {
        var (target, caller) = context.Operation switch
        {
            IInvocationOperation call => (call.TargetMethod, context.ContainingSymbol.Name),
            IMethodReferenceOperation reference => (reference.Method, null),
            _ => (null, null),
        };
        if (target is not null)
        {
            _callers.AddOrUpdate(
                target.OriginalDefinition,
                _ => ImmutableList.Create<string?>(caller),
                (_, list) => list.Add(caller));
        }
    }

    /// <summary>Exactly one use, a call, from another function (a recursive helper is left alone).</summary>
    public void Report(CompilationAnalysisContext context)
    {
        foreach (var pair in _candidates)
        {
            var callers = _callers.TryGetValue(pair.Key, out var list) ? list : ImmutableList<string?>.Empty;
            var caller = callers.Count == 1 ? callers[0] : null;
            if (caller is not null && caller != pair.Value.Name)
            {
                context.ReportDiagnostic(
                    Diagnostic.Create(Descriptors.SingleCaller, pair.Value.Location, pair.Value.Name, caller));
            }
        }
    }
}
