# architecture

The shared engineering standard for the projects under `D:\Programming\GameDev`: the rules, in layers, and the tools
that enforce them. Projects vendor this whole repo to `standards/` (pinned to a commit), so each one carries the
version it was checked against.

| Folder | What |
|---|---|
| `general/` | `AGENTS.md`: how we work, in any language (layout, naming, determinism, check, review, deviations). |
| `csharp/` | `AGENTS.md`, `CSharp.props` (analyzers, banned APIs, warnings-as-errors on `main`), `csharp.editorconfig`, `BannedSymbols.txt`. |
| `godot/` | `AGENTS.md`, `Godot.props` (imports the C# layer), `godot.editorconfig`, `GuardTests.cs` (project shape). |
| `analyzers/` | `ArchRules.Analyzers`: the code-shape rules (ARCH002-025) as a Roslyn analyzer; `dist/` holds the built dll projects load. |
| `tools/` | `check.ps1`, `install.ps1`, `rollout.ps1`, `survey.ps1`, `vendor.ps1`, git `hooks/`. |
| `projects.json` | The projects that vendor this, for `survey.ps1`. |

## Adding it to a project

1. `vendor.json` at the project root, then `./vendor.ps1 standards` (the first time, copy `tools/vendor.ps1` from here):
   ```json
   { "standards": { "repo": "D:/Programming/GameDev/architecture", "ref": "main", "path": ".", "dest": "standards" } }
   ```
2. `./standards/tools/install.ps1 -Baseline`: `.editorconfig` from the layers (the baseline freezes today's ARCH
   findings), `vendor.ps1`, `tools/check.ps1`, `.gitignore` entries, git hooks.
3. The game csproj: `<Import Project="standards/godot/Godot.props" />` (a plain C# project:
   `standards/csharp/CSharp.props`). Test and tool csprojs import `../../standards/csharp/CSharp.props`; the Godot
   game's test csproj also compiles `<Compile Include="../../standards/godot/GuardTests.cs" />`.
4. `AGENTS.md` starts with the layers it uses, then adds only what is specific to the project; `CLAUDE.md` holds
   `@AGENTS.md`:
   ```markdown
   @standards/general/AGENTS.md
   @standards/csharp/AGENTS.md
   @standards/godot/AGENTS.md
   ```
5. `global.json` pins the .NET SDK; `standards.json` holds the project's settings:
   ```json
   { "ignore": ["ocean", "terrain"], "rootAllow": ["shaders", "i18n"], "tours": ["--tour", "--wtour"] }
   ```
   `ignore`: vendored code the analyzers skip. `rootAllow`: extra root entries. `tours`: dev-flag runs `-Strict` makes.
6. Add the project to `projects.json`.

## Deviations and the baseline

A project's `.editorconfig` is generated: the csharp layer, the godot layer, sections for vendored folders, then the
project's own block below the `# ==== project` marker, which `install.ps1` keeps. That block holds:

- **Overrides**, each with its reason on the line (`dotnet_diagnostic.ARCH004.severity = none  # generated tables`).
- **The baseline**: one section per file that broke a rule when the rule arrived, with those rules lowered to
  `suggestion`. It only shrinks; `check.ps1 -Strict` fails if it grows, except in the commit that re-vendors new rules.

`tools/check.ps1` prints a short deviation report on every run. For the whole picture across projects, run here:

```powershell
tools/survey.ps1 -Out .scratch/survey.md
```

It lists each project's pin and how far behind it is, local edits to its vendored copy, overrides with their reasons,
baseline size per rule, suppressions, analyzer settings in csproj files and the project's own `AGENTS.md` rules, then
the overrides several projects share (candidates for the standard) and the rules most baselined (candidates to
rethink).

## Changing the standard

Edit here and commit (after an analyzer change, rebuild `analyzers/dist`, see its README). Then run it through every
project in `projects.json`:

```powershell
tools/rollout.ps1 -Branch chore/standard-x               # vendor, install, strict check and commit on that branch
tools/rollout.ps1 -Branch chore/standard-x -Baseline     # the same, freezing what breaks a new rule
tools/rollout.ps1 -Branch chore/standard-x -Merge        # then merge into main (the strict hook runs again)
tools/rollout.ps1 -Branch chore/standard-x -Push         # last: push main where there is a GitHub remote
```

A project that fails keeps its changes uncommitted on the branch: fix it there and run the first line again with
`-Continue`, which commits those changes too. A failed merge is undone, and the project goes back to the branch. A new
rule lands with `-Baseline` in the same commit, so existing code is frozen rather than the rule weakened. Push the
standard itself before `-Push`: projects fetch it from GitHub.
