using Farvane.StudioLighting;
using Xunit;

public class CompareAndWorldTests
{
    private static Settings WithSaved(string name)
    {
        var s = new Settings();
        s.Current.KeyIntensity = 77;
        return s.WithPreset(name);
    }

    [Fact]
    public void ABTogglesBetweenThePair()
    {
        var s = WithSaved("Night").WithCompare("FNS Studio", "Night");
        Assert.Equal("FNS Studio", s.CompareA);
        Assert.Equal("Night", s.CompareB);
        // "Night" is active after saving it: the next is A.
        Assert.Equal("FNS Studio", s.NextCompare());
        var a = s.WithLoadedPreset(s.NextCompare());
        Assert.Equal("Night", a.NextCompare());
    }

    [Fact]
    public void ABNeedsTwoDifferentExistingPresets()
    {
        var s = new Settings();
        Assert.Throws<ArgumentException>(() => s.WithCompare("FNS Studio", "FNS Studio"));
        Assert.Throws<ArgumentException>(() => s.WithCompare("FNS Studio", "Missing"));
        Assert.Throws<ArgumentException>(() => s.NextCompare());
    }

    [Fact]
    public void WorldPresetsAreRememberedAndForgotten()
    {
        var s = new Settings().WithWorldPreset("3f2a", "Bench", "Catalogue");
        Assert.Equal(new WorldChoice("Catalogue", "Bench"), s.WorldPresets["3f2a"]);
        Assert.Throws<ArgumentException>(() => s.WithWorldPreset("3f2a", "Bench", "Missing"));
        Assert.Empty(s.WithWorldPreset("3f2a", "Bench", null).WorldPresets);
    }

    [Fact]
    public void RenamingAPresetFollowsIntoCompareAndWorlds()
    {
        var s = WithSaved("Night").WithCompare("Night", "FNS Studio").WithWorldPreset("w1", "Bench", "Night");
        var renamed = s.WithRenamedPreset("Night", "Dusk");
        Assert.Equal("Dusk", renamed.CompareA);
        Assert.Equal("Dusk", renamed.WorldPresets["w1"].Preset);
    }

    [Fact]
    public void NewFieldsRoundTripAndOldFilesStillLoad()
    {
        var file = Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".json");
        try
        {
            var s = WithSaved("Night").WithCompare("FNS Studio", "Night").WithWorldPreset("w1", "Bench", "Night");
            s.Current.FillLight = 3.5f;
            s.Current.RimLight = 12f; // clamped to 10 on load
            s.Save(file);
            var back = Settings.Load(file);
            Assert.Equal("Night", back.CompareB);
            Assert.Equal("Night", back.WorldPresets["w1"].Preset);
            Assert.Equal("Bench", back.WorldPresets["w1"].World);
            Assert.Equal(3.5f, back.Current.FillLight);
            Assert.Equal(LightingValues.ExtraLightMax, back.Current.RimLight);
        }
        finally
        {
            File.Delete(file);
        }
        var old = Settings.Parse("{ \"Version\": 2, \"Enabled\": false }");
        Assert.Null(old.CompareA);
        Assert.Empty(old.WorldPresets);
        Assert.Equal(0f, old.Current.FillLight);
    }

    [Fact]
    public void BuiltInPresetsHaveNoExtraLights()
    {
        foreach (var (name, create) in BuiltInPresets.All)
        {
            var v = create();
            Assert.True(v.FillLight == 0 && v.RimLight == 0, name);
        }
    }

    [Fact]
    public void ExtraLightsCountForSameAs()
    {
        var a = LightingValues.Default();
        var b = a.Clone();
        b.FillLight = 1;
        Assert.False(a.SameAs(b));
    }
}
