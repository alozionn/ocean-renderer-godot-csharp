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
| ARCH002 | More than `max_functions_per_file` (20) functions in a file, `=>` and `{ }` alike | error |
| ARCH003 | Function body > `max_body_lines` (250) | error |
| ARCH004 | Line wider than `max_line_length` (140), tabs expanded to `tab_width` | warning |
| ARCH005 | File > `file_warn_lines` (500) | warning |
| ARCH006 | File > `file_error_lines` (1200), replaces ARCH005 | error |
| ARCH007 | `override` of a member whose root declaration is outside `allowed_override_namespaces` (Godot, R3, System) | error |
| ARCH008 | `virtual`/`abstract` member on own class/record (interfaces exempt) | error |
| ARCH009 | Lambda with more than `max_lambda_lines` (4) body lines: make it a named function | warning |
| ARCH010 | Type named `*Manager`, `*Service`, `*Helper(s)`, `*Util(s)`, `*Facade`, `*Wrapper`, `*Controller`, `*Provider` (`banned_type_suffixes`) | error |
| ARCH011 | In a `pure_folders` folder (`Core`): anything from `pure_forbidden_namespaces` (Godot), or wall time, ticks, `Stopwatch`, `Guid.NewGuid`, `Console` (`pure_forbidden_symbols`) | error |
| ARCH012 | More than `max_parameters` (5) parameters, class and struct primary constructors included (overrides, interface implementations and record parameters exempt) | error |
| ARCH014 | A `//` or `/* */` comment that doesn't start with a `comment_tags` tag (`WHY:`, `REF:`); any comment, doc comments included, holding a `comment_banned_markers` word (`TODO`, `FIXME`, `HACK`, `XXX`, `TEMP`) | error |
| ARCH015 | `#if`/`#elif` whose condition holds a literal (`#if false`, `#elif true`, `#if false \|\| X`) | error |
| ARCH016 | Empty `catch` block; a catch-all (`catch`, `Exception`, `SystemException`) without `when` that neither throws nor uses its variable | error |
| ARCH017 | The null-forgiving operator `x!` | error |
| ARCH018 | A method or property whose whole body is one call (`await`, a cast or parentheses around it change nothing) to our own code, passing on only parameters, fields, properties, constants or a `new` object of those (overrides and interface implementations exempt) | error |
| ARCH020 | An interface with exactly one implementing type in the compilation | error |
| ARCH022 | A pass-through function (a hop, see below) whose target is another hop: a chain | error |
| ARCH023 | A method that returns an enum and has an `out` parameter, or returns a reference and has a reference `out`: return a `union` if only one of them counts, a tuple or record if both do (overrides and interface implementations exempt) | error |
| ARCH024 | A type switch over our own interface, abstract or closed type, or union, whose catch-all throws or returns an enum constant: make the family `closed` (or a `union`) and delete the arm | error |
| ARCH025 | A `///` comment with more than `max_doc_lines` (2) lines of text (lines holding only `<summary>` tags don't count) | warning |

Retired, and never reused: ARCH001 (minimum body), ARCH013 (local variables), ARCH019 (inline single-caller helpers),
ARCH021 (one-expression members per file). They measured length where the problem is indirection; ARCH018 and
ARCH022 measure that directly.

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
- **ARCH022**: a hop is a method, local function or getter whose body makes exactly one call into this compilation
  and otherwise only moves values: parameters, locals, fields, properties, constants, `new` objects, casts, `await`,
  `?.`, `??`, and locals that only feed that call. A branch, loop, assignment, lambda, arithmetic, string
  interpolation or any other call is work, and a body with work is not a hop. One hop is fine (a handler that sends a
  command); a hop that calls another hop is reported at the first one. Overrides and interface implementations are
  never reported (Godot names them), but they still count as the middle of a chain. Recursion is left alone.
- **ARCH020** counts own classes, structs and records per interface; a type counts for the interfaces it adds, not
  those its base class brings. Each build sees one compilation, so a test seam (a fake that exists only in the test
  project) is declared with a reasoned per-file override in the project block:
  `[src/.../IClock.cs]` + `dotnet_diagnostic.ARCH020.severity = none  # test seam: tests use FakeClock`.
  ARCH020 and ARCH022 run at compilation end: they show in builds, not live in the editor.
- **ARCH023** leaves `bool TryX(..., out x)` and `void` alone, and a reference next to a value `out` (an array and a
  count).
- **ARCH024** is about the arm that says "unknown" at run time, where the compiler could say it at build time (CS8509,
  an error on `main`). A catch-all that ignores the rest on purpose (`_ => null`, `_ => 0`, `break`) is fine: most
  event switches are like that. The compiler checks switch expressions only, never switch statements.
- **ARCH017** has its own id so a project whose engine API forces `!` can lower it with a reasoned override. In `Core/`
  `!` hides a real null warning; elsewhere those warnings are off, so it does nothing.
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
arch.max_lambda_lines = 4
arch.max_body_lines = 250
arch.max_functions_per_file = 20
arch.max_line_length = 140
arch.max_doc_lines = 2
arch.tab_width = 4
arch.file_warn_lines = 500
arch.file_error_lines = 1200
arch.allowed_override_namespaces = Godot, R3
arch.comment_tags = WHY, REF
arch.comment_banned_markers = TODO, FIXME, HACK, XXX, TEMP

# Severity overrides work as usual, e.g.
# dotnet_diagnostic.ARCH002.severity = suggestion
```

For test projects or other folders, override in a nested `.editorconfig` or a `[tests/**.cs]` section.

## Self-check

The analyzer is written to pass its own rules. Its folder has an `.editorconfig` that allowlists
`Microsoft.CodeAnalysis` overrides, because Roslyn requires subclassing `DiagnosticAnalyzer`. To verify,
temporarily reference the analyzer from a copy of itself, or from a throwaway project that links its `.cs`
files. The expected result is zero ARCH diagnostics.

## Things to verify after the first build

1. **Godot hooks**: a `public override void _Ready() => Init();` on a `Node` subclass should produce
   no ARCH007 and no ARCH022.
2. **Godot generated partials**: no diagnostics from the `*.generated.cs` files Godot's source
   generators emit. If some slip through, check they carry `<auto-generated>`. If they don't, add
   `generated_code = true` for that path in `.editorconfig`.
3. **R3**: a custom `Observable<T>` subclass overriding `SubscribeCore` should be clean.
4. **Records**: `closed record GameCommand;` with `sealed record Draw : GameCommand;` should be clean.
5. **Hops**: `Task Save(int slot) { var path = Paths[slot]; return Persist(path); }` alone is clean; a second function
   whose body only calls `Save` is ARCH022 (and ARCH018).
