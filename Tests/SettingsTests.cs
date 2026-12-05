using Farvane.StudioLighting;
using Xunit;

public class SettingsTests
{
    [Fact]
    public void Version1FileLoadsWithStudioDefaults()
    {
        var settings = Settings.Parse("{ \"Enabled\": true }");
        Assert.True(settings.Enabled);
        Assert.Equal(10f, settings.Current.KeyIntensity);
        Assert.Equal(2f, settings.Current.IndirectFill);
        Assert.Equal(0xC0, settings.Current.AmbientByte);
        Assert.False(settings.Current.Shadows);
        Assert.Empty(settings.Presets);
    }

    [Fact]
    public void MissingFileDefaultsToDisabled()
    {
        var settings = Settings.Load(Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".json"));
        Assert.False(settings.Enabled);
    }

    [Fact]
    public void NonObjectThrows() => Assert.ThrowsAny<System.Text.Json.JsonException>(() => Settings.Parse("[1,2]"));

    [Fact]
    public void BadPresetIsSkippedNotFatal()
    {
        var warnings = new List<string>();
        var settings = Settings.Parse("{ \"Enabled\": true, \"Presets\": { \"Good\": { \"KeyIntensity\": 50 }, \"Bad\": { \"KeyIntensity\": \"bright\" }, \"Odd\": 7 } }", warnings);
        Assert.True(settings.Enabled);
        Assert.Single(settings.Presets);
        Assert.Equal(50f, settings.Presets["Good"].KeyIntensity);
        Assert.Equal(2, warnings.Count);
    }

    [Fact]
    public void OutOfRangeValuesAreClamped()
    {
        var settings = Settings.Parse("{ \"Current\": { \"KeyIntensity\": 9000, \"IndirectFill\": -3, \"Exposure\": 12, \"KeyAzimuth\": -30, \"KeyElevation\": 120, \"BackdropColor\": \"nope\" } }");
        var v = settings.Current;
        Assert.Equal(LightingValues.KeyMax, v.KeyIntensity);
        Assert.Equal(0f, v.IndirectFill);
        Assert.Equal(LightingValues.ExposureMax, v.Exposure);
        Assert.Equal(330f, v.KeyAzimuth);
        Assert.Equal(90f, v.KeyElevation);
        Assert.Equal("#2A2E33", v.BackdropColor);
    }

    [Fact]
    public void SavedPresetWithBuiltInNameIsKeptUnderNewName()
    {
        var settings = Settings.Parse("{ \"Presets\": { \"fns studio\": { \"KeyIntensity\": 20 } } }");
        var only = Assert.Single(settings.Presets);
        Assert.Equal("fns studio (saved)", only.Key);
    }

    [Fact]
    public void SaveLoadRenameDeleteRoundTrip()
    {
        var file = Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".json");
        try
        {
            var s = new Settings { Enabled = true };
            s.Current.KeyIntensity = 77;
            s = s.WithPreset("  My   hangar ");
            Assert.Equal("My hangar", s.ActivePreset);
            s = s.WithRenamedPreset("my hangar", "Dock");
            s.Save(file);
            var loaded = Settings.Load(file);
            Assert.True(loaded.Enabled);
            Assert.Equal(77f, loaded.Presets["Dock"].KeyIntensity);
            Assert.Equal("Dock", loaded.ActivePreset);
            loaded = loaded.WithoutPreset("dock");
            Assert.Empty(loaded.Presets);
            Assert.Null(loaded.ActivePreset);
        }
        finally
        {
            File.Delete(file);
        }
    }

    [Theory]
    [InlineData("FNS Studio")]
    [InlineData("")]
    public void CannotSaveOverBuiltInOrBlank(string name) =>
        Assert.Throws<ArgumentException>(() => new Settings().WithPreset(name));

    [Fact]
    public void RenameRefusesExistingName()
    {
        var s = new Settings().WithPreset("A").WithPreset("B");
        Assert.Throws<ArgumentException>(() => s.WithRenamedPreset("A", "b"));
    }

    [Fact]
    public void LoadingBuiltInReplacesCurrent()
    {
        var s = new Settings();
        s.Current.KeyIntensity = 150;
        var next = s.WithLoadedPreset("shadow check");
        Assert.Equal("Shadow check", next.ActivePreset);
        Assert.True(next.Current.Shadows);
        Assert.Equal(150f, s.Current.KeyIntensity); // original untouched
    }

    [Fact]
    public void DefaultPresetMatchesV1Profile()
    {
        Assert.True(BuiltInPresets.TryGet("FNS Studio", out var v));
        Assert.Equal(10f, v.KeyIntensity);
        Assert.Equal(2f, v.IndirectFill);
        Assert.Equal(0.85f, v.SkyboxBrightness);
        Assert.False(v.SunDisc || v.Shadows || v.Bloom || v.EyeAdaptation || v.SunFlares || v.PlainBackdrop || v.FixedKeyDirection);
    }

    [Fact]
    public void PresetNamesListBuiltInsFirst()
    {
        var names = new Settings().WithPreset("Zed").PresetNames.ToList();
        Assert.Equal(BuiltInPresets.All.Count + 1, names.Count);
        Assert.True(names.Take(BuiltInPresets.All.Count).All(n => n.BuiltIn));
        Assert.Equal(("Zed", false), names.Last());
    }

    [Theory]
    [InlineData("#3584C4", 0x35, 0x84, 0xC4)]
    [InlineData("e96512", 0xE9, 0x65, 0x12)]
    public void ParsesColours(string text, byte r, byte g, byte b)
    {
        Assert.True(LightingValues.TryParseColor(text, out var rgb));
        Assert.Equal((r, g, b), rgb);
        Assert.Equal(text.TrimStart('#').ToUpperInvariant(), LightingValues.FormatColor(rgb).Substring(1));
    }

    [Theory]
    [InlineData("#12345")]
    [InlineData("#GGGGGG")]
    [InlineData(null)]
    public void RejectsBadColours(string? text) => Assert.False(LightingValues.TryParseColor(text, out _));
}

public class SerializationTests
{
    [Fact]
    public void SavedFileHoldsNoComputedProperties()
    {
        var file = Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".json");
        try
        {
            new Settings().WithPreset("A").Save(file);
            var json = File.ReadAllText(file);
            Assert.DoesNotContain("PresetNames", json);
            Assert.DoesNotContain("AmbientByte", json);
            Assert.Contains("\"KeyIntensity\"", json);
        }
        finally
        {
            File.Delete(file);
        }
    }
}
