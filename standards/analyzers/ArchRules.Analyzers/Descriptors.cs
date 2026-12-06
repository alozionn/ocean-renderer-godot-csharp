using Microsoft.CodeAnalysis;

namespace ArchRules.Analyzers;

internal static class Descriptors
{
    private const string Category = "Architecture";

    public static readonly DiagnosticDescriptor BodyTooShort = new(
        "ARCH001",
        "Named function body too short",
        "'{0}' has a block body of {1} line(s), minimum is {2}; write it as '=>' or inline it",
        Category,
        DiagnosticSeverity.Warning,
        isEnabledByDefault: true
    );

    public static readonly DiagnosticDescriptor TooManyFunctions = new(
        "ARCH002",
        "Too many functions in file",
        "File declares {0} functions, maximum is {1}",
        Category,
        DiagnosticSeverity.Error,
        isEnabledByDefault: true
    );

    public static readonly DiagnosticDescriptor BodyTooLong = new(
        "ARCH003",
        "Function body too long",
        "'{0}' has {1} body lines, maximum is {2}",
        Category,
        DiagnosticSeverity.Error,
        isEnabledByDefault: true
    );

    public static readonly DiagnosticDescriptor LineTooLong = new(
        "ARCH004",
        "Line too long",
        "Line is {0} characters, maximum is {1}",
        Category,
        DiagnosticSeverity.Warning,
        isEnabledByDefault: true
    );

    public static readonly DiagnosticDescriptor FileLong = new(
        "ARCH005",
        "File is getting long",
        "File has {0} lines, warning threshold is {1}",
        Category,
        DiagnosticSeverity.Warning,
        isEnabledByDefault: true
    );

    public static readonly DiagnosticDescriptor FileTooLong = new(
        "ARCH006",
        "File too long",
        "File has {0} lines, maximum is {1}",
        Category,
        DiagnosticSeverity.Error,
        isEnabledByDefault: true
    );

    public static readonly DiagnosticDescriptor ForbiddenOverride = new(
        "ARCH007",
        "Override outside allowed namespaces",
        "'{0}' overrides a member declared in '{1}'; only overrides of {2} members are allowed",
        Category,
        DiagnosticSeverity.Error,
        isEnabledByDefault: true
    );

    public static readonly DiagnosticDescriptor ForbiddenVirtual = new(
        "ARCH008",
        "Virtual or abstract member",
        "'{0}' is {1}; own members may not be virtual or abstract",
        Category,
        DiagnosticSeverity.Error,
        isEnabledByDefault: true
    );

    public static readonly DiagnosticDescriptor LambdaTooLong = new(
        "ARCH009",
        "Lambda too long",
        "Lambda has {0} body lines, maximum is {1}; make it a named function",
        Category,
        DiagnosticSeverity.Warning,
        isEnabledByDefault: true
    );

    public static readonly DiagnosticDescriptor BannedTypeName = new(
        "ARCH010",
        "Role name instead of an owner",
        "'{0}' ends in '{1}'; name what it owns, not its role",
        Category,
        DiagnosticSeverity.Error,
        isEnabledByDefault: true
    );

    public static readonly DiagnosticDescriptor ImpureCore = new(
        "ARCH011",
        "Pure folder uses the engine, the clock or the console",
        "'{0}' is not allowed in a pure '{1}' folder; pass it in from the shell",
        Category,
        DiagnosticSeverity.Error,
        isEnabledByDefault: true
    );

    public static readonly DiagnosticDescriptor TooManyParameters = new(
        "ARCH012",
        "Too many parameters",
        "'{0}' takes {1} parameters, maximum is {2}; pass a record",
        Category,
        DiagnosticSeverity.Error,
        isEnabledByDefault: true
    );

    public static readonly DiagnosticDescriptor TooManyVariables = new(
        "ARCH013",
        "Too many local variables",
        "'{0}' declares {1} local variables, maximum is {2}; split it where the data changes hands",
        Category,
        DiagnosticSeverity.Error,
        isEnabledByDefault: true
    );

    public static readonly DiagnosticDescriptor UntaggedComment = new(
        "ARCH014",
        "Comment without a WHY/REF tag",
        "{0}",
        Category,
        DiagnosticSeverity.Error,
        isEnabledByDefault: true
    );

    public static readonly DiagnosticDescriptor ConstantCondition = new(
        "ARCH015",
        "Preprocessor condition with a literal",
        "'#{0}' tests a literal; delete the dead branch instead of switching it off",
        Category,
        DiagnosticSeverity.Error,
        isEnabledByDefault: true
    );

    public static readonly DiagnosticDescriptor SwallowedException = new(
        "ARCH016",
        "Swallowed exception",
        "{0}; rethrow, or use the exception (log or report it)",
        Category,
        DiagnosticSeverity.Error,
        isEnabledByDefault: true
    );

    public static readonly DiagnosticDescriptor NullForgiving = new(
        "ARCH017",
        "Null-forgiving operator",
        "'!' silences the null check on '{0}'; handle null or fix the declaration",
        Category,
        DiagnosticSeverity.Error,
        isEnabledByDefault: true
    );

    public static readonly DiagnosticDescriptor Forwarding = new(
        "ARCH018",
        "Forwarding function",
        "'{0}' only calls '{1}': call it directly",
        Category,
        DiagnosticSeverity.Error,
        isEnabledByDefault: true
    );

    public static readonly DiagnosticDescriptor SingleCaller = new(
        "ARCH019",
        "Short helper with one caller",
        "'{0}' is called only from '{1}': inline it",
        Category,
        DiagnosticSeverity.Error,
        isEnabledByDefault: true,
        customTags: WellKnownDiagnosticTags.CompilationEnd
    );

    public static readonly DiagnosticDescriptor SingleImplementation = new(
        "ARCH020",
        "Interface with one implementation",
        "'{0}' has one implementation, '{1}': use that type directly (a test seam gets a reasoned override)",
        Category,
        DiagnosticSeverity.Error,
        isEnabledByDefault: true,
        customTags: WellKnownDiagnosticTags.CompilationEnd
    );
}
