// FNS Studio Lighting (vanilla mod): the standard FNS screens (kit FnsScreen; docs/UI_STANDARDS.md section 3). The
// plugin's one long settings screen becomes three: Adjust (every value, live), Presets (save, load, rename, delete) and
// Settings (status, hotkey, debug, file). Sliders and check boxes are Avalonia controls built by reflection.
#nullable enable
using System;
using System.Collections.Generic;
using System.Globalization;
using Fns.ModUi;

namespace Farvane.StudioLighting.Mod;

/// <summary>Opens the mod's screens and applies slider changes at most every 150 ms.</summary>
internal sealed class LightingScreens
{
    private static readonly TimeSpan PreviewDelay = TimeSpan.FromMilliseconds(150);

    private readonly FnsUi _ui;
    private readonly StudioApp _app;
    private AdjustView? _adjust;
    private DateTime _flushAt;
    private DateTime _statusAt;

    public LightingScreens(FnsUi ui, StudioApp app)
    {
        _ui = ui;
        _app = app;
    }

    /// <summary>Per frame: flush pending slider changes, refresh the status line once a second.</summary>
    public void Tick()
    {
        if (_adjust == null)
            return;

        if (!_adjust.Screen.IsOpen)
        {
            _adjust = null;
            return;
        }

        if (_adjust.Dirty && DateTime.UtcNow >= _flushAt)
            Guard(_adjust.Screen, "Preview", () => _adjust.Flush());

        if (DateTime.UtcNow >= _statusAt)
        {
            _statusAt = DateTime.UtcNow + TimeSpan.FromSeconds(1);
            Guard(_adjust.Screen, "Status", () => _adjust.RefreshStatus());
        }
    }

    internal bool AdjustOpen => _adjust != null && _adjust.Screen.IsOpen;

    public void OpenAdjust()
    {
        FnsScreen.Open(_ui, "Adjust", screen =>
        {
            var view = new AdjustView(screen, _app, () => _flushAt = DateTime.UtcNow + PreviewDelay);
            _adjust = view;
            view.Build();
        });
    }

    public void OpenPresets()
    {
        FnsScreen.Open(_ui, "Presets", screen =>
        {
            object name = FnsAvalonia.Input("Preset name", LightingSettings.MaxPresetNameLength, 280);
            object list = FnsAvalonia.Stack();
            object active = FnsAvalonia.Hint(string.Empty);

            void Rebuild()
            {
                FnsReflect.Set(active, "Text", "In use: " + (_app.ActivePreset ?? "custom values (save them under a name to keep them)"));
                FnsAvalonia.Clear(list);
                foreach (string builtIn in BuiltInPresets.Names)
                {
                    string preset = builtIn;
                    FnsAvalonia.Add(list, FnsAvalonia.Row(
                        Label(preset + " (built in)", 300),
                        FnsAvalonia.Button("Load", () => Run(screen, () => _app.ApplyPreset(preset)), 90)));
                }

                foreach (string saved in _app.Settings.Presets.Keys)
                {
                    string preset = saved;
                    FnsAvalonia.Add(list, FnsAvalonia.Row(
                        Label(preset, 300),
                        FnsAvalonia.Button("Load", () => Run(screen, () => _app.ApplyPreset(preset)), 90),
                        FnsAvalonia.Button("Rename to name above", () => Run(screen, () =>
                        {
                            string to = LightingSettings.NormalizeName(FnsAvalonia.TextOf(name));
                            _app.RenamePreset(preset, to);
                            Rebuild();
                            return "Renamed " + preset + " to " + to + ".";
                        })),
                        FnsAvalonia.Button("Delete", () => Run(screen, () =>
                        {
                            _app.DeletePreset(preset);
                            Rebuild();
                            return "Deleted " + preset + ".";
                        }), 90)));
                }
            }

            Rebuild();
            FnsAvalonia.Add(screen.Body, active);
            FnsAvalonia.Add(screen.Body, FnsAvalonia.Row(name, FnsAvalonia.Button("Save current as preset", () => Run(screen, () =>
            {
                string preset = LightingSettings.NormalizeName(FnsAvalonia.TextOf(name));
                _app.SavePreset(preset);
                Rebuild();
                return "Saved preset " + preset + ".";
            }))));
            FnsAvalonia.Add(screen.Body, Scroll(list, 520));
            FnsAvalonia.Add(screen.Body, FnsAvalonia.Hint("Loading a preset turns studio lighting on. Presets live in settings.json."));
        });
    }

    public void OpenSettings()
    {
        FnsScreen.Open(_ui, "Settings", screen =>
        {
            object status = FnsAvalonia.Text(string.Empty);
            FnsReflect.Set(status, "TextWrapping", FnsAvalonia.Enum("Media.TextWrapping", "Wrap"));
            FnsReflect.Set(status, "MaxWidth", 640.0);
            void Refresh() => FnsReflect.Set(status, "Text", StatusText(_app));
            Refresh();
            FnsAvalonia.Add(screen.Body, status);

            object hotkey = FnsAvalonia.Input(LightingSettings.DefaultHotkey, 40, 220);
            FnsAvalonia.SetText(hotkey, _app.Settings.Hotkey);
            FnsAvalonia.Add(screen.Body, FnsAvalonia.Row(Label("Hotkey (opens the radial)", 250), hotkey,
                FnsAvalonia.Button("Save hotkey", () => Run(screen, () => _app.SetHotkey(FnsAvalonia.TextOf(hotkey))))));

            object debug = CheckBox("Debug logging (step-by-step lines in the SE2 log)", _app.Settings.DebugLogging,
                on => Run(screen, () => _app.SetDebug(on)));
            FnsAvalonia.Add(screen.Body, debug);
            FnsAvalonia.Add(screen.Body, FnsAvalonia.Hint("Settings file: " + _app.SettingsFile));
            if (_app.LoadWarnings.Count > 0)
                screen.Feedback(string.Join(Environment.NewLine, _app.LoadWarnings), FnsTokens.Caution);
        });
    }

    internal static string StatusText(StudioApp app)
    {
        string text = "Status: " + app.Status + Environment.NewLine +
                      "Mod v" + StudioApp.Version + " · SE2 " + (app.RunningBuild ?? "unknown") + " (checked on " + LightingController.ValidatedBuild + ")";
        if (app.LightsProblem != null)
            text += Environment.NewLine + app.LightsProblem;

        return text;
    }

    // ---- Shared helpers ----

    internal static void Run(FnsScreen screen, Func<string> action)
    {
        try
        {
            screen.Feedback(action());
        }
        catch (Exception error)
        {
            if (!(error is InvalidOperationException || error is ArgumentException))
                StudioLog.Info("Screen action failed: " + error);

            screen.Feedback(StudioLog.Describe(error), FnsTokens.Warning);
        }
    }

    private static void Guard(FnsScreen screen, string what, Action action)
    {
        try
        {
            action();
        }
        catch (Exception error)
        {
            FnsUi.Session.LogOnce("screen:" + what + error.GetType().Name, what + " failed: " + error);
            screen.Feedback(StudioLog.Describe(error), FnsTokens.Warning);
        }
    }

    internal static object Label(string text, double width)
    {
        object label = FnsAvalonia.Text(text);
        FnsReflect.Set(label, "Width", width);
        FnsAvalonia.Align(label, null, "Center");
        return label;
    }

    internal static object Scroll(object content, double maxHeight)
    {
        object scroll = FnsAvalonia.Control("Controls.ScrollViewer");
        FnsReflect.Set(scroll, "Content", content);
        FnsReflect.Set(scroll, "MaxHeight", maxHeight);
        return scroll;
    }

    internal static object CheckBox(string text, bool value, Action<bool> changed)
    {
        object box = FnsAvalonia.Control("Controls.CheckBox");
        FnsReflect.Set(box, "Content", FnsAvalonia.Text(text));
        FnsReflect.Set(box, "IsChecked", (bool?)value);
        FnsReflect.On(box, "IsCheckedChanged", (_, _) => changed(FnsReflect.Get(box, "IsChecked") is true));
        return box;
    }

    internal static bool Checked(object box) => FnsReflect.Get(box, "IsChecked") is true;

    /// <summary>The Adjust screen: sliders and switches for every value, applied live.</summary>
    private sealed class AdjustView
    {
        private readonly StudioApp _app;
        private readonly Action _changed;
        private readonly List<SliderRow> _sliders = new List<SliderRow>();
        private readonly Dictionary<string, object> _boxes = new Dictionary<string, object>(StringComparer.Ordinal);
        private object? _status;
        private object? _enabled;
        private bool _loading;

        public AdjustView(FnsScreen screen, StudioApp app, Action changed)
        {
            Screen = screen;
            _app = app;
            _changed = changed;
        }

        public FnsScreen Screen { get; }

        public bool Dirty { get; private set; }

        public void Build()
        {
            _status = FnsAvalonia.Hint(string.Empty);
            FnsReflect.Set(_status, "TextWrapping", FnsAvalonia.Enum("Media.TextWrapping", "Wrap"));
            FnsReflect.Set(_status, "MaxWidth", 900.0);
            _enabled = CheckBox("Studio lighting on", _app.Enabled, on =>
            {
                if (_loading)
                    return;

                Run(Screen, () =>
                {
                    _app.Apply(on);
                    return on ? "Studio lighting on." : "Studio lighting off; world lighting restored.";
                });
            });

            object left = FnsAvalonia.Stack();
            Add(left, "Key light", 0, LightingValues.KeyMax, 1, "0", v => v.KeyIntensity, (v, x) => v.KeyIntensity = x);
            Add(left, "Ambient fill", 0, 1, 0.01, "0.00", v => v.Ambient, (v, x) => v.Ambient = x);
            Add(left, "Indirect fill", 0, LightingValues.IndirectMax, 0.05, "0.00", v => v.IndirectFill, (v, x) => v.IndirectFill = x);
            Add(left, "Skybox brightness", 0, LightingValues.SkyboxMax, 0.05, "0.00", v => v.SkyboxBrightness, (v, x) => v.SkyboxBrightness = x);
            Add(left, "Exposure (EV)", LightingValues.ExposureMin, LightingValues.ExposureMax, 0.1, "+0.0;-0.0;0", v => v.Exposure, (v, x) => v.Exposure = x);
            Add(left, "Key azimuth (°)", 0, 359, 1, "0", v => v.KeyAzimuth, (v, x) => v.KeyAzimuth = x);
            Add(left, "Key elevation (°)", -90, 90, 1, "0", v => v.KeyElevation, (v, x) => v.KeyElevation = x);
            Add(left, "Fill light (camera)", 0, LightingValues.ExtraLightMax, 0.1, "0.0", v => v.FillLight, (v, x) => v.FillLight = x);
            Add(left, "Rim light (behind grid)", 0, LightingValues.ExtraLightMax, 0.1, "0.0", v => v.RimLight, (v, x) => v.RimLight = x);

            object right = FnsAvalonia.Stack();
            LightingValues current = _app.Current;
            AddBox(right, "SunDisc", "Sun disc", current.SunDisc);
            AddBox(right, "SunFlares", "Sun flares", current.SunFlares);
            AddBox(right, "Shadows", "Directional shadows", current.Shadows);
            AddBox(right, "Bloom", "Bloom", current.Bloom);
            AddBox(right, "EyeAdaptation", "Eye adaptation (auto exposure)", current.EyeAdaptation);
            AddBox(right, "FixedKeyDirection", "Fixed key direction (else the world's sun)", current.FixedKeyDirection);
            AddBox(right, "BlackBackdrop", "Black backdrop (raise Ambient fill)", current.BlackBackdrop);

            FnsAvalonia.Add(Screen.Body, _status);
            FnsAvalonia.Add(Screen.Body, _enabled);
            FnsAvalonia.Add(Screen.Body, Scroll(FnsAvalonia.Row(left, right), 620));
            FnsAvalonia.Add(Screen.Body, FnsAvalonia.Row(
                FnsAvalonia.Button("Default (FNS Studio)", () => Run(Screen, () =>
                {
                    _app.LoadPreset(BuiltInPresets.Studio);
                    Load(_app.Current);
                    return "Loaded " + BuiltInPresets.Studio + ".";
                })),
                FnsAvalonia.Button("Keep these values", () => Run(Screen, () =>
                {
                    Flush();
                    _app.SaveCurrent();
                    return "Saved. Name them on the Presets screen to keep them as a preset.";
                }))));
            FnsAvalonia.Add(Screen.Body, FnsAvalonia.Hint("Changes show at once on this client only; nothing in the world or save changes."));
            Load(current);
            RefreshStatus();
        }

        public void RefreshStatus()
        {
            if (_status == null)
                return;

            FnsReflect.Set(_status, "Text", StatusText(_app) + Environment.NewLine + "In use: " + (_app.ActivePreset ?? "custom values"));
        }

        /// <summary>Applies pending control changes as a live preview.</summary>
        public void Flush()
        {
            if (!Dirty)
                return;

            Dirty = false;
            LightingValues v = _app.Current;
            foreach (SliderRow row in _sliders)
                row.Write(v, (float)row.Value);

            v.SunDisc = Checked(_boxes["SunDisc"]);
            v.SunFlares = Checked(_boxes["SunFlares"]);
            v.Shadows = Checked(_boxes["Shadows"]);
            v.Bloom = Checked(_boxes["Bloom"]);
            v.EyeAdaptation = Checked(_boxes["EyeAdaptation"]);
            v.FixedKeyDirection = Checked(_boxes["FixedKeyDirection"]);
            v.BlackBackdrop = Checked(_boxes["BlackBackdrop"]);
            _app.Preview(v);
        }

        private void Load(LightingValues v)
        {
            _loading = true;
            try
            {
                foreach (SliderRow row in _sliders)
                    row.Value = row.Read(v);

                Set("SunDisc", v.SunDisc);
                Set("SunFlares", v.SunFlares);
                Set("Shadows", v.Shadows);
                Set("Bloom", v.Bloom);
                Set("EyeAdaptation", v.EyeAdaptation);
                Set("FixedKeyDirection", v.FixedKeyDirection);
                Set("BlackBackdrop", v.BlackBackdrop);
                if (_enabled != null)
                    FnsReflect.Set(_enabled, "IsChecked", (bool?)_app.Enabled);
            }
            finally
            {
                _loading = false;
                Dirty = false;
            }
        }

        private void Set(string key, bool value) => FnsReflect.Set(_boxes[key], "IsChecked", (bool?)value);

        private void Changed()
        {
            if (_loading)
                return;

            Dirty = true;
            _changed();
        }

        private void Add(object panel, string label, double min, double max, double step, string format,
            Func<LightingValues, float> read, Action<LightingValues, float> write)
        {
            var row = new SliderRow(label, min, max, step, format, read, write, Changed);
            _sliders.Add(row);
            FnsAvalonia.Add(panel, row.Panel);
        }

        private void AddBox(object panel, string key, string label, bool value)
        {
            object box = CheckBox(label, value, _ => Changed());
            _boxes[key] = box;
            FnsAvalonia.Add(panel, box);
        }
    }

    /// <summary>Label, slider and value text.</summary>
    private sealed class SliderRow
    {
        private readonly object _slider;
        private readonly object _text;
        private readonly string _format;
        private readonly double _step;

        public SliderRow(string label, double min, double max, double step, string format,
            Func<LightingValues, float> read, Action<LightingValues, float> write, Action changed)
        {
            Read = read;
            Write = write;
            _format = format;
            _step = step;
            _slider = FnsAvalonia.Control("Controls.Slider");
            FnsReflect.Set(_slider, "Minimum", min);
            FnsReflect.Set(_slider, "Maximum", max);
            FnsReflect.Set(_slider, "SmallChange", step);
            FnsReflect.Set(_slider, "LargeChange", step * 10);
            FnsReflect.Set(_slider, "Width", 320.0);
            FnsAvalonia.Align(_slider, null, "Center");
            _text = Label(string.Empty, 70);
            FnsReflect.On(_slider, "ValueChanged", (_, _) =>
            {
                ShowValue();
                changed();
            });
            Panel = FnsAvalonia.Row(Label(label, 230), _slider, _text);
        }

        public object Panel { get; }

        public Func<LightingValues, float> Read { get; }

        public Action<LightingValues, float> Write { get; }

        public double Value
        {
            get
            {
                double raw = FnsReflect.Get(_slider, "Value") is double d ? d : 0;
                return Math.Round(raw / _step) * _step;
            }

            set
            {
                FnsReflect.Set(_slider, "Value", value);
                ShowValue();
            }
        }

        private void ShowValue() => FnsReflect.Set(_text, "Text", Value.ToString(_format, CultureInfo.InvariantCulture));
    }
}
