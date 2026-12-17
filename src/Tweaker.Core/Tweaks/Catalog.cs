using System.Text.Json;
using System.Text.Json.Serialization;

namespace Tweaker.Core.Tweaks;

public enum Evidence { Documented, Measurable, Anecdotal }

public enum TweakKind { Setting, Action, Guide }

/// <summary>One catalog entry. Field names follow the product spec (snake_case in JSON).</summary>
public sealed class TweakDefinition
{
    public string Id { get; init; } = "";
    public TweakKind Kind { get; init; } = TweakKind.Setting;
    public string Title { get; init; } = "";
    public string Category { get; init; } = "";
    public string Description { get; init; } = "";
    public Evidence Evidence { get; init; }
    public int Risk { get; init; }
    /// <summary>False = offered as an optional switch for a before/after test, never pushed as a fix.</summary>
    public bool Recommend { get; init; } = true;
    /// <summary>Repeats another entry: no longer listed, but kept so a change made with it can still be undone.</summary>
    public bool Retired { get; init; }
    public List<string> AppliesWhen { get; init; } = [];
    public List<string> BlockedWhen { get; init; } = [];
    /// <summary>"none", or one row per "display", network "adapter" or "startup" entry.</summary>
    public string Target { get; init; } = "none";
    public string Provider { get; init; } = "";
    public JsonElement Args { get; init; }
    public string Read { get; init; } = "";
    public string Apply { get; init; } = "";
    public string Verify { get; init; } = "";
    public string Revert { get; init; } = "";
    public string Test { get; init; } = "";
    public bool RequiresReboot { get; init; }
    public bool RequiresAdmin { get; init; }
    public List<string> SideEffects { get; init; } = [];
    public List<string> Steps { get; init; } = [];
    public List<string> Links { get; init; } = [];
    public string Source { get; init; } = "";

    /// <summary>Tab on the Tweaks page: settings, control_panel, device_manager, registry, kernel, privacy, debloat.</summary>
    public string Section { get; init; } = "";
    /// <summary>Where the same setting lives in Windows, e.g. "Control Panel > Mouse > Pointer Options".</summary>
    public string Where { get; init; } = "";
    /// <summary>What the Open button launches: an ms-settings: URI, a .cpl/.msc, or "regedit:" + key.</summary>
    public string Open { get; init; } = "";

    public bool IsApplicable => Kind is TweakKind.Setting or TweakKind.Action;

    public string? ArgString(string name) =>
        Args.ValueKind == JsonValueKind.Object && Args.TryGetProperty(name, out var v) ? v.ToString() : null;

    /// <summary>Set for a two-way switch (arg "off"): flipping it off writes this value, not just an undo.</summary>
    public string? OffValue => ArgString("off");

    public int? ArgInt(string name) =>
        Args.ValueKind == JsonValueKind.Object && Args.TryGetProperty(name, out var v) && v.TryGetInt32(out var i) ? i : null;
}

public sealed class Myth
{
    public string Title { get; init; } = "";
    public string Verdict { get; init; } = "";
    public string Why { get; init; } = "";
    public string? Link { get; init; }
}

public sealed class TweakCatalog
{
    public int Version { get; init; }
    public List<TweakDefinition> Tweaks { get; init; } = [];

    /// <summary>Settings and actions the app can run.</summary>
    public IEnumerable<TweakDefinition> Applicable => Tweaks.Where(t => t.IsApplicable && !t.Retired);

    public IEnumerable<TweakDefinition> Guides => Tweaks.Where(t => t.Kind == TweakKind.Guide);

    public TweakDefinition? Find(string id) => Tweaks.FirstOrDefault(t => t.Id == id);

    private static readonly JsonSerializerOptions Options = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.SnakeCaseLower) },
    };

    public static TweakCatalog Parse(string json)
    {
        var catalog = JsonSerializer.Deserialize<TweakCatalog>(json, Options)
                      ?? throw new InvalidDataException("Tweak catalog is empty.");
        var errors = Validate(catalog);
        if (errors.Count > 0) throw new InvalidDataException("Tweak catalog is invalid:\n" + string.Join("\n", errors));
        return catalog;
    }

    public static TweakCatalog LoadEmbedded() => Parse(ReadResource("tweaks.json"));

    public static IReadOnlyList<Myth> LoadMyths()
    {
        using var doc = JsonDocument.Parse(ReadResource("myths.json"),
            new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true });
        return doc.RootElement.GetProperty("myths").Deserialize<List<Myth>>(Options) ?? [];
    }

    /// <summary>Package name → friendly title for apps the Debloat section may offer. Nothing outside this list is ever offered.</summary>
    public static IReadOnlyDictionary<string, string> LoadDebloatList()
    {
        using var doc = JsonDocument.Parse(ReadResource("debloat.json"),
            new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true });
        var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var a in doc.RootElement.GetProperty("apps").EnumerateArray())
        {
            var name = a.GetProperty("name").GetString()!;
            if (!IsForbidden(name) && !NeverRemove.Contains(name)) map[name] = a.GetProperty("title").GetString() ?? name;
        }
        return map;
    }

    /// <summary>Apps that must stay even if someone adds them to debloat.json (games, security, Store, frameworks).</summary>
    public static readonly IReadOnlySet<string> NeverRemove = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        "Microsoft.WindowsStore", "Microsoft.XboxGamingOverlay", "Microsoft.GamingApp", "Microsoft.XboxIdentityProvider",
        "Microsoft.Xbox.TCUI", "Microsoft.XboxSpeechToTextOverlay", "Microsoft.SecHealthUI", "Microsoft.DesktopAppInstaller",
        "Microsoft.VCLibs.140.00", "Microsoft.UI.Xaml.2.8", "Microsoft.NET.Native.Framework.2.2", "Microsoft.NET.Native.Runtime.2.2",
        "Microsoft.WindowsTerminal", "Microsoft.WindowsCalculator", "Microsoft.Windows.Photos", "Microsoft.WindowsNotepad",
    };

    /// <summary>
    /// Whether a Store app may be removed: not marked NonRemovable by Windows, not a system-signed package,
    /// not on the never-remove list (Store, Game Bar, Windows Security…) and not security or anti-cheat related.
    /// </summary>
    public static bool IsRemovableApp(Model.InstalledApp a) =>
        !a.NonRemovable && !a.IsSystem && IsRemovableName(a.Name);

    /// <summary>Name-only rules (also enforced again by the removal provider). Curated debloat apps always qualify.</summary>
    public static bool IsRemovableName(string name) =>
        DebloatNames.Value.Contains(name) || IsRemovableByRules(name);

    private static readonly Lazy<HashSet<string>> DebloatNames =
        new(() => LoadDebloatList().Keys.ToHashSet(StringComparer.OrdinalIgnoreCase));

    private static bool IsRemovableByRules(string n) =>
        !NeverRemove.Contains(n) && !IsForbidden(n)
        && !n.StartsWith("Microsoft.Windows.", StringComparison.OrdinalIgnoreCase) // shell components (Start, Search, Settings…)
        && !n.StartsWith("windows.", StringComparison.OrdinalIgnoreCase)
        && !n.StartsWith("Microsoft.UI.Xaml", StringComparison.OrdinalIgnoreCase)
        && !n.StartsWith("Microsoft.VCLibs", StringComparison.OrdinalIgnoreCase)
        && !n.StartsWith("Microsoft.NET.", StringComparison.OrdinalIgnoreCase)
        // Compatibility packs other apps rely on (OpenCL/OpenGL/D3D12 mapping layers, app compat shims).
        && !n.Equals("Microsoft.ApplicationCompatibilityEnhancements", StringComparison.OrdinalIgnoreCase)
        && !n.Equals("Microsoft.D3DMappingLayers", StringComparison.OrdinalIgnoreCase);

    private static string ReadResource(string name)
    {
        using var stream = typeof(TweakCatalog).Assembly.GetManifestResourceStream(name)
                           ?? throw new InvalidOperationException($"{name} resource missing");
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }

    /// <summary>
    /// Product rule 6 (from the spec): nothing may touch these. Matched against each entry's id, provider and args,
    /// and against startup entries the startup tweak would act on.
    /// </summary>
    public static readonly string[] ForbiddenTerms =
    [
        "windowsupdate", "wuauserv", "usosvc", "defender", "windefend", "securityhealth", "smartscreen", "secureboot", "tpm",
        "deviceguard", "hypervisorenforcedcodeintegrity", "hvci", "memoryintegrity", "virtualizationbasedsecurity",
        "featuresettingsoverride", "spectre", "meltdown", "enablelua", "consentpromptbehavior", "vgc", "vgk", "vanguard",
        "faceit", "easyanticheat", "beservice", "battleye",
    ];

    /// <summary>
    /// Rule-6 areas the owner explicitly chose to expose as switches (2026-12-08): automatic Windows Updates and
    /// Defender real-time protection. Every other rule-6 area (Secure Boot, TPM, VBS/HVCI, mitigations, UAC,
    /// anti-cheat, SmartScreen) stays blocked.
    /// </summary>
    public static readonly HashSet<string> UserOverrides = [
        "update.automatic-updates-off", "security.realtime-protection-off",
        "update.services-off", "update.exclude-drivers", "update.no-auto-reboot",
        "security.smartscreen-off", "security.cloud-protection-off", "security.uac-never-notify",
        "security.memory-integrity-off",
    ];

    public static bool IsForbidden(string text)
    {
        var t = text.Replace("\\", "").Replace(" ", "").ToLowerInvariant();
        // An AMD driver value whose name happens to contain "tpm" (RTPM = runtime power management, not the TPM chip).
        t = t.Replace("pp_rtpmcomputef1latency", "", StringComparison.Ordinal);
        return ForbiddenTerms.Any(t.Contains);
    }

    public static List<string> Validate(TweakCatalog c)
    {
        var errors = new List<string>();
        foreach (var dup in c.Tweaks.GroupBy(t => t.Id).Where(g => g.Count() > 1))
            errors.Add($"Duplicate id '{dup.Key}'.");

        foreach (var t in c.Tweaks)
        {
            var who = string.IsNullOrWhiteSpace(t.Id) ? "(no id)" : t.Id;
            var required = new List<(string, string)> { ("id", t.Id), ("title", t.Title), ("description", t.Description), ("source", t.Source) };
            if (t.IsApplicable)
                required.AddRange([("provider", t.Provider), ("read", t.Read), ("apply", t.Apply), ("verify", t.Verify), ("revert", t.Revert), ("test", t.Test)]);
            else if (t.Steps.Count == 0)
                errors.Add($"{who}: a guide needs steps.");
            foreach (var (name, value) in required)
                if (string.IsNullOrWhiteSpace(value)) errors.Add($"{who}: missing '{name}'.");

            if (t.Risk is < 0 or > 3) errors.Add($"{who}: risk must be 0-3.");
            if (t.IsApplicable && t.Risk != 0)
                errors.Add($"{who}: the app only changes risk 0 settings; BIOS, overclocking and firmware are guides.");
            if (t.Source.Contains("needs_verification", StringComparison.OrdinalIgnoreCase))
                errors.Add($"{who}: needs a real source; entries without one stay out of the catalog.");
            if (t.Target is not ("none" or "display" or "adapter" or "startup" or "appx" or "hosts" or "regvalues" or "pcidevice" or "service" or "netprop" or "netdns" or "netip" or "amdgpu")) errors.Add($"{who}: unknown target '{t.Target}'.");
            if (t.Evidence == Evidence.Anecdotal && t.Recommend)
                errors.Add($"{who}: anecdotal entries must be optional (recommend: false) and labelled 'may do nothing'.");

            foreach (var cond in t.AppliesWhen.Concat(t.BlockedWhen))
                if (!Conditions.Known.Contains(cond)) errors.Add($"{who}: unknown condition '{cond}'.");

            if (!UserOverrides.Contains(t.Id)
                && IsForbidden(t.Id + " " + t.Provider + " " + (t.Args.ValueKind == JsonValueKind.Undefined ? "" : t.Args.GetRawText())))
                errors.Add($"{who}: touches a protected area; product rule 6 forbids this.");
        }
        return errors;
    }
}
