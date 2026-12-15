// FNS Studio Lighting (vanilla mod, needs -loadScripts): one lighting setup and the built-in presets. Port of the plugin's
// ClientPlugin/LightingValues.cs (the master for ranges and presets) without System.Text.Json attributes, which Keen's
// SDK Builder does not allow in Scripts/.
#nullable enable
using System;
using System.Collections.Generic;
using System.Globalization;

namespace Farvane.StudioLighting.Mod;

/// <summary>One studio lighting setup. Game-independent: the controller maps it onto the renderer's frame settings.</summary>
public sealed class LightingValues
{
    public const float KeyMax = 200f;
    public const float IndirectMax = 5f;
    public const float ExposureMin = -5f;
    public const float ExposureMax = 5f;
    public const float SkyboxMax = 2f;
    public const float ExtraLightMax = 10f;

    /// <summary>Directional (sun) light intensity. Vanilla uses 150.</summary>
    public float KeyIntensity { get; set; } = 10f;

    /// <summary>Neutral ambient level, 0 (black) to 1 (white); written as a grey ambient colour.</summary>
    public float Ambient { get; set; } = 0xC0 / 255f;

    /// <summary>Indirect (image-based) diffuse light multiplier. Vanilla uses 1.</summary>
    public float IndirectFill { get; set; } = 2f;

    public float SkyboxBrightness { get; set; } = 0.85f;

    /// <summary>Exposure offset in EV, added to the world's own value. Used while eye adaptation is off.</summary>
    public float Exposure { get; set; }

    public bool SunDisc { get; set; }

    public bool SunFlares { get; set; }

    public bool Shadows { get; set; }

    public bool Bloom { get; set; }

    public bool EyeAdaptation { get; set; }

    /// <summary>Hide the skybox: the background renders black, and the skybox's fill light goes too.</summary>
    public bool BlackBackdrop { get; set; }

    /// <summary>When false the key light follows the world's sun.</summary>
    public bool FixedKeyDirection { get; set; }

    /// <summary>Degrees, as the game's sun override takes them.</summary>
    public float KeyAzimuth { get; set; } = 45f;

    /// <summary>Degrees above the horizon.</summary>
    public float KeyElevation { get; set; } = 35f;

    /// <summary>Fill light at the camera, 0 (off) to 10.</summary>
    public float FillLight { get; set; }

    /// <summary>Rim light behind the looked-at grid, 0 (off) to 10.</summary>
    public float RimLight { get; set; }

    /// <summary>The tuned studio profile.</summary>
    public static LightingValues Default() => new LightingValues();

    public LightingValues Clone() => (LightingValues)MemberwiseClone();

    /// <summary>Returns a copy with every value inside its range.</summary>
    public LightingValues Clamped()
    {
        LightingValues c = Clone();
        c.KeyIntensity = Clamp(c.KeyIntensity, 0, KeyMax, 10f);
        c.Ambient = Clamp(c.Ambient, 0, 1, 0xC0 / 255f);
        c.IndirectFill = Clamp(c.IndirectFill, 0, IndirectMax, 2f);
        c.SkyboxBrightness = Clamp(c.SkyboxBrightness, 0, SkyboxMax, 0.85f);
        c.Exposure = Clamp(c.Exposure, ExposureMin, ExposureMax, 0f);
        c.KeyAzimuth = Wrap(c.KeyAzimuth);
        c.KeyElevation = Clamp(c.KeyElevation, -90, 90, 35f);
        c.FillLight = Clamp(c.FillLight, 0, ExtraLightMax, 0f);
        c.RimLight = Clamp(c.RimLight, 0, ExtraLightMax, 0f);
        return c;
    }

    /// <summary>Grey level as an sRGB byte for the ambient colour.</summary>
    public byte AmbientByte => (byte)Math.Round(Clamp(Ambient, 0, 1, 0) * 255);

    public static string Describe(LightingValues v) => string.Format(CultureInfo.InvariantCulture,
        "key={0:0.#} ambient={1:0.00} indirect={2:0.00} skybox={3:0.00} exposure={4:+0.0;-0.0;0} sunDisc={5} flares={6} shadows={7} bloom={8} eyeAdaptation={9} backdrop={10} keyDirection={11} fill={12:0.#} rim={13:0.#}",
        v.KeyIntensity, v.Ambient, v.IndirectFill, v.SkyboxBrightness, v.Exposure, v.SunDisc, v.SunFlares, v.Shadows,
        v.Bloom, v.EyeAdaptation, v.BlackBackdrop ? "black" : "skybox",
        v.FixedKeyDirection ? v.KeyAzimuth.ToString("0", CultureInfo.InvariantCulture) + "/" + v.KeyElevation.ToString("0", CultureInfo.InvariantCulture) : "world",
        v.FillLight, v.RimLight);

    /// <summary>True when both would light the scene the same.</summary>
    public bool SameAs(LightingValues other) =>
        Near(KeyIntensity, other.KeyIntensity) && Near(Ambient, other.Ambient) && Near(IndirectFill, other.IndirectFill) &&
        Near(SkyboxBrightness, other.SkyboxBrightness) && Near(Exposure, other.Exposure) && SunDisc == other.SunDisc &&
        SunFlares == other.SunFlares && Shadows == other.Shadows && Bloom == other.Bloom && EyeAdaptation == other.EyeAdaptation &&
        BlackBackdrop == other.BlackBackdrop && FixedKeyDirection == other.FixedKeyDirection &&
        Near(KeyAzimuth, other.KeyAzimuth) && Near(KeyElevation, other.KeyElevation) &&
        Near(FillLight, other.FillLight) && Near(RimLight, other.RimLight);

    private static bool Near(float a, float b) => Math.Abs(a - b) < 0.001f;

    /// <summary>Reads a value written by <see cref="Write"/> (or by the plugin's settings.json); unknown members are ignored.</summary>
    internal static LightingValues Read(Dictionary<string, object?> o)
    {
        var v = new LightingValues();
        v.KeyIntensity = Float(o, "KeyIntensity", v.KeyIntensity);
        v.Ambient = Float(o, "Ambient", v.Ambient);
        v.IndirectFill = Float(o, "IndirectFill", v.IndirectFill);
        v.SkyboxBrightness = Float(o, "SkyboxBrightness", v.SkyboxBrightness);
        v.Exposure = Float(o, "Exposure", v.Exposure);
        v.SunDisc = Bool(o, "SunDisc", v.SunDisc);
        v.SunFlares = Bool(o, "SunFlares", v.SunFlares);
        v.Shadows = Bool(o, "Shadows", v.Shadows);
        v.Bloom = Bool(o, "Bloom", v.Bloom);
        v.EyeAdaptation = Bool(o, "EyeAdaptation", v.EyeAdaptation);
        v.BlackBackdrop = Bool(o, "BlackBackdrop", v.BlackBackdrop);
        v.FixedKeyDirection = Bool(o, "FixedKeyDirection", v.FixedKeyDirection);
        v.KeyAzimuth = Float(o, "KeyAzimuth", v.KeyAzimuth);
        v.KeyElevation = Float(o, "KeyElevation", v.KeyElevation);
        v.FillLight = Float(o, "FillLight", v.FillLight);
        v.RimLight = Float(o, "RimLight", v.RimLight);
        return v.Clamped();
    }

    /// <summary>The plugin's JSON layout (property names as in its settings.json).</summary>
    internal void Write(MiniJsonWriter w)
    {
        w.Begin();
        w.Number("KeyIntensity", KeyIntensity);
        w.Number("Ambient", Ambient);
        w.Number("IndirectFill", IndirectFill);
        w.Number("SkyboxBrightness", SkyboxBrightness);
        w.Number("Exposure", Exposure);
        w.Bool("SunDisc", SunDisc);
        w.Bool("SunFlares", SunFlares);
        w.Bool("Shadows", Shadows);
        w.Bool("Bloom", Bloom);
        w.Bool("EyeAdaptation", EyeAdaptation);
        w.Bool("BlackBackdrop", BlackBackdrop);
        w.Bool("FixedKeyDirection", FixedKeyDirection);
        w.Number("KeyAzimuth", KeyAzimuth);
        w.Number("KeyElevation", KeyElevation);
        w.Number("FillLight", FillLight);
        w.Number("RimLight", RimLight);
        w.End();
    }

    private static float Float(Dictionary<string, object?> o, string name, float fallback) =>
        MiniJson.Member(o, name) is double d ? (float)d : fallback;

    private static bool Bool(Dictionary<string, object?> o, string name, bool fallback) =>
        MiniJson.Member(o, name) is bool b ? b : fallback;

    private static float Clamp(float value, float min, float max, float fallback) =>
        float.IsFinite(value) ? Math.Clamp(value, min, max) : fallback;

    private static float Wrap(float degrees)
    {
        if (!float.IsFinite(degrees))
            return 45f;

        float d = degrees % 360f;
        return d < 0 ? d + 360f : d;
    }
}

/// <summary>Read-only presets shipped with the mod (the plugin's three). Not stored in settings.json.</summary>
public static class BuiltInPresets
{
    public const string Studio = "FNS Studio";

    /// <summary>Names in menu order.</summary>
    public static readonly string[] Names = { Studio, "Shadow check", "Catalogue" };

    /// <summary>The values of built-in preset <paramref name="name"/>, or null.</summary>
    public static LightingValues? Create(string? name)
    {
        string key = LightingSettings.NormalizeName(name);
        if (string.Equals(key, Studio, StringComparison.OrdinalIgnoreCase))
            return LightingValues.Default();

        // Raking key with real shadows and little fill: reads panel depth and gaps.
        if (string.Equals(key, "Shadow check", StringComparison.OrdinalIgnoreCase))
            return new LightingValues
            {
                KeyIntensity = 40f, Ambient = 0x50 / 255f, IndirectFill = 0.8f, Shadows = true,
                FixedKeyDirection = true, KeyAzimuth = 60f, KeyElevation = 20f,
            };

        // Flat, even light from a fixed angle for catalogue shots and thumbnails.
        if (string.Equals(key, "Catalogue", StringComparison.OrdinalIgnoreCase))
            return new LightingValues
            {
                KeyIntensity = 5f, Ambient = 0xD8 / 255f, IndirectFill = 2.5f,
                FixedKeyDirection = true, KeyAzimuth = 30f, KeyElevation = 45f,
            };

        return null;
    }

    /// <summary>The canonical spelling of a built-in name, or null.</summary>
    public static string? Canonical(string? name)
    {
        string key = LightingSettings.NormalizeName(name);
        foreach (string n in Names)
            if (string.Equals(n, key, StringComparison.OrdinalIgnoreCase))
                return n;

        return null;
    }

    public static bool IsBuiltIn(string? name) => Canonical(name) != null;
}
