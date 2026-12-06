# ArchRules.Analyzers

The Roslyn analyzer behind the code-shape rules of the standard. Projects don't build it: `csharp/CSharp.props` loads
the prebuilt `analyzers/dist/ArchRules.Analyzers.dll`. **After changing a rule, rebuild the dll and commit it with the
source** (from this folder):

```powershell
dotnet build -c Release -o ../dist; Remove-Item ../dist/*.pdb, ../dist/*.deps.json
```

## Rules

| ID | Rule | Default severity |
|---|---|---|
| ARCH001 | A `{ }` block body with fewer than `min_body_lines` (3) code lines; `=>` members are exempt | warning |
| ARCH002 | More than `max_functions_per_file` (10) functions in a file | error |
| ARCH003 | Function body > `max_body_lines` (250) | error |
| ARCH004 | Line wider than `max_line_length` (120), tabs expanded to `tab_width` | warning |
| ARCH005 | File > `file_warn_lines` (500) | warning |
| ARCH006 | File > `file_error_lines` (1200), replaces ARCH005 | error |
| ARCH007 | `override` of a member whose root declaration is outside `allowed_override_namespaces` (Godot, R3, System) | error |
| ARCH008 | `virtual`/`abstract` member on own class/record (interfaces exempt) | error |
| ARCH009 | Lambda with more than `max_lambda_lines` (4) body lines: make it a named function | warning |
| ARCH010 | Type named `*Manager`, `*Service`, `*Helper(s)`, `*Util(s)`, `*Facade`, `*Wrapper`, `*Controller`, `*Provider` (`banned_type_suffixes`) | error |
| ARCH011 | In a `pure_folders` folder (`Core`): anything from `pure_forbidden_namespaces` (Godot), or wall time, ticks, `Stopwatch`, `Guid.NewGuid`, `Console` (`pure_forbidden_symbols`) | error |
| ARCH012 | More than `max_parameters` (5) parameters, class and struct primary constructors included (overrides, interface implementations and record parameters exempt) | error |
| ARCH013 | More than `max_variables` (8) local variables: locals, `foreach`/`catch`/`out`/pattern variables; a switch arm's pattern variables and nested local functions don't count | error |
| ARCH014 | A `//` or `/* */` comment that doesn't start with a `comment_tags` tag (`WHY:`, `REF:`); any comment, doc comments included, holding a `comment_banned_markers` word (`TODO`, `FIXME`, `HACK`, `XXX`, `TEMP`) | error |
| ARCH015 | `#if`/`#elif` whose condition holds a literal (`#if false`, `#elif true`, `#if false \|\| X`) | error |
| ARCH016 | Empty `catch` block; a catch-all (`catch`, `Exception`, `SystemException`) without `when` that neither throws nor uses its variable | error |
| ARCH017 | The null-forgiving operator `x!` | error |
| ARCH018 | A method or property whose whole body is one call to our own code, passing on only parameters, fields, properties, constants or a `new` object of those (overrides and interface implementations exempt) | error |
| ARCH019 | A private method or local function under `inline_single_caller_lines` (5) code lines with exactly one call site | error |
| ARCH020 | An interface with exactly one implementing type in the compilation | error |

### Definitions
- **Function**: a named, hand-written body. Methods, local functions, operators, conversions,
  constructors, destructors, and properties/indexers/events that have written accessor bodies.
  **Not** functions: lambdas, anonymous methods, auto-properties, abstract/extern/partial-definition
  members, interface members without a body.
- **Body lines**: lines inside the body that hold at least one meaningful token. The signature, blank
  lines, comment-only lines and punctuation-only lines (`{`, `}`, `});`, a lone `,`) are excluded, so
  Allman vs K&R braces can't change the count. For `=> expr`, it's the lines of `expr`.
  A property's body lines are the sum of its accessors.
- **File LoC**: every line, including blanks and comments; a trailing newline is not counted.
- **ARCH001 exemptions** (names imposed from outside): constructors, destructors, overrides,
  interface implementations. Set `arch.min_body_applies_to_properties = false` to exempt properties too.
- **ARCH007** walks override chains to the root slot, so `B._Ready` overriding `A._Ready` that overrides
  `Godot.Node._Ready` is allowed (ARCH008 does not fire on `A._Ready` because it's an override, not virtual).
- **ARCH014**: a tag is the comment's first word followed by a colon, case-sensitive (`// WHY: ...`). Plain comment
  lines directly under a tagged one, with no blank line between, continue it. `///` and `/** */` doc comments are
  allowed (API documentation; read from the text, so it works without a documentation file) but not with a marker.
  Comments inside a directive (`#pragma warning disable X // reason`) are not looked at: `check.ps1` wants that reason.
  Markers match as whole words, so `TEMPO` or `temp` don't count.
- **ARCH016**: "uses its variable" means the name appears in the block (logged, reported, wrapped). A `when` filter
  or a specific exception type makes the catch deliberate; only empty ones are reported then.
- **ARCH018** looks at calls into this compilation only: a call into the BCL, Godot or R3 is what a function is for.
  Any other expression (an operator, a conditional, a lambda, a call on a call) is logic and not reported.
- **ARCH019** counts invocations in the compilation. A method used as a method group (delegate, event handler,
  `Callable.From`) is never reported: whether a lambda reads better there is a judgment call. A recursive helper is
  left alone. Methods Godot calls by name (signals wired in a scene) have no visible call and are not reported.
- **ARCH020** counts own classes, structs and records per interface; a type counts for the interfaces it adds, not
  those its base class brings. Each build sees one compilation, so a test seam (a fake that exists only in the test
  project) is declared with a reasoned per-file override in the project block:
  `[game/.../IClock.cs]` + `dotnet_diagnostic.ARCH020.severity = none  # test seam: tests use FakeClock`.
  ARCH019 and ARCH020 run at compilation end: they show in builds, not live in the editor.
- **ARCH017** has its own id so a project whose engine API forces `!` can lower it with a reasoned override; with
  nullable disabled (the C# layer's default) `!` does nothing and only hides intent.
- Generated code (`*.g.cs`, `<auto-generated>`, `[GeneratedCode]`, Godot source generators) is skipped.
  Record-synthesized members are implicit and are skipped too.

## Wiring

Add the project to the solution and reference it from the game project:

```xml
<ItemGroup>
  <ProjectReference Include="..\ArchRules.Analyzers\ArchRules.Analyzers.csproj"
                    OutputItemType="Analyzer"
                    ReferenceOutputAssembly="false" />
</ItemGroup>
```

## .editorconfig

All keys are optional; these are the defaults.

```ini
[*.cs]
arch.min_body_lines = 3
arch.max_lambda_lines = 4
arch.inline_single_caller_lines = 5
arch.max_body_lines = 250
arch.max_functions_per_file = 10
arch.max_line_length = 120
arch.tab_width = 4
arch.file_warn_lines = 500
arch.file_error_lines = 1200
arch.min_body_applies_to_properties = true
arch.allowed_override_namespaces = Godot, R3
arch.comment_tags = WHY, REF
arch.comment_banned_markers = TODO, FIXME, HACK, XXX, TEMP

# Severity overrides work as usual, e.g.
# dotnet_diagnostic.ARCH001.severity = suggestion
```

For test projects or other folders, override in a nested `.editorconfig` or a `[tests/**.cs]` section.

## Self-check

The analyzer is written to pass its own rules. Its folder has an `.editorconfig` that allowlists
`Microsoft.CodeAnalysis` overrides, because Roslyn requires subclassing `DiagnosticAnalyzer`. To verify,
temporarily reference the analyzer from a copy of itself, or from a throwaway project that links its `.cs`
files. The expected result is zero ARCH diagnostics.

## Things to verify after the first build

1. **Godot hooks**: a `public override void _Ready() => Init();` on a `Node` subclass should produce
   no ARCH001 and no ARCH007.
2. **Godot generated partials**: no diagnostics from the `*.generated.cs` files Godot's source
   generators emit. If some slip through, check they carry `<auto-generated>`. If they don't, add
   `generated_code = true` for that path in `.editorconfig`.
3. **R3**: a custom `Observable<T>` subclass overriding `SubscribeCore` should be clean.
4. **Records**: `abstract record GameEvent;` with `record UnitDied(...) : GameEvent;` should be clean.
5. **Line counting**: a method with a 3-line body plus blank lines and comments inside should not trigger ARCH001.
