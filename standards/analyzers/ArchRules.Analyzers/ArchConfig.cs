using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;

namespace ArchRules.Analyzers;

/// <summary>Thresholds read from .editorconfig ("arch.*" keys), with defaults.</summary>
internal sealed class ArchConfig
{
    private static readonly ImmutableDictionary<string, int> IntDefaults = new Dictionary<string, int>
    {
        ["arch.max_lambda_lines"] = 4,
        ["arch.max_body_lines"] = 250,
        ["arch.max_functions_per_file"] = 20,
        ["arch.max_line_length"] = 140,
        ["arch.tab_width"] = 4,
        ["arch.file_warn_lines"] = 500,
        ["arch.file_error_lines"] = 1200,
        ["arch.max_parameters"] = 5,
        ["arch.max_doc_lines"] = 2,
    }.ToImmutableDictionary();

    public int MaxLambdaLines { get; private set; }
    public int MaxBodyLines { get; private set; }
    public int MaxFunctionsPerFile { get; private set; }
    public int MaxLineLength { get; private set; }
    public int TabWidth { get; private set; }
    public int FileWarnLines { get; private set; }
    public int FileErrorLines { get; private set; }
    public int MaxParameters { get; private set; }
    public int MaxDocLines { get; private set; }
    public ImmutableArray<string> AllowedOverrideNamespaces { get; private set; }
    public ImmutableArray<string> BannedTypeSuffixes { get; private set; }
    public ImmutableArray<string> PureFolders { get; private set; }
    public ImmutableArray<string> PureForbiddenNamespaces { get; private set; }
    public ImmutableArray<string> PureForbiddenSymbols { get; private set; }
    public ImmutableArray<string> CommentTags { get; private set; }
    public ImmutableArray<string> CommentBannedMarkers { get; private set; }

    private const string DefaultBannedSuffixes =
        "Manager, Service, Helper, Helpers, Util, Utils, Facade, Wrapper, Controller, Provider";

    // WHY: wall time, ticks, fresh ids and console output come into a pure folder from the shell, never from inside.
    private const string DefaultPureSymbols =
        "System.DateTime.Now, System.DateTime.UtcNow, System.DateTime.Today, System.DateTimeOffset.Now, " +
        "System.DateTimeOffset.UtcNow, System.Environment.TickCount, System.Environment.TickCount64, " +
        "System.Diagnostics.Stopwatch, System.Guid.NewGuid, System.Console";

    public static ArchConfig Read(AnalyzerOptions options, SyntaxTree tree)
    {
        var o = options.AnalyzerConfigOptionsProvider.GetOptions(tree);
        var ints = IntDefaults.ToDictionary(
            pair => pair.Key,
            pair => o.TryGetValue(pair.Key, out var raw) && int.TryParse(raw.Trim(), out var v) ? v : pair.Value);
        return new ArchConfig
        {
            MaxLambdaLines = ints["arch.max_lambda_lines"],
            MaxBodyLines = ints["arch.max_body_lines"],
            MaxFunctionsPerFile = ints["arch.max_functions_per_file"],
            MaxLineLength = ints["arch.max_line_length"],
            TabWidth = ints["arch.tab_width"],
            FileWarnLines = ints["arch.file_warn_lines"],
            FileErrorLines = ints["arch.file_error_lines"],
            MaxParameters = ints["arch.max_parameters"],
            MaxDocLines = ints["arch.max_doc_lines"],
            // WHY: System is allowed because overriding ToString/Equals or extending a BCL type is not an own
            // hierarchy.
            AllowedOverrideNamespaces = List(o, "arch.allowed_override_namespaces", "Godot, R3, System"),
            BannedTypeSuffixes = List(o, "arch.banned_type_suffixes", DefaultBannedSuffixes),
            PureFolders = List(o, "arch.pure_folders", "Core"),
            PureForbiddenNamespaces = List(o, "arch.pure_forbidden_namespaces", "Godot"),
            PureForbiddenSymbols = List(o, "arch.pure_forbidden_symbols", DefaultPureSymbols),
            CommentTags = List(o, "arch.comment_tags", "WHY, REF"),
            CommentBannedMarkers = List(o, "arch.comment_banned_markers", "TODO, FIXME, HACK, XXX, TEMP"),
        };
    }

    /// <summary>A comma-separated .editorconfig value; set the key to an empty value for an empty list.</summary>
    private static ImmutableArray<string> List(AnalyzerConfigOptions options, string key, string fallback)
    {
        var raw = options.TryGetValue(key, out var value) ? value : fallback;
        return raw
            .Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries)
            .Select(part => part.Trim())
            .Where(part => part.Length > 0)
            .ToImmutableArray();
    }
}
