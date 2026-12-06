using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Farvane.StudioLighting;

/// <summary>
/// settings.json. Version 1 held only Enabled; it still loads, with the studio defaults.
/// A preset that does not parse is skipped and reported instead of disabling the plugin.
/// </summary>
public sealed class Settings
{
    public const int CurrentVersion = 2;
    public const int MaxPresetNameLength = 40;

    public int Version { get; set; } = CurrentVersion;
    // Enabling the Pulsar plugin exposes settings; studio changes require opt-in here.
    public bool Enabled { get; set; }
    /// <summary>The values in use, including unsaved slider changes.</summary>
    public LightingValues Current { get; set; } = LightingValues.Default();
    /// <summary>Name of the preset last loaded or saved, for display only.</summary>
    public string? ActivePreset { get; set; } = BuiltInPresets.Studio;
    public SortedDictionary<string, LightingValues> Presets { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    /// <summary>The two presets the A/B toggle flips between.</summary>
    public string? CompareA { get; set; }
    public string? CompareB { get; set; }
    /// <summary>Preset to apply when a world loads, by the world's persistent id.</summary>
    public SortedDictionary<string, WorldChoice> WorldPresets { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    private static readonly JsonSerializerOptions Options = new() { WriteIndented = true };

    public static Settings Load(string file, ICollection<string>? warnings = null)
    {
        if (!File.Exists(file)) return new Settings();
        return Parse(File.ReadAllText(file), warnings);
    }

    /// <summary>Throws JsonException only when the file is not a JSON object at all.</summary>
    public static Settings Parse(string json, ICollection<string>? warnings = null)
    {
        using var document = JsonDocument.Parse(json);
        var root = document.RootElement;
        if (root.ValueKind != JsonValueKind.Object) throw new JsonException("Expected a settings object");
        var settings = new Settings();
        if (root.TryGetProperty(nameof(Enabled), out var enabled) && enabled.ValueKind is JsonValueKind.True or JsonValueKind.False)
            settings.Enabled = enabled.GetBoolean();
        if (root.TryGetProperty(nameof(Current), out var current))
            settings.Current = ReadValues(current, "current values", warnings) ?? LightingValues.Default();
        if (root.TryGetProperty(nameof(ActivePreset), out var active) && active.ValueKind == JsonValueKind.String)
            settings.ActivePreset = NormalizeName(active.GetString());
        if (root.TryGetProperty(nameof(Presets), out var presets) && presets.ValueKind == JsonValueKind.Object)
        {
            foreach (var preset in presets.EnumerateObject())
            {
                var key = NormalizeName(preset.Name);
                if (key.Length == 0) continue;
                // Keep a hand-made preset that shares a built-in name instead of hiding it.
                if (BuiltInPresets.IsBuiltIn(key)) key = UniqueName(settings, key + " (saved)");
                var values = ReadValues(preset.Value, "preset '" + key + "'", warnings);
                if (values is not null) settings.Presets[key] = values;
            }
        }
        if (root.TryGetProperty(nameof(CompareA), out var a) && a.ValueKind == JsonValueKind.String) settings.CompareA = NormalizeName(a.GetString());
        if (root.TryGetProperty(nameof(CompareB), out var b) && b.ValueKind == JsonValueKind.String) settings.CompareB = NormalizeName(b.GetString());
        if (root.TryGetProperty(nameof(WorldPresets), out var worlds) && worlds.ValueKind == JsonValueKind.Object)
        {
            foreach (var world in worlds.EnumerateObject())
            {
                if (world.Value.ValueKind != JsonValueKind.Object) continue;
                var preset = world.Value.TryGetProperty(nameof(WorldChoice.Preset), out var p) && p.ValueKind == JsonValueKind.String ? NormalizeName(p.GetString()) : "";
                var name = world.Value.TryGetProperty(nameof(WorldChoice.World), out var n) && n.ValueKind == JsonValueKind.String ? n.GetString() ?? "" : "";
                if (world.Name.Length > 0 && preset.Length > 0) settings.WorldPresets[world.Name] = new WorldChoice(preset, name);
                else warnings?.Add("Skipped the world preset for " + world.Name + ": no preset name");
            }
        }
        return settings;
    }

    public void Save(string file)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        var temporary = file + ".tmp";
        File.WriteAllText(temporary, JsonSerializer.Serialize(this, Options));
        File.Move(temporary, file, overwrite: true);
    }

    public Settings Clone()
    {
        var copy = new Settings
        {
            Enabled = Enabled,
            Current = Current.Clone(),
            ActivePreset = ActivePreset,
            CompareA = CompareA,
            CompareB = CompareB,
        };
        foreach (var (name, values) in Presets) copy.Presets[name] = values.Clone();
        foreach (var (id, choice) in WorldPresets) copy.WorldPresets[id] = choice;
        return copy;
    }

    /// <summary>Copy with the current values saved under <paramref name="name"/> (overwrites a saved preset).</summary>
    public Settings WithPreset(string? name)
    {
        var key = NormalizeName(name);
        if (key.Length == 0) throw new ArgumentException("Enter a preset name");
        if (BuiltInPresets.IsBuiltIn(key)) throw new ArgumentException(key + " is built in; choose another name");
        var copy = Clone();
        copy.Presets.Remove(key);
        copy.Presets[key] = Current.Clamped();
        copy.ActivePreset = key;
        return copy;
    }

    public Settings WithoutPreset(string? name)
    {
        var copy = Clone();
        copy.Presets.Remove(NormalizeName(name));
        if (string.Equals(copy.ActivePreset, NormalizeName(name), StringComparison.OrdinalIgnoreCase)) copy.ActivePreset = null;
        return copy;
    }

    public Settings WithRenamedPreset(string? from, string? to)
    {
        var source = NormalizeName(from);
        var target = NormalizeName(to);
        if (!Presets.TryGetValue(source, out var values)) throw new ArgumentException("No saved preset named " + source);
        if (target.Length == 0) throw new ArgumentException("Enter a new name");
        if (BuiltInPresets.IsBuiltIn(target)) throw new ArgumentException(target + " is built in; choose another name");
        if (!string.Equals(source, target, StringComparison.OrdinalIgnoreCase) && Presets.ContainsKey(target))
            throw new ArgumentException("A preset named " + target + " already exists");
        var copy = Clone();
        copy.Presets.Remove(source);
        copy.Presets[target] = values.Clone();
        if (string.Equals(copy.ActivePreset, source, StringComparison.OrdinalIgnoreCase)) copy.ActivePreset = target;
        if (string.Equals(copy.CompareA, source, StringComparison.OrdinalIgnoreCase)) copy.CompareA = target;
        if (string.Equals(copy.CompareB, source, StringComparison.OrdinalIgnoreCase)) copy.CompareB = target;
        foreach (var (id, choice) in copy.WorldPresets.ToList())
            if (string.Equals(choice.Preset, source, StringComparison.OrdinalIgnoreCase)) copy.WorldPresets[id] = choice with { Preset = target };
        return copy;
    }

    /// <summary>Copy whose current values come from a built-in or saved preset.</summary>
    public Settings WithLoadedPreset(string? name)
    {
        var key = NormalizeName(name);
        LightingValues values;
        if (BuiltInPresets.TryGet(key, out var builtIn)) values = builtIn;
        else if (Presets.TryGetValue(key, out var saved)) values = saved.Clone();
        else throw new ArgumentException("No preset named " + key);
        var copy = Clone();
        copy.Current = values.Clamped();
        copy.ActivePreset = BuiltInPresets.All.FirstOrDefault(p => string.Equals(p.Name, key, StringComparison.OrdinalIgnoreCase)).Name ?? key;
        return copy;
    }

    public bool HasPreset(string? name) => BuiltInPresets.IsBuiltIn(name) || Presets.ContainsKey(NormalizeName(name));

    /// <summary>Copy with the A/B pair set; both must be existing presets and different.</summary>
    public Settings WithCompare(string? a, string? b)
    {
        var first = NormalizeName(a);
        var second = NormalizeName(b);
        if (!HasPreset(first) || !HasPreset(second)) throw new ArgumentException("Choose two existing presets for A and B");
        if (string.Equals(first, second, StringComparison.OrdinalIgnoreCase)) throw new ArgumentException("A and B are the same preset");
        var copy = Clone();
        copy.CompareA = first;
        copy.CompareB = second;
        return copy;
    }

    /// <summary>The preset the A/B toggle loads next: B while A is active, otherwise A.</summary>
    public string NextCompare()
    {
        if (CompareA is not { } a || CompareB is not { } b || !HasPreset(a) || !HasPreset(b))
            throw new ArgumentException("Choose the A and B presets on the Studio Lighting screen first");
        return string.Equals(ActivePreset, a, StringComparison.OrdinalIgnoreCase) ? b : a;
    }

    /// <summary>Copy that applies <paramref name="preset"/> whenever world <paramref name="id"/> loads; null forgets it.</summary>
    public Settings WithWorldPreset(string id, string world, string? preset)
    {
        if (string.IsNullOrWhiteSpace(id)) throw new ArgumentException("No world is loaded");
        var copy = Clone();
        if (preset is null)
        {
            copy.WorldPresets.Remove(id);
            return copy;
        }
        var key = NormalizeName(preset);
        if (!HasPreset(key)) throw new ArgumentException("No preset named " + key);
        copy.WorldPresets[id] = new WorldChoice(key, world);
        return copy;
    }

    /// <summary>Built-ins first, then saved presets in name order.</summary>
    [JsonIgnore]
    public IEnumerable<(string Name, bool BuiltIn)> PresetNames =>
        BuiltInPresets.All.Select(p => (p.Name, true)).Concat(Presets.Keys.Select(k => (k, false)));

    public static string NormalizeName(string? name)
    {
        var trimmed = string.Join(" ", (name ?? string.Empty).Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        return trimmed.Length > MaxPresetNameLength ? trimmed.Substring(0, MaxPresetNameLength) : trimmed;
    }

    private static LightingValues? ReadValues(JsonElement element, string what, ICollection<string>? warnings)
    {
        try
        {
            if (element.ValueKind != JsonValueKind.Object) throw new JsonException("not an object");
            var values = element.Deserialize<LightingValues>() ?? throw new JsonException("empty");
            return values.Clamped();
        }
        catch (Exception error) when (error is JsonException or InvalidOperationException or FormatException)
        {
            warnings?.Add("Skipped " + what + ": " + error.Message);
            return null;
        }
    }

    private static string UniqueName(Settings settings, string name)
    {
        var candidate = NormalizeName(name);
        for (var i = 2; settings.Presets.ContainsKey(candidate) || BuiltInPresets.IsBuiltIn(candidate); i++)
            candidate = NormalizeName(name + " " + i);
        return candidate;
    }
}

/// <param name="Preset">Preset applied when the world loads.</param>
/// <param name="World">The world's save name when it was chosen, for display.</param>
public sealed record WorldChoice(string Preset, string World);
