using System.Collections.Concurrent;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Operations;

namespace ArchRules.Analyzers;

/// <summary>A function whose body only reshapes values into one call to own code, and that call.</summary>
internal sealed class Hop
{
    public Hop(ISymbol target, Location location, bool imposed)
    {
        Target = target;
        Location = location;
        Imposed = imposed;
    }

    public ISymbol Target { get; }
    public Location Location { get; }

    /// <summary>An override or interface implementation: its name comes from outside, so it is not reported.</summary>
    public bool Imposed { get; }
}

/// <summary>
/// ARCH022 bookkeeping for one compilation. A hop is a method, local function or getter whose body makes exactly one
/// call into this compilation and otherwise only moves values: parameters, locals, fields, properties, constants,
/// <c>new</c> objects, casts, <c>await</c>, <c>?.</c> and <c>??</c>, and locals that only feed that call. A branch, a
/// loop, an assignment, a lambda, arithmetic or any other call is work, and a body with work is not a hop. One hop is
/// allowed (a handler that sends a command); a hop whose target is another hop is a chain and is reported.
/// </summary>
internal sealed class Hops
{
    private readonly ConcurrentDictionary<ISymbol, Hop> _hops = new(SymbolEqualityComparer.Default);

    public void AddBody(OperationBlockAnalysisContext context)
    {
        var body = context.OperationBlocks.OfType<IBlockOperation>().FirstOrDefault();
        if (context.OwningSymbol is IMethodSymbol { MethodKind: MethodKind.Ordinary or MethodKind.PropertyGet } method
            && body is not null)
        {
            Add(method, body, context.Compilation);
        }
    }

    public void AddLocalFunction(OperationAnalysisContext context)
    {
        var local = (ILocalFunctionOperation)context.Operation;
        if (local.Body is not null)
        {
            Add(local.Symbol, local.Body, context.Compilation);
        }
    }

    public void Report(CompilationAnalysisContext context)
    {
        foreach (var pair in _hops.Where(pair => !pair.Value.Imposed))
        {
            var next = _hops.TryGetValue(pair.Value.Target, out var found) ? found : null;
            var self = SymbolEqualityComparer.Default.Equals(pair.Value.Target, pair.Key);
            if (next is not null && !self)
            {
                var hop = pair.Value;
                context.ReportDiagnostic(Diagnostic.Create(
                    Descriptors.HopChain, hop.Location, pair.Key.Name, hop.Target.Name, next.Target.Name));
            }
        }
    }

    private void Add(IMethodSymbol method, IBlockOperation body, Compilation compilation)
    {
        var key = method.MethodKind == MethodKind.PropertyGet && method.AssociatedSymbol is { } property
            ? property
            : method;
        var shape = new HopShape(compilation.Assembly);
        var location = key.Locations.FirstOrDefault(l => l.IsInSource);
        if (location is null || !body.Operations.All(shape.Statement) || shape.Call is null)
        {
            return;
        }

        var imposed = key.IsOverride || Symbols.ImplementsInterface(key);
        _hops[key.OriginalDefinition] = new Hop(shape.Call.TargetMethod.OriginalDefinition, location, imposed);
    }
}

/// <summary>Walks one body: every statement must only move values, and at most one call may go to own code.</summary>
internal sealed class HopShape
{
    private readonly IAssemblySymbol _own;

    public HopShape(IAssemblySymbol own) => _own = own;

    public IInvocationOperation? Call { get; private set; }

    public bool Statement(IOperation operation) => operation switch
    {
        IReturnOperation ret => ret.ReturnedValue is null || Moves(ret.ReturnedValue),
        IExpressionStatementOperation statement => Moves(statement.Operation),
        IVariableDeclarationGroupOperation group => group.Declarations
            .SelectMany(declaration => declaration.Declarators)
            .All(declarator => declarator.Initializer is { } init && Moves(init.Value)),
        _ => false,
    };

    private bool Moves(IOperation? operation) => operation switch
    {
        null => true,
        { ConstantValue.HasValue: true } => true,
        IInvocationOperation call => OwnCall(call),
        IArgumentOperation argument => Moves(argument.Value),
        IParameterReferenceOperation or ILocalReferenceOperation or IInstanceReferenceOperation => true,
        IDefaultValueOperation or ITypeOfOperation or IConditionalAccessInstanceOperation => true,
        IFieldReferenceOperation field => Moves(field.Instance),
        IPropertyReferenceOperation property => Moves(property.Instance) && property.Arguments.All(Moves),
        IConversionOperation conversion => Moves(conversion.Operand),
        IAwaitOperation wait => Moves(wait.Operation),
        IParenthesizedOperation parens => Moves(parens.Operand),
        ICoalesceOperation coalesce => Moves(coalesce.Value) && Moves(coalesce.WhenNull),
        IConditionalAccessOperation access => Moves(access.Operation) && Moves(access.WhenNotNull),
        IObjectCreationOperation creation => creation.Arguments.All(Moves) && Moves(creation.Initializer),
        IObjectOrCollectionInitializerOperation init => init.Initializers.All(Moves),
        ISimpleAssignmentOperation set when set.Parent is IObjectOrCollectionInitializerOperation => Moves(set.Value),
        ITupleOperation tuple => tuple.Elements.All(Moves),
        _ => false,
    };

    private bool OwnCall(IInvocationOperation call)
    {
        var own = SymbolEqualityComparer.Default.Equals(call.TargetMethod.ContainingAssembly, _own);
        if (!own || Call is not null)
        {
            return false;
        }

        Call = call;
        return Moves(call.Instance) && call.Arguments.All(Moves);
    }
}
