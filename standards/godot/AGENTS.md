# Engineering standard: Godot

The Godot layer, on top of `general/AGENTS.md` and `csharp/AGENTS.md`. The game's csproj imports
`standards/godot/Godot.props`; its test csproj compiles `standards/godot/GuardTests.cs`.

## Layout

```
src/                      all hand-written game code starts here
  features/<Feature>/     one folder per feature: its rules, state, commands, events, views, scenes, shaders, tests
    Core/                 the feature's pure rules (compiled into the tests too)
    <Feature>Tests.cs     the feature's tests, next to what they test
  shared/                 what several features really use (session, content, save, window stack, ui kit)
    <Area>/Core/          pure shared pieces
    <Area>Tests.cs        tests of that area
  dev/                    dev flags, tours, demos, capture
tests/<Project>.Tests/    the test project: fixtures, GuardTests and tests that span the whole project
tools/                    converters and scripts (tools/check.ps1 is the one entry point)
docs/decisions/<area>.md  decisions, open questions, what's left
content/ data/ assets/    data, generated packs, art (assets are referenced by key from data, not by path in code)
```

- **[checked]** `src/` holds only `features/`, `shared/`, `dev/` and the main scene. `addons/` and `project.godot`
  stay in the root because Godot requires it.
- Tests live beside the code they test as `*Tests.cs`: `Godot.props` keeps them out of the game build, and the test
  csproj compiles them with `<Compile Include="../../src/**/*Tests.cs" LinkBase="src" />`. Only fixtures and tests
  that read the whole project (guards, localization) stay in `tests/`.
- **[checked]** The root holds only known entries (`GuardTests`; extra ones are listed in `standards.json`
  `rootAllow`).
- The session pattern: `GameSession` (in `shared/Session/Core`) dispatches; each feature adds a partial
  `GameSession.<Feature>.cs` in its own `Core/` with its commands, events and handlers. Views read observables and
  send commands; they never mutate state.
- **Events report, they don't decide.** Rules run in the command's handler, where a reader finds them. In `Core/` only
  the stats counters may subscribe to events; views, sounds, saves and logs subscribe outside it.
- `.cs.uid` files are Godot's: commit them with their `.cs`, never edit them.

## Playable by agents

- Dev flags come after `--` on the Godot command line, are parsed in `src/dev/`, are permanent and are listed in the
  README. Every game has at least `--fresh` (ignore the save), `--slot N` (agents use 7, slot 1 is the player's),
  `--seed N`, `--shot path.png` (screenshot and quit) and `--tour` (drive every screen through real input, exit 1 on a
  failed step). `standards.json` `tours` lists the runs `check.ps1 -Strict` makes, always with `--fresh --slot 7`. Add
  `--fixed-fps 60` (Godot's own) when a run must be frame-exact.
- **Input goes through InputMap actions and focus,** so tours and replays drive the same path a player does.
- Headless runs use the `_console` exe; a fresh checkout or worktree needs `<godot> --headless --path . --import` once,
  and again after changing a `.glsl` (the command line doesn't re-import). The Godot path is in `local.settings.json`
  (`{"godot": "..."}`, git-ignored).

## Godot and C#

- Godot script classes (`partial`, deriving a Godot type) need a public parameterless constructor besides any
  constructor taking dependencies. A script's file name matches its class.
- C# classes aren't Godot class names: find nodes with `FindChildren("*", "", true, false).OfType<T>()`.
- No LINQ or allocations in per-frame code (`_Process`, `_PhysicsProcess`, `_Input`); fine elsewhere.
- Build a screen either in code from art or in `.tscn`, consistently within a feature; don't mix both for one screen.
- `FileAccess` means `Godot.FileAccess` (a global alias in `Godot.props`); qualify other clashes (`Godot.Environment`).
- R3 subscriptions in nodes use `AddTo(this)`. Saves are game state, never node state.
- **Godot is the first library:** tweens, animation, navigation, noise, resources, theming, input remapping and UI
  layout come from the engine before any hand-written version.
- Engine tests: GdUnit4, when a test needs the engine.
- Feature flags use the `featureflags` tech piece (`godot_tech/featureflags`: Microsoft.FeatureManagement, cached reads,
  overrides, F3 panel); `featureflags.json` flags carry `owner` and `expires` (**[checked]** by `GuardTests`).
- Toolchain pins: Godot in the csproj `Sdk="Godot.NET.Sdk/x.y.z"` and `config/features` in `project.godot`; .NET in
  `global.json`. Parallel runs share `user://`: test runs use `--fresh --slot 7`.
