using System;
using System.Linq;

namespace Farvane.StudioLighting;

/// <summary>
/// Public switch and presets for other FNS plugins (FNS Build Tools' radial menu). It is read by
/// type name through reflection, so the caller needs no assembly reference and works
/// when this plugin is not installed. Attached by <see cref="Plugin"/>; null when absent.
/// </summary>
public static class StudioLightingBridge
{
    private static Plugin? _plugin;

    internal static void Attach(Plugin plugin) => _plugin = plugin;

    internal static void Detach(Plugin plugin)
    {
        if (ReferenceEquals(_plugin, plugin)) _plugin = null;
    }

    /// <summary>True when studio lighting is currently enabled in settings.</summary>
    public static bool Enabled => _plugin?.Enabled ?? false;

    /// <summary>Turns studio lighting on or off and returns the resulting status text.</summary>
    public static string Toggle()
    {
        var plugin = _plugin ?? throw new InvalidOperationException("Studio lighting is not running.");
        plugin.Apply(!plugin.Enabled);
        return plugin.Status;
    }

    /// <summary>Built-in presets first, then the player's saved presets. Empty when absent.</summary>
    public static string[] PresetNames => _plugin?.Presets.Select(p => p.Name).ToArray() ?? Array.Empty<string>();

    /// <summary>Name of the preset in use, or null after manual changes.</summary>
    public static string? ActivePreset => _plugin?.ActivePreset;

    /// <summary>True when an A/B preset pair is chosen (v1.2).</summary>
    public static bool CompareReady => _plugin is { CompareA: not null, CompareB: not null };

    /// <summary>Flips between the A and B presets and returns the preset now in use (v1.2).</summary>
    public static string ToggleCompare()
    {
        var plugin = _plugin ?? throw new InvalidOperationException("Studio lighting is not running.");
        try
        {
            return "Compare: " + plugin.ToggleCompare();
        }
        catch (ArgumentException error)
        {
            throw new InvalidOperationException(error.Message);
        }
    }

    /// <summary>Loads a preset (turning studio lighting on if it is off) and returns the status text.</summary>
    public static string ApplyPreset(string name)
    {
        var plugin = _plugin ?? throw new InvalidOperationException("Studio lighting is not running.");
        try
        {
            plugin.LoadPreset(name);
        }
        catch (ArgumentException error)
        {
            throw new InvalidOperationException(error.Message);
        }
        if (!plugin.Enabled) plugin.Apply(true);
        return name + ": " + plugin.Status;
    }
}
