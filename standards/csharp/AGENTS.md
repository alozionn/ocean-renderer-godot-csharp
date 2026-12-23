# Engineering standard: C#

The C# layer, on top of `general/AGENTS.md`. Every csproj imports `standards/csharp/CSharp.props` (a Godot game through
`standards/godot/Godot.props`).

## Code shape, in numbers

**[checked]** by the `ArchRules` analyzer (`analyzers/ArchRules.Analyzers/README.md` has the exact definitions;
thresholds are `arch.*` keys in `.editorconfig`). Warnings are fine on a branch, nothing is on `main`.

| Rule | Limit |
|---|---|
| ARCH009 | a lambda has at most 4 lines (else name it) |
| ARCH003 | a function body has at most 250 lines |
| ARCH012 | at most 5 parameters (else pass a record; overrides and interface members exempt) |
| ARCH002 | at most 20 functions per file, `=>` and `{ }` alike |
| ARCH004 | lines at most 140 wide |
| ARCH005 / 006 | files warn above 500 lines, fail above 1200 |
| ARCH007 / 008 | no `virtual`/`abstract` members of our own; `override` only of Godot, R3 or System members |
| ARCH010 | no role names (`*Manager`, `*Service`, `*Helper`...) |
| ARCH011 | `Core/` folders: no Godot, wall time, ticks, `Stopwatch`, `Guid.NewGuid`, `Console` |
| ARCH014 | comments are `// WHY:` (a reason the code can't say) or `// REF:` (a spec, paper, issue, engine doc) only; no `TODO`/`FIXME`/`HACK`/`XXX`/`TEMP` anywhere, no notes, no commented-out code |
| ARCH025 | a `///` comment has at most 2 lines, and exists only for what the name and types can't say (a unit, a range, a surprising rule); most members have none |
| ARCH015 | no `#if false` / `#elif true`: delete dead code instead of switching it off |
| ARCH016 | no empty `catch`; a catch-all (`Exception`, bare `catch`) rethrows or uses the exception, or has a `when` filter |
| ARCH017 | no null-forgiving `!` |
| ARCH018 | no forwarding: a function that only calls our own code with its parameters, fields or constants goes; call the target |
| ARCH020 | no interface with one implementation; a test seam gets a reasoned per-file override in `.editorconfig` |
| ARCH022 | no chains of pass-through functions: one hop that only reshapes values into a call is fine, a hop calling another hop is not |
| ARCH023 | no second result through `out` next to a status or a reference: a `union` if only one of them counts, a tuple or record if both do (`bool TryX(out x)` is fine) |
| ARCH024 | no catch-all that reports an unknown case (`_ => throw`, `_ => Reason.Unknown`) when switching over a family of our own types: make it `closed` and delete the arm |

Tests (`tests/**` and any `*Tests.cs`) skip ARCH009 and may hold 60 functions per file: many short named cases are
the point.

Quick hacks the analyzer can't see are a review matter: a magic number standing in for a rule, a frame or timer wait
that dodges a race, a special case keyed on one id, a `try` around code that shouldn't throw. The fix is the real
change, never a `// WHY:` excusing the shortcut. A `#pragma` keeps its reason as a plain comment on its own line.

## One of several types: `union` and `closed`

Both let the compiler list the cases, so a `switch` expression needs no `_` arm and a forgotten case fails the build on
`main` (CS8509). Consider them first whenever a value can be one of a few kinds; use them when the code gets shorter
or a forgotten case would be a bug.

- **`union`: what one method returns**, when that is one of a few unrelated things. **[checked]** ARCH023.
  ```csharp
  public union Checked<T>(RejectReason, T) where T : class;   // the reason it can't, or what it would use

  CheckServe(c) switch { RejectReason why => why, CustomerVisit visit => Sell(visit, c.Tier) }
  ```
- **`closed record`: a family of our own types that grows**, like commands. Each type stays in its feature's folder; a
  feature with several groups them under its own closed record. **[checked]** ARCH024.
  ```csharp
  public closed record GameCommand;
  public closed record ZoneCommand : GameCommand;             // Execute: ZoneCommand z => DoZone(z)
  public sealed record DigTile(int X, int Y) : ZoneCommand;
  ```
  The closed record is only a label: no members, no behaviour, at most two levels, all in one assembly.
- **Neither** for: two outcomes a `bool TryX(out x)` or null already says well; cases that differ only in a value (an
  enum); saved data (a union is written without its case); hot loops (a union boxes structs and enums); streams (R3's
  `OfType` finds nothing in a stream of unions, closed records work).
- `_` stays right where ignoring the rest is the point (a toast for some events): `_ => null`.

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

- .NET 11 (`global.json` pins the SDK), file-scoped namespaces, records for data.
- **Nullable is on; [checked] in `Core/`.** `?` means "can be missing", and the compiler makes every reader handle it.
  Required strings in content and save records default to `""`, which the loader reports. Outside Core `?` is still
  worth writing, but not checked: Godot fills node fields in `_Ready`. Where a library may
  return null, handle it (`?? throw`), as `!` is banned (ARCH017).
- **One namespace per project** (`<Root>`; tests `<Root>.Tests`). Folders carry the structure; per-folder namespaces
  only add `using` churn and break per-feature partial classes.
- `ImplicitUsings` is on everywhere, without System.Threading and System.Net.Http. Where a name clashes, qualify it.
- No static mutable state outside one host per concern.
- Saves are plain state: System.Text.Json with source generation, versioned migrations, atomic write + `.bak`.
- Tests: TUnit for pure code (`dotnet run --project tests/<Project>.Tests`).
- Libraries in use: R3, TUnit, System.Text.Json source-gen, BannedApiAnalyzers, Microsoft.FeatureManagement (through
  the `featureflags` tech piece). `check.ps1 -Strict` lists outdated packages.
