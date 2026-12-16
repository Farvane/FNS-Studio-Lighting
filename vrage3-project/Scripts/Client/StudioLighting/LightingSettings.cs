// FNS Studio Lighting (vanilla mod): settings.json. Port of the plugin's ClientPlugin/Settings.cs (the master for preset
// rules) without LINQ or System.Text.Json. The file keeps the plugin's layout (Enabled, Current, ActivePreset, Presets,
// CompareA/B, WorldPresets), so a plugin settings.json can be copied in; the mod adds Hotkey, DebugLogging and two test
// switches. A preset that does not parse is skipped and reported; a file that does not load is kept as
// settings.invalid.json before a new one is written.
#nullable enable
using System;
using System.Collections.Generic;
using System.IO;

namespace Farvane.StudioLighting.Mod;

/// <summary>A world's chosen preset and its save name when chosen (for display).</summary>
internal sealed class WorldChoice
{
    public WorldChoice(string preset, string world)
    {
        Preset = preset;
        World = world;
    }

    public string Preset { get; }

    public string World { get; }
}

/// <summary>Settings; immutable by convention (the With* methods return copies).</summary>
internal sealed class LightingSettings
{
    public const int CurrentVersion = 2;
    public const int MaxPresetNameLength = 40;

    /// <summary>The tool's one default chord (FNS-Dev-MCP docs/UI_STANDARDS.md registry).</summary>
    public const string DefaultHotkey = "Ctrl+Alt+F6";

    public bool Enabled { get; set; }

    /// <summary>The values in use, including unsaved changes.</summary>
    public LightingValues Current { get; set; } = LightingValues.Default();

    /// <summary>Name of the preset last loaded or saved, for display only.</summary>
    public string? ActivePreset { get; set; } = BuiltInPresets.Studio;

    public SortedDictionary<string, LightingValues> Presets { get; } = new SortedDictionary<string, LightingValues>(StringComparer.OrdinalIgnoreCase);

    public string? CompareA { get; set; }

    public string? CompareB { get; set; }

    /// <summary>Preset to apply when a world loads, by the world's persistent id.</summary>
    public SortedDictionary<string, WorldChoice> WorldPresets { get; } = new SortedDictionary<string, WorldChoice>(StringComparer.OrdinalIgnoreCase);

    /// <summary>Opens the radial; "" turns it off.</summary>
    public string Hotkey { get; set; } = DefaultHotkey;

    public bool DebugLogging { get; set; }

    /// <summary>Test switch: run the mod even when the Studio Lighting Pulsar plugin is loaded.</summary>
    public bool IgnorePlugin { get; set; }

    /// <summary>Test switch: exercise every feature once after a world loads and log PASS/FAIL lines.</summary>
    public bool SelfTest { get; set; }

    /// <summary>%AppData%\SpaceEngineers2\FNS\StudioLighting\settings.json.</summary>
    public static string DefaultFile() =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "SpaceEngineers2", "FNS", "StudioLighting", "settings.json");

    /// <summary>Loads <paramref name="file"/> (missing = defaults). Throws FormatException when it is not a JSON object.</summary>
    public static LightingSettings Load(string file, ICollection<string>? warnings)
    {
        if (!File.Exists(file))
            return new LightingSettings();

        return Parse(File.ReadAllText(file), warnings);
    }

    /// <summary>
    /// Loads <paramref name="file"/>. One that is not valid is copied to settings.invalid.json and the defaults are used
    /// (the plugin's rule). When it cannot be read or copied, <paramref name="readOnly"/> is true: never save over it.
    /// </summary>
    public static LightingSettings LoadOrReset(string file, ICollection<string> warnings, out bool readOnly)
    {
        readOnly = false;
        try
        {
            return Load(file, warnings);
        }
        catch (FormatException error)
        {
            try
            {
                File.Copy(file, Path.Combine(Path.GetDirectoryName(file)!, "settings.invalid.json"), true);
                warnings.Add("settings.json could not be read (" + error.Message + "); kept as settings.invalid.json and started from the defaults.");
            }
            catch (Exception copy) when (copy is IOException || copy is UnauthorizedAccessException)
            {
                readOnly = true;
                warnings.Add("settings.json could not be read (" + error.Message + ") or backed up (" + copy.Message + "); running on the defaults and not saving over it.");
            }
        }
        catch (Exception error) when (error is IOException || error is UnauthorizedAccessException)
        {
            readOnly = true;
            warnings.Add("settings.json could not be read (" + error.Message + "); running on the defaults and not saving over it.");
        }

        return new LightingSettings();
    }

    public static LightingSettings Parse(string json, ICollection<string>? warnings)
    {
        if (MiniJson.Parse(json) is not Dictionary<string, object?> root)
            throw new FormatException("Expected a settings object");

        var s = new LightingSettings();
        if (MiniJson.Member(root, "Enabled") is bool enabled)
            s.Enabled = enabled;

        if (MiniJson.Member(root, "Current") is Dictionary<string, object?> current)
            s.Current = LightingValues.Read(current);

        if (MiniJson.Member(root, "ActivePreset") is string active)
            s.ActivePreset = NormalizeName(active);

        if (MiniJson.Member(root, "Presets") is Dictionary<string, object?> presets)
        {
            foreach (KeyValuePair<string, object?> preset in presets)
            {
                string key = NormalizeName(preset.Key);
                if (key.Length == 0)
                    continue;

                // Keep a hand-made preset that shares a built-in name instead of hiding it.
                if (BuiltInPresets.IsBuiltIn(key))
                    key = UniqueName(s, key + " (saved)");

                if (preset.Value is Dictionary<string, object?> values)
                    s.Presets[key] = LightingValues.Read(values);
                else
                    warnings?.Add("Skipped preset '" + key + "': not an object");
            }
        }

        if (MiniJson.Member(root, "CompareA") is string a)
            s.CompareA = NormalizeName(a);

        if (MiniJson.Member(root, "CompareB") is string b)
            s.CompareB = NormalizeName(b);

        if (MiniJson.Member(root, "WorldPresets") is Dictionary<string, object?> worlds)
        {
            foreach (KeyValuePair<string, object?> world in worlds)
            {
                if (world.Value is not Dictionary<string, object?> choice)
                    continue;

                string preset = MiniJson.Member(choice, "Preset") is string p ? NormalizeName(p) : string.Empty;
                string name = MiniJson.Member(choice, "World") as string ?? string.Empty;
                if (world.Key.Length > 0 && preset.Length > 0)
                    s.WorldPresets[world.Key] = new WorldChoice(preset, name);
                else
                    warnings?.Add("Skipped the world preset for " + world.Key + ": no preset name");
            }
        }

        if (MiniJson.Member(root, "Hotkey") is string hotkey)
            s.Hotkey = hotkey.Trim();

        if (MiniJson.Member(root, "DebugLogging") is bool debug)
            s.DebugLogging = debug;

        if (MiniJson.Member(root, "IgnorePlugin") is bool ignore)
            s.IgnorePlugin = ignore;

        if (MiniJson.Member(root, "SelfTest") is bool selfTest)
            s.SelfTest = selfTest;

        return s;
    }

    public string ToJson()
    {
        var w = new MiniJsonWriter();
        w.Begin();
        w.Number("Version", CurrentVersion);
        w.Bool("Enabled", Enabled);
        w.Name("Current");
        Current.Write(w);
        w.String("ActivePreset", ActivePreset);
        w.Name("Presets");
        w.Begin();
        foreach (KeyValuePair<string, LightingValues> preset in Presets)
        {
            w.Name(preset.Key);
            preset.Value.Write(w);
        }

        w.End();
        w.String("CompareA", CompareA);
        w.String("CompareB", CompareB);
        w.Name("WorldPresets");
        w.Begin();
        foreach (KeyValuePair<string, WorldChoice> world in WorldPresets)
        {
            w.Name(world.Key);
            w.Begin();
            w.String("Preset", world.Value.Preset);
            w.String("World", world.Value.World);
            w.End();
        }

        w.End();
        w.String("Hotkey", Hotkey);
        w.Bool("DebugLogging", DebugLogging);
        if (IgnorePlugin)
            w.Bool("IgnorePlugin", IgnorePlugin);

        if (SelfTest)
            w.Bool("SelfTest", SelfTest);

        w.End();
        return w.ToString();
    }

    /// <summary>Writes through a temporary file, so a failed write leaves the old file.</summary>
    public void Save(string file)
    {
        string? directory = Path.GetDirectoryName(file);
        if (!string.IsNullOrEmpty(directory))
            Directory.CreateDirectory(directory);

        string temporary = file + ".tmp";
        File.WriteAllText(temporary, ToJson());
        File.Move(temporary, file, true);
    }

    public LightingSettings Clone()
    {
        var copy = new LightingSettings
        {
            Enabled = Enabled,
            Current = Current.Clone(),
            ActivePreset = ActivePreset,
            CompareA = CompareA,
            CompareB = CompareB,
            Hotkey = Hotkey,
            DebugLogging = DebugLogging,
            IgnorePlugin = IgnorePlugin,
            SelfTest = SelfTest,
        };
        foreach (KeyValuePair<string, LightingValues> preset in Presets)
            copy.Presets[preset.Key] = preset.Value.Clone();

        foreach (KeyValuePair<string, WorldChoice> world in WorldPresets)
            copy.WorldPresets[world.Key] = world.Value;

        return copy;
    }

    /// <summary>Copy with the current values saved under <paramref name="name"/> (overwrites a saved preset).</summary>
    public LightingSettings WithPreset(string? name)
    {
        string key = NormalizeName(name);
        if (key.Length == 0)
            throw new ArgumentException("Enter a preset name");

        if (BuiltInPresets.IsBuiltIn(key))
            throw new ArgumentException(key + " is built in; choose another name");

        LightingSettings copy = Clone();
        copy.Presets.Remove(key);
        copy.Presets[key] = Current.Clamped();
        copy.ActivePreset = key;
        return copy;
    }

    public LightingSettings WithoutPreset(string? name)
    {
        string key = NormalizeName(name);
        if (!Presets.ContainsKey(key))
            throw new ArgumentException("No saved preset named " + key);

        LightingSettings copy = Clone();
        copy.Presets.Remove(key);
        if (string.Equals(copy.ActivePreset, key, StringComparison.OrdinalIgnoreCase))
            copy.ActivePreset = null;

        return copy;
    }

    public LightingSettings WithRenamedPreset(string? from, string? to)
    {
        string source = NormalizeName(from);
        string target = NormalizeName(to);
        if (!Presets.TryGetValue(source, out LightingValues? values))
            throw new ArgumentException("No saved preset named " + source);

        if (target.Length == 0)
            throw new ArgumentException("Enter a new name");

        if (BuiltInPresets.IsBuiltIn(target))
            throw new ArgumentException(target + " is built in; choose another name");

        if (!string.Equals(source, target, StringComparison.OrdinalIgnoreCase) && Presets.ContainsKey(target))
            throw new ArgumentException("A preset named " + target + " already exists");

        LightingSettings copy = Clone();
        copy.Presets.Remove(source);
        copy.Presets[target] = values.Clone();
        if (string.Equals(copy.ActivePreset, source, StringComparison.OrdinalIgnoreCase))
            copy.ActivePreset = target;

        if (string.Equals(copy.CompareA, source, StringComparison.OrdinalIgnoreCase))
            copy.CompareA = target;

        if (string.Equals(copy.CompareB, source, StringComparison.OrdinalIgnoreCase))
            copy.CompareB = target;

        var ids = new List<string>(copy.WorldPresets.Keys);
        foreach (string id in ids)
            if (string.Equals(copy.WorldPresets[id].Preset, source, StringComparison.OrdinalIgnoreCase))
                copy.WorldPresets[id] = new WorldChoice(target, copy.WorldPresets[id].World);

        return copy;
    }

    /// <summary>Copy whose current values come from a built-in or saved preset.</summary>
    public LightingSettings WithLoadedPreset(string? name)
    {
        string key = NormalizeName(name);
        LightingValues values;
        string active;
        LightingValues? builtIn = BuiltInPresets.Create(key);
        if (builtIn != null)
        {
            values = builtIn;
            active = BuiltInPresets.Canonical(key)!;
        }
        else if (Presets.TryGetValue(key, out LightingValues? saved))
        {
            values = saved.Clone();
            active = key;
        }
        else
        {
            throw new ArgumentException("No preset named " + key);
        }

        LightingSettings copy = Clone();
        copy.Current = values.Clamped();
        copy.ActivePreset = active;
        return copy;
    }

    public bool HasPreset(string? name) => BuiltInPresets.IsBuiltIn(name) || Presets.ContainsKey(NormalizeName(name));

    /// <summary>Copy with the A/B pair set; both must be existing presets and different.</summary>
    public LightingSettings WithCompare(string? a, string? b)
    {
        string first = NormalizeName(a);
        string second = NormalizeName(b);
        if (!HasPreset(first) || !HasPreset(second))
            throw new ArgumentException("Choose two existing presets for A and B");

        if (string.Equals(first, second, StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException("A and B are the same preset");

        LightingSettings copy = Clone();
        copy.CompareA = first;
        copy.CompareB = second;
        return copy;
    }

    /// <summary>True when A and B are both existing presets.</summary>
    public bool CompareReady() => CompareA != null && CompareB != null && HasPreset(CompareA) && HasPreset(CompareB);

    /// <summary>The preset the A/B toggle loads next: B while A is active, otherwise A.</summary>
    public string NextCompare()
    {
        if (CompareA == null || CompareB == null || !HasPreset(CompareA) || !HasPreset(CompareB))
            throw new ArgumentException("Choose the A and B presets first (radial: Compare, Choose A and B)");

        return string.Equals(ActivePreset, CompareA, StringComparison.OrdinalIgnoreCase) ? CompareB : CompareA;
    }

    /// <summary>Copy that applies <paramref name="preset"/> whenever world <paramref name="id"/> loads; null forgets it.</summary>
    public LightingSettings WithWorldPreset(string id, string world, string? preset)
    {
        if (string.IsNullOrWhiteSpace(id))
            throw new ArgumentException("No world is loaded");

        LightingSettings copy = Clone();
        if (preset == null)
        {
            copy.WorldPresets.Remove(id);
            return copy;
        }

        string key = NormalizeName(preset);
        if (!HasPreset(key))
            throw new ArgumentException("No preset named " + key);

        copy.WorldPresets[id] = new WorldChoice(key, world);
        return copy;
    }

    /// <summary>Built-ins first, then saved presets in name order.</summary>
    public List<string> PresetNames()
    {
        var names = new List<string>(BuiltInPresets.Names);
        foreach (string key in Presets.Keys)
            names.Add(key);

        return names;
    }

    public static string NormalizeName(string? name)
    {
        string trimmed = string.Join(" ", (name ?? string.Empty).Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        return trimmed.Length > MaxPresetNameLength ? trimmed.Substring(0, MaxPresetNameLength) : trimmed;
    }

    private static string UniqueName(LightingSettings settings, string name)
    {
        string candidate = NormalizeName(name);
        for (int i = 2; settings.Presets.ContainsKey(candidate) || BuiltInPresets.IsBuiltIn(candidate); i++)
            candidate = NormalizeName(name + " " + i);

        return candidate;
    }
}
