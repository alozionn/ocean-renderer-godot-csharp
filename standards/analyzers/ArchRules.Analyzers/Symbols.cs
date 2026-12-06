using System;
using System.Collections.Immutable;
using System.Linq;
using Microsoft.CodeAnalysis;

namespace ArchRules.Analyzers;

internal static class Symbols
{
    /// <summary>
    /// Walks the override chain back to the member that introduced the slot. Returns that member's
    /// namespace if it's outside the allowed ones (a forbidden override), or null if the override is allowed.
    /// </summary>
    public static string? ForbiddenOverrideOrigin(ISymbol symbol, ImmutableArray<string> allowedNamespaces)
    {
        var root = symbol;
        while (true)
        {
            ISymbol? next = root switch
            {
                IMethodSymbol m => m.OverriddenMethod,
                IPropertySymbol p => p.OverriddenProperty,
                IEventSymbol e => e.OverriddenEvent,
                _ => null,
            };
            if (next is null)
            {
                break;
            }

            root = next;
        }

        var ns = root.ContainingType?.ContainingNamespace?.ToDisplayString() ?? string.Empty;
        var allowed = allowedNamespaces.Any(a => ns == a || ns.StartsWith(a + ".", StringComparison.Ordinal));
        return allowed ? null : ns;
    }

    public static bool ImplementsInterface(ISymbol symbol)
    {
        var explicitCount = symbol switch
        {
            IMethodSymbol m => m.ExplicitInterfaceImplementations.Length,
            IPropertySymbol p => p.ExplicitInterfaceImplementations.Length,
            IEventSymbol e => e.ExplicitInterfaceImplementations.Length,
            _ => 0,
        };

        return explicitCount > 0 || (symbol.ContainingType is { } type && type.AllInterfaces
            .SelectMany(iface => iface.GetMembers())
            .Any(member => SymbolEqualityComparer.Default.Equals(
                type.FindImplementationForInterfaceMember(member), symbol)));
    }
}
