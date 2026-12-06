using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text.Json.Serialization;

namespace Farvane.StudioLighting;

/// <summary>
/// One studio lighting setup. Game-independent: the controller maps it onto the
/// renderer's frame settings. Ranges follow Keen's own [Range] attributes where the
/// field has one; DirLightIntensity has none (vanilla default 150), so 0-200 is ours.
/// </summary>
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
    /// <summary>
    /// Hide the skybox: the background renders black. In SE2 4.0.0.3169 BackgroundColor does not
    /// show (neither with HideSkybox nor with a null Skybox), and the skybox's fill light goes too.
    /// </summary>
    public bool BlackBackdrop { get; set; }
    /// <summary>When false the key light follows the world's sun.</summary>
    public bool FixedKeyDirection { get; set; }
    /// <summary>Degrees, as the game's sun override takes them.</summary>
    public float KeyAzimuth { get; set; } = 45f;
    /// <summary>Degrees above the horizon.</summary>
    public float KeyElevation { get; set; } = 35f;

    /// <summary>Fill light at the camera, 0 (off) to 10. A plugin point light that follows the view.</summary>
    public float FillLight { get; set; }
    /// <summary>Rim light behind the looked-at grid, 0 (off) to 10: outlines its silhouette against the background.</summary>
    public float RimLight { get; set; }

    /// <summary>The tuned v1.0 studio profile.</summary>
    public static LightingValues Default() => new();

    public LightingValues Clone() => (LightingValues)MemberwiseClone();

    /// <summary>Returns a copy with every value inside its range and a valid colour.</summary>
    public LightingValues Clamped()
    {
        var c = Clone();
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

    /// <summary>True when both would light the scene the same (slider rounding ignored).</summary>
    public bool SameAs(LightingValues other)
    {
        static bool Near(float a, float b) => Math.Abs(a - b) < 0.001f;
        return Near(KeyIntensity, other.KeyIntensity) && Near(Ambient, other.Ambient) && Near(IndirectFill, other.IndirectFill) &&
            Near(SkyboxBrightness, other.SkyboxBrightness) && Near(Exposure, other.Exposure) && SunDisc == other.SunDisc &&
            SunFlares == other.SunFlares && Shadows == other.Shadows && Bloom == other.Bloom && EyeAdaptation == other.EyeAdaptation &&
            BlackBackdrop == other.BlackBackdrop && FixedKeyDirection == other.FixedKeyDirection &&
            Near(KeyAzimuth, other.KeyAzimuth) && Near(KeyElevation, other.KeyElevation) &&
            Near(FillLight, other.FillLight) && Near(RimLight, other.RimLight);
    }

    /// <summary>Grey level as an sRGB byte for the ambient colour.</summary>
    [JsonIgnore]
    public byte AmbientByte => (byte)Math.Round(Clamp(Ambient, 0, 1, 0) * 255);

    public static string Describe(LightingValues v) => string.Format(CultureInfo.InvariantCulture,
        "key={0:0.#} ambient={1:0.00} indirect={2:0.00} skybox={3:0.00} exposure={4:+0.0;-0.0;0} sunDisc={5} flares={6} shadows={7} bloom={8} eyeAdaptation={9} backdrop={10} keyDirection={11} fill={12:0.#} rim={13:0.#}",
        v.KeyIntensity, v.Ambient, v.IndirectFill, v.SkyboxBrightness, v.Exposure, v.SunDisc, v.SunFlares, v.Shadows,
        v.Bloom, v.EyeAdaptation, v.BlackBackdrop ? "black" : "skybox",
        v.FixedKeyDirection ? v.KeyAzimuth.ToString("0", CultureInfo.InvariantCulture) + "/" + v.KeyElevation.ToString("0", CultureInfo.InvariantCulture) : "world",
        v.FillLight, v.RimLight);

    private static float Clamp(float value, float min, float max, float fallback) =>
        float.IsFinite(value) ? Math.Clamp(value, min, max) : fallback;

    private static float Wrap(float degrees)
    {
        if (!float.IsFinite(degrees)) return 45f;
        var d = degrees % 360f;
        return d < 0 ? d + 360f : d;
    }
}

/// <summary>Read-only presets shipped with the plugin. Not stored in settings.json.</summary>
public static class BuiltInPresets
{
    public const string Studio = "FNS Studio";

    public static readonly IReadOnlyList<(string Name, Func<LightingValues> Create)> All = new (string, Func<LightingValues>)[]
    {
        (Studio, LightingValues.Default),
        // Raking key with real shadows and little fill: reads panel depth and gaps.
        ("Shadow check", () => new LightingValues
        {
            KeyIntensity = 40f, Ambient = 0x50 / 255f, IndirectFill = 0.8f, Shadows = true,
            FixedKeyDirection = true, KeyAzimuth = 60f, KeyElevation = 20f
        }),
        // Flat, even light from a fixed angle for catalogue shots and thumbnails.
        ("Catalogue", () => new LightingValues
        {
            KeyIntensity = 5f, Ambient = 0xD8 / 255f, IndirectFill = 2.5f,
            FixedKeyDirection = true, KeyAzimuth = 30f, KeyElevation = 45f
        }),
    };

    public static bool TryGet(string? name, out LightingValues values)
    {
        foreach (var (n, create) in All)
            if (string.Equals(n, Settings.NormalizeName(name), StringComparison.OrdinalIgnoreCase))
            {
                values = create();
                return true;
            }
        values = LightingValues.Default();
        return false;
    }

    public static bool IsBuiltIn(string? name) => TryGet(name, out _);
}
