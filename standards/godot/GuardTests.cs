// Part of the shared standard (D:/Programming/GameDev/architecture, godot layer); edit it there, then re-vendor.
// The project's test csproj compiles it:  <Compile Include="../../standards/godot/GuardTests.cs" />
// Settings come from standards.json at the project root. File size, role names and Core purity are analyzer rules
// (ARCH005/006, ARCH010, ARCH011); what is left here is project shape that no compiler sees.
using System.Text.Json;

namespace Standards;

/// <summary>Project-shape rules that a test can hold. Each failure names the offending entries.</summary>
public partial class GuardTests
{
    static readonly string[] GameFolders = ["features", "shared", "dev"];
    static readonly System.Text.RegularExpressions.Regex ProjectFile = new(@"\.(csproj|sln|slnx)$");

    static readonly string[] RootAllowed =
    [
        "README.md", "AGENTS.md", "CLAUDE.md", "PLAN.md", "DESIGN.md", "ROADMAP.md", "CHANGELOG.md", "LICENSE",
        "THIRD_PARTY_NOTICES.md", "VENDOR.txt", "project.godot", "export_presets.cfg", "icon.svg", "icon.svg.import",
        "global.json", "vendor.json", "vendor.ps1", "standards.json", "featureflags.json", "local.settings.json",
        "override.cfg", ".editorconfig", ".gitignore", ".gitattributes",
        ".config", ".claude", ".godot", ".git", ".scratch", ".vs", ".vscode", ".idea", "bin", "obj",
        "game", "tests", "tools", "docs", "assets", "addons", "content", "data", "standards", "demo", "dev",
    ];

    [Test]
    public void GameFolderIsFeaturesSharedDev()
    {
        var game = Path.Combine(Root, "game");
        if (!Directory.Exists(game)) return;
        var bad = Directory.GetDirectories(game)
            .Select(Path.GetFileName)
            .Where(d => !GameFolders.Contains(d))
            .Select(d => $"game/{d} (only features/, shared/, dev/: no layer folders)");
        Fail(bad, "unexpected folders in game/");
    }

    [Test]
    public void RootStaysClean()
    {
        var allowed = RootAllowed.Concat(Settings.RootAllow).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var bad = Directory.GetFileSystemEntries(Root)
            .Select(Path.GetFileName)
            .Where(e => !allowed.Contains(e) && !ProjectFile.IsMatch(e))
            .Select(e => $"{e} (notes go to docs/, throwaway output to .scratch/, or list it in standards.json rootAllow)");
        Fail(bad, "unexpected entries in the project root");
    }

    [Test]
    public void FeatureFlagsHaveAnOwnerAndHaveNotExpired()
    {
        var file = Path.Combine(Root, "featureflags.json");
        if (!File.Exists(file)) return;
        using var doc = JsonDocument.Parse(File.ReadAllText(file));
        if (!doc.RootElement.TryGetProperty("feature_management", out var fm)
            || !fm.TryGetProperty("feature_flags", out var flags)) return;
        var bad = new List<string>();
        foreach (var f in flags.EnumerateArray())
        {
            var id = f.TryGetProperty("id", out var i) ? i.GetString() : "?";
            if (!f.TryGetProperty("owner", out _)) bad.Add($"{id}: no owner");
            if (!f.TryGetProperty("expires", out var e) || !DateOnly.TryParse(e.GetString(), out var exp))
                bad.Add($"{id}: no expires date (yyyy-mm-dd)");
            else if (exp < DateOnly.FromDateTime(DateTime.Today))
                bad.Add($"{id}: expired {exp:yyyy-MM-dd} (remove the flag and its losing code path, or extend it on purpose)");
        }
        Fail(bad, "feature flags");
    }

    // ---- project discovery

    static readonly string Root = FindRoot();
    static readonly ProjectSettings Settings = ProjectSettings.Load(Root);

    static string FindRoot()
    {
        for (var d = new DirectoryInfo(AppContext.BaseDirectory); d != null; d = d.Parent)
            if (File.Exists(Path.Combine(d.FullName, "project.godot"))) return d.FullName;
        throw new InvalidOperationException("No project.godot above " + AppContext.BaseDirectory);
    }

    static void Fail(IEnumerable<string> bad, string what)
    {
        var list = bad.ToList();
        if (list.Count > 0) Assert.Fail($"{list.Count} {what}:\n  " + string.Join("\n  ", list));
    }

    sealed class ProjectSettings
    {
        public string[] Ignore { get; set; } = [];
        public string[] RootAllow { get; set; } = [];

        static readonly JsonSerializerOptions Json =
            new() { PropertyNameCaseInsensitive = true, ReadCommentHandling = JsonCommentHandling.Skip };

        public static ProjectSettings Load(string root)
        {
            var f = Path.Combine(root, "standards.json");
            if (!File.Exists(f)) return new ProjectSettings();
            return JsonSerializer.Deserialize<ProjectSettings>(File.ReadAllText(f), Json) ?? new ProjectSettings();
        }
    }
}
