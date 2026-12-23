# Engineering standard: general

The shared standard for every project under `D:\Programming\GameDev`, in three layers that a project's `AGENTS.md`
includes in order: **general** (this file: how we work, any language), **csharp** (`csharp/AGENTS.md`), **godot**
(`godot/AGENTS.md`). The source is `D:\Programming\GameDev\architecture`; each project vendors it to `standards/` and
never edits that copy. A project's own `AGENTS.md` adds only what is specific to it.

Humans verify; tools enforce. A rule marked **[checked]** has an analyzer, test or script behind it: never weaken that
check to get green. Unmarked rules are judgment; a reviewer holds you to them.

## 1. Working mode

- The active prompt is the priority. Don't revive an older objective because it appears in notes or a past report.
- Stay in the task's files. Expand scope only when the current foundation demonstrably can't carry the result.
- Debugging is an investigation: before each test, say what uncertainty it resolves and what each result would mean;
  after it, update the understanding. If tests stop reducing uncertainty, step back and compare with a reference.
  Prefer one decision-driving diagnostic over a checklist of them.
- Bring a feature to a satisfying stopping point, then stop. No drive-by redesigns.
- Report honestly: what was verified, what wasn't, what failed (with the output). No praise or agreement as padding.
- Keep prose and code compact; optimise for reading and for getting context back after two months away.

## 2. Layout: vertical slices

Code is organised by **feature**, not by technical layer, so a feature can be read, moved or deleted as a unit, and a
reader (human or agent) opens one folder instead of five.

- **A feature owns its commands, events, state, views and save fields.** A file that grows a section per feature (one
  big Commands/Events/Model file) is a smell: split it along features.
- **Shared code must be earned:** something moves to `shared/` when a second feature actually needs it.
- **Pure core, imperative shell:** each feature's rules live in a `Core/` folder with no engine, clock, console or I/O
  (**[checked]** in C#: ARCH011). Time, randomness and output come in and go out through the shell.
- Tests: one test file per feature, named after it, inside the feature's folder, so deleting the feature deletes
  its tests. Only tests that span the whole project live in a separate test folder.
- Notes and decisions: `docs/decisions/<area>.md`. Throwaway output (screenshots, logs, run reports): `.scratch/`
  (ignored).
- **[checked]** The repo root stays clean: README, AGENTS/CLAUDE, PLAN/DESIGN/ROADMAP, project and config files.

## 3. Fewer names, fewer hops

Every function, file and folder is a name to learn and a place to jump to. Fewer, fuller ones keep a feature in one
reading. The C# analyzer holds the numbers (`csharp/AGENTS.md`); the intent is the same in any language:

- **No pass-through code:** a function earns its name by doing work, not by renaming a call. No function that only
  forwards a call, no interface with one implementation (unless the tests need the seam), no wrapper around a library.
  At most one hop between where something is triggered and where the work happens: a handler that sends a command is
  fine, a function that calls a function that calls the command is not (**[checked]** in C#: ARCH018, ARCH020,
  ARCH022). A short function that does real work is fine at any length.
- **No role names:** no `*Manager`, `*Service`, `*Helper`, `*Util`, `*Facade`, `*Wrapper`, `*Controller`,
  `*Provider`. If a name needs one, the code has no clear owner.
- **Few parameters:** a long parameter list wants a record. Keep a function's own state small enough to hold in your
  head; that is judgment, not a count.
- **Files:** split a long file along sub-features, never into `Part1/Part2`. A folder needs about 3 files.
- **Data-oriented:** state is plain records and collections, content is data, behaviour is a small vocabulary in code
  keyed by data. No inheritance trees of our own; prefer composition. (The one exception, in C#: an empty `closed`
  record that groups a family of types, `csharp/AGENTS.md` "One of several types".)
- **Delete, don't deprecate.** Whatever got replaced goes in the same commit: old code paths, flags, assets. No
  commented-out code, no "kept for later".
- **Comments are only WHY or REF:** a reason the code can't say, or a pointer to an outside source. A doc comment that
  repeats the name is noise: rename, or say nothing. No TODOs or notes
  to self: track work in `docs/decisions/<area>.md` or an issue (**[checked]** in C#: ARCH014).
- No suppression of a warning without a reason on the same line.

## 4. Determinism and the agent's eyes and hands

Anything an agent can reproduce, it can assert. Anything it can see, it can check like a person would.

- **One seeded RNG** owned by the session (saved with it); game time moves through the game's clock, never wall time.
- **Every project is playable by agents:** permanent dev flags that start a fresh state, pick a seed, take a
  screenshot, and run a **tour** that drives every screen through real input and exits 1 on a failed step.
- **Look at what you built.** Screenshot every screen touched and compare it side by side with the mockup; fix what
  differs before reporting. Art changes are signalled by the user, so a screenshot never fails a build.
- **Every action has an analytics key.** Whatever changes the state (a player action, a level being generated, an
  enemy's turn) is one command type with a stable key: its type name in snake_case, or `[Analytics("key")]` to keep
  the old key through a rename; noise opts out visibly with `[Analytics(Skip = true)]`. **[checked]** A guard test
  compares the keys with the committed `src/shared/Analytics/keys.txt` and fails on a key that is new, missing or
  gone, and on a command or event field that can't be logged (strings, numbers, bools, enums, and records and lists of
  those).
  One sink in `shared/Analytics` writes commands, their results and events as JSONL; it is off unless a dev flag or a
  player setting turns it on, and nothing leaves the machine until that is decided. With the seed, the command log
  replays a run: that is the bug report.

## 5. Feature flags

For work in progress on the trunk, not for settings. **[checked]** Every flag has an `owner` and an `expires` date
(default 14 days out); an expired flag fails the check. Removing a flag deletes the flag **and the losing code path** in
one commit. Dev flags and player settings are not feature flags.

## 6. Contracts and tests

- **Write the contract before the code, and change it in the same commit as the code.** A feature's contract is its
  commands, events, state shape and save fields, in `docs/decisions/<area>.md`. Before parallel work starts, the shared
  contract (and stub types) land on `main` first.
- **Tests are the specification.** New core logic comes with tests. Prefer guards that fail and name what's missing
  ("command X has no test", "screen Y has no tour step", "key Z has no text") over prose checklists.
- **[checked]** Guard tests never get weakened to pass.

## 7. The check

`tools/check.ps1` is the only command to remember: it fixes what the analyzers can fix, builds, runs the tests and
prints a report (long files, small folders, suppressions, toolchain drift, deviations from the standard).

- `-Strict`: nothing is fixed, warnings are errors, the tours run, and deviations must be clean (section 13).
- **Git hooks** (set by `standards/tools/install.ps1`): every commit runs the check; on `main` it runs `-Strict`.
  Merges into `main` are `--no-ff` so the pre-merge hook runs. Warnings are fine on a branch, never on `main`.

## 8. Definition of done

1. `tools/check.ps1` green on the branch; `-Strict` green before asking to merge.
2. New logic has tests; touched screens have screenshots compared with their mockups, problems fixed.
3. `docs/decisions/<area>.md` updated: decisions taken, what's left, open questions.
4. A fresh-context review (section 9) with its findings resolved or answered.
5. The report says what was verified, what wasn't, and what failed.

## 9. Review

- **The author never approves its own work.** Before merge, a reviewer with a fresh context (a new session, a subagent
  or `/code-review`) gets the diff and the standard, nothing else.
- Every finding states a concrete failure scenario (inputs/state → wrong result). A finding without one is noise.
- The human reads the review, the check output and the screenshots; reading the code is optional.

## 10. Branches and parallel agents

- Short-lived branches, each in its own worktree (`../<project>-wt/<name>`); `main` only on the user's word; never
  push unasked.
- **Land shared infrastructure first** (window stack, input, drag-drop), then branch features from it.
- One feature area per run. Give every agent the same rules, the exact run commands and the definition of done.

## 11. Libraries

- **The engine is the first library.** Before hand-writing what it provides, use its own; if you don't, say why in
  the decision notes.
- Before writing more than ~150 lines of infrastructure (parsing, pathfinding, state machines, serialization...),
  compare against one established library in a short note. If it looks worth it, run a time-boxed spike in a worktree
  and report: lines saved, API fit, compatibility, licence (MIT/Apache/BSD/zlib only), a release in the last 12 months.
  The user decides.
- Each project keeps `docs/decisions/libraries.md`: what each dependency is for, licence, alternative considered, cost
  to remove. Use libraries directly, no wrapper layer; when one replaces hand-written code, delete that code and ban
  its entry points.
- Our own tech pieces (ocean, terrain, featureflags, this standard) are vendored with `vendor.json` + `vendor.ps1`,
  pinned to a commit. A vendored folder is read-only: change it at its source and re-vendor.

## 12. Toolchain upgrades

The user installs new engine and SDK versions by hand; the agent brings the code along when told. Pins live in the
project (layer files say where); `check.ps1` reports when the installed versions differ from them. Steps: bump the pins
→ re-import → read the migration notes for the version range → fix obsolete APIs (an error on `main`) → `-Strict` →
screenshots of every screen → note it in `docs/decisions/toolchain.md`. Package updates follow the same steps.

## 13. Deviating from the standard

A project may differ from the standard, but only visibly, with a reason, and as input for the standard itself.

- **Overrides** go in the project block at the end of `.editorconfig` (below the `# ==== project` marker), each
  setting with its reason on the same line. **[checked]** `-Strict` fails on an override without a reason.
- **Baseline:** when a rule arrives, existing code that breaks it is frozen file by file
  (`standards/tools/install.ps1 -Baseline`). Touching a baselined file is the moment to fix it and drop its line.
  **[checked]** `-Strict` fails when the baseline grows, except in the commit that brings new rules.
- **[checked]** The vendored `standards/` folder is never edited in place.
- Project-only rules live in the project's `AGENTS.md`. `tools/survey.ps1` in the architecture repo lists every
  project's pin, overrides, baseline, suppressions and own rules side by side: an override or rule that several
  projects share is a candidate for the standard; a rule most files are baselined against is one to rethink.

## 14. Temporary context

`CURRENT_WORK.md`, when present, is a disposable handoff. Read it when continuing that work; the prompt overrides it;
delete it when the work moves on.
