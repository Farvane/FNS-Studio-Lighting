// FNS Studio Lighting (vanilla mod): the switch and presets for other FNS mods (FNS Build Tools' radial Lighting sector).
// Same members as the plugin's StudioLightingBridge; other mods find it by type name at run time
// ("Farvane.StudioLighting.Mod.StudioLightingBridge"), with no reference. Inactive while the mod stands down.
#nullable enable
using System;
using System.Collections.Generic;

namespace Farvane.StudioLighting.Mod;

/// <summary>Public static switch and presets (read by reflection).</summary>
public static class StudioLightingBridge
{
    private static readonly Holder State = new Holder();

    /// <summary>True when studio lighting is currently enabled in settings.</summary>
    public static bool Enabled => State.App is { StandingDown: false } app && app.Enabled;

    /// <summary>True while the mod runs (not standing down for the Pulsar plugin).</summary>
    public static bool Running => State.App is { StandingDown: false };

    /// <summary>Turns studio lighting on or off and returns the resulting status text.</summary>
    public static string Toggle()
    {
        StudioApp app = Require();
        app.Apply(!app.Enabled);
        return app.Status;
    }

    /// <summary>Built-in presets first, then the player's saved presets.</summary>
    public static string[] PresetNames
    {
        get
        {
            if (State.App is not { StandingDown: false } app)
                return Array.Empty<string>();

            List<string> names = app.Settings.PresetNames();
            return names.ToArray();
        }
    }

    /// <summary>Name of the preset in use, or null after manual changes.</summary>
    public static string? ActivePreset => State.App?.ActivePreset;

    /// <summary>True when an A/B preset pair is chosen.</summary>
    public static bool CompareReady => State.App is { CompareA: not null, CompareB: not null };

    /// <summary>Flips between the A and B presets and returns the preset now in use.</summary>
    public static string ToggleCompare()
    {
        StudioApp app = Require();
        try
        {
            return "Compare: " + app.ToggleCompare();
        }
        catch (ArgumentException error)
        {
            throw new InvalidOperationException(error.Message);
        }
    }

    /// <summary>Loads a preset (turning studio lighting on if it is off) and returns the status text.</summary>
    public static string ApplyPreset(string name)
    {
        StudioApp app = Require();
        try
        {
            return app.ApplyPreset(name);
        }
        catch (ArgumentException error)
        {
            throw new InvalidOperationException(error.Message);
        }
    }

    internal static void Attach(StudioApp app) => State.App = app;

    private static StudioApp Require() =>
        State.App is { StandingDown: false } app ? app : throw new InvalidOperationException("Studio lighting is not running.");

    // KN023: static state lives in a holder object.
    private sealed class Holder
    {
        public StudioApp? App { get; set; }
    }
}
