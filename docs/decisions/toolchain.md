# Toolchain

## 2026-12-23: Godot 4.7 → 4.8, .NET 10 → 11

Pins: `Godot.NET.Sdk/4.8.0`, `net11.0`, SDK 11.0.100 (`global.json`, latest feature band), `config/features` 4.8.
Migration guide: https://docs.godotengine.org/en/stable/tutorials/migrating/upgrading_to_godot_4.8.html

- The .NET 11 analyzers brought new findings: null-conditional event unsubscribes (IDE0031) and
  `ReadOnlySpan` parameters in `WaveSampler` (CA1517). No behaviour change.
- Checked: self-test passes; hero, close, shore and overview captures match 4.7.
