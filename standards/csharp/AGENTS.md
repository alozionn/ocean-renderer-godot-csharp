# Engineering standard: C#

The C# layer, on top of `general/AGENTS.md`. Every csproj imports `standards/csharp/CSharp.props` (a Godot game through
`standards/godot/Godot.props`).

## Code shape, in numbers

**[checked]** by the `ArchRules` analyzer (`analyzers/ArchRules.Analyzers/README.md` has the exact definitions;
thresholds are `arch.*` keys in `.editorconfig`). Warnings are fine on a branch, nothing is on `main`.

| Rule | Limit |
|---|---|
| ARCH001 | a `{ }` body has at least 3 code lines (else write it as `=>` or inline it; overrides, interface members and constructors exempt) |
| ARCH009 | a lambda has at most 4 lines (else name it) |
| ARCH003 | a function body has at most 250 lines |
| ARCH012 | at most 5 parameters (else pass a record; overrides and interface members exempt) |
| ARCH013 | at most 8 local variables |
| ARCH002 | at most 10 functions per file |
| ARCH004 | lines at most 120 wide |
| ARCH005 / 006 | files warn above 500 lines, fail above 1200 |
| ARCH007 / 008 | no `virtual`/`abstract` members of our own; `override` only of Godot, R3 or System members |
| ARCH010 | no role names (`*Manager`, `*Service`, `*Helper`...) |
| ARCH011 | `Core/` folders: no Godot, wall time, ticks, `Stopwatch`, `Guid.NewGuid`, `Console` |
| ARCH014 | comments are `// WHY:` (a reason the code can't say) or `// REF:` (a spec, paper, issue, engine doc) only; no `TODO`/`FIXME`/`HACK`/`XXX`/`TEMP` anywhere, no notes, no commented-out code; `///` docs allowed |
| ARCH015 | no `#if false` / `#elif true`: delete dead code instead of switching it off |
| ARCH016 | no empty `catch`; a catch-all (`Exception`, bare `catch`) rethrows or uses the exception, or has a `when` filter |
| ARCH017 | no null-forgiving `!` |
| ARCH018 | no forwarding: a function that only calls our own code with its parameters, fields or constants goes; call the target |
| ARCH019 | a private helper under 5 lines with one caller is inlined there |
| ARCH020 | no interface with one implementation; a test seam gets a reasoned per-file override in `.editorconfig` |

Tests (`tests/**`) skip ARCH001 and ARCH009 and may hold 60 functions per file: many short named cases are the point.

Quick hacks the analyzer can't see are a review matter: a magic number standing in for a rule, a frame or timer wait
that dodges a race, a special case keyed on one id, a `try` around code that shouldn't throw. The fix is the real
change, never a `// WHY:` excusing the shortcut. A `#pragma` keeps its reason as a plain comment on its own line.

## Banned APIs and analyzers

- **[checked]** `BannedSymbols.txt`: `DateTime.Now`, unseeded `new Random()`, `Thread.Sleep`, Newtonsoft.
- **[checked]** .NET analyzers at `latest-recommended` plus code style in the build: unused usings, members, parameters
  and assignments, unreachable code and needless casts are warnings (`csharp/csharp.editorconfig`, with the reasons
  for every rule turned off). Culture rules CA1305/CA1310 stay on: a "ro" locale must not change how numbers parse or
  save.
- **[checked]** Modern syntax as warnings: `new()`, collection expressions `[1, 2]` / `[]`, switch expressions,
  patterns (`is not`, `is > 0 and < 10`, `is T t`), `^1` and ranges, `??` / `??=` / `?.` / `?? throw`, `using var`,
  auto-properties, primary constructors in `Core/`. You don't need to know them: `check.ps1` on a branch rewrites old
  forms (`dotnet format style`), `-Strict` blocks what's left. `.ToList()` chains stay (IDE0305 off).
- **No whitespace formatter.** CSharpier grew the code 30% and `dotnet format whitespace` churned brace styles. Follow
  the style of the file you are in, one statement per line, no gratuitous line breaks.

## Language

- .NET 10 (`global.json` pins the SDK), nullable disabled, file-scoped namespaces, records for data.
- **One namespace per project** (`<Root>`; tests `<Root>.Tests`). Folders carry the structure; per-folder namespaces
  only add `using` churn and break per-feature partial classes.
- `ImplicitUsings` is on everywhere, without System.Threading and System.Net.Http. Where a name clashes, qualify it.
- No static mutable state outside one host per concern.
- Saves are plain state: System.Text.Json with source generation, versioned migrations, atomic write + `.bak`.
- Tests: TUnit for pure code (`dotnet run --project tests/<Project>.Tests`).
- Libraries in use: R3, TUnit, System.Text.Json source-gen, BannedApiAnalyzers, Microsoft.FeatureManagement (through
  the `featureflags` tech piece). `check.ps1 -Strict` lists outdated packages.
