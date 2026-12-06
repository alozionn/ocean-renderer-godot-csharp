@standards/general/AGENTS.md
@standards/csharp/AGENTS.md
@standards/godot/AGENTS.md

# Ocean

Only what is specific to this repo; everything else is the shared standard above. What the ocean is and how to use it
is in `README.md`; every technical choice, value and rejected attempt is in `docs/OCEAN_GUIDE.md` (the original build
brief, kept up to date). Read its "Findings" before changing the look, the foam, the shore or the GPU work.

## Layers (fixed; ask before changing)

| Folder | What | Ships? |
|---|---|---|
| `src/features/Ocean/` | **The renderer**, a drop-in folder: the `Ocean` node, its shaders, the config and parameter models. No UI, lights, sky, camera or command line. | yes |
| `src/features/Demo/` | The showcase scene. Uses only `src/features/Ocean/`'s public API; delete it and the renderer still builds. | yes |
| `src/dev/` | Captures, bursts, bench, GPU self-test (`src/dev/README.md`). Nothing outside it references it. | no |
| `tests/Ocean.Tests/` | The TUnit project and `GuardTests`; the tests of `Core/` sit beside it as `*Tests.cs`. | no |

- **`src/features/Ocean/` is vendored by other repos** at the same path (`godot_tech/terrain` copies it with its
  `vendor.json`, `mushrook-3d` gets it through terrain). Its public API (README "Drop-in usage") is a contract: a
  change to it, or to file paths a consumer loads (`res://src/features/Ocean/ocean.tscn`), is written down in the
  commit message and the README so the consumers can follow.
- `src/features/Ocean/Core/` is pure C# (`System.Numerics`, `System.Text.Json`): it compiles into the game and is
  linked into the tests, so the renderer stays one folder with no extra csproj. Its tests travel with it.
- `dotnet build -p:Ship=true` strips `src/dev/`; rebuild normally before the next dev run or Godot hangs.

## Look and performance

- Art direction (guide section 2): cinematic, soft, sky-driven; the environment colours the water; foam is mostly clear
  water, never brighter than the glint. Port verified recipes as written; change one visual thing at a time and compare
  same-pose captures (captures restart the simulation, so the same pose gives the same sea).
- Performance is non-negotiable (guide section 1): 3 cascades at 512² ≥ 1000 fps at 1080p, at 1024² ≥ 700 fps. Every
  added GPU cost is measured (`--bench`, 3 runs each way) and justified by a same-frame A/B capture.
- Judge foam under `ocean_breeze` at 1:1 and at a low eye-level pose, not only under calm.

## Running it

```powershell
tools/check.ps1                                                   # fix, build, tests, report (-Strict before main)
<godot> --headless --path . --import                              # once per fresh checkout, and after changing a .glsl
<godot> --path . res://src/dev/dev_main.tscn -- --selftest            # GPU checks and foam targets, exit 0/1
<godot> --path . res://src/dev/dev_main.tscn -- --capture=hero,overview --tag=look   # .scratch/captures/
```

`<godot>` is the path in `local.settings.json`. All dev flags are in `src/dev/README.md`. Deviations from the godot
layer: there is no save and one scene, so no `--fresh`/`--slot` and no `--tour`; `--selftest` and the capture poses are
this repo's agent checks. Dev flags use `--name=value`. **No analytics keys** (general §4): the ocean is a renderer with
no commands, events or session state; config changes go through `Ocean.Apply`, a node call, not a command, so there is
no `src/shared/Analytics/keys.txt`. A game that embeds the ocean logs its own commands. A local, gitignored
`override.cfg` (Godot's per-machine override of the project settings) decides which monitor the window opens on.
