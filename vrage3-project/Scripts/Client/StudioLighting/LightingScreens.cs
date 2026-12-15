// FNS Studio Lighting (vanilla mod): the standard FNS screens (kit FnsScreen; docs/UI_STANDARDS.md section 3). The
// plugin's one long settings screen becomes four: Adjust (every value, live, saved on close), Presets (save, load, rename,
// delete), Compare (the A/B pair) and Settings (status, hotkey, debug, file). Sliders, check boxes and lists are Avalonia
// controls built by reflection.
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
            SaveEdits();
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

    /// <summary>Self-test access to a control of the open Adjust screen (slider label or check box key).</summary>
    internal object? AdjustControl(string key) => _adjust?.Control(key);

    /// <summary>Applies and saves what was changed on the Adjust screen (it closed, or the world is closing).</summary>
    internal void SaveEdits()
    {
        if (_adjust == null)
            return;

        try
        {
            _adjust.Flush();
            if (_adjust.Edited)
                _app.SaveCurrent();

            _adjust.Edited = false;
        }
        catch (Exception error)
        {
            // The values stay live for this session; the next save retries.
            StudioLog.Info("Adjust: could not save the values: " + error.GetType().Name + ": " + error.Message);
            _ui.Toast("The lighting values could not be saved: " + StudioLog.Describe(error));
        }
    }

    /// <summary>"Compare": choose any two presets as A and B, and switch between them.</summary>
    public void OpenCompare()
    {
        FnsScreen.Open(_ui, "Compare", screen =>
        {
            List<string> names = _app.Settings.PresetNames();
            string first = Find(names, _app.CompareA) ?? BuiltInPresets.Studio;
            string second = Find(names, _app.CompareB) ?? Other(names, first);
            object a = List(names, first);
            object b = List(names, second);
            object pair = FnsAvalonia.Hint(string.Empty);
            void Refresh() => FnsAvalonia.SetText(pair, _app.CompareA == null || _app.CompareB == null
                ? "No pair set yet."
                : "Pair in use: " + _app.CompareA + " / " + _app.CompareB + ". Showing " + (_app.ActivePreset ?? "custom values") + ".");
            Refresh();
            FnsAvalonia.Add(screen.Body, pair);
            FnsAvalonia.Add(screen.Body, FnsAvalonia.Row(Label("A", 30), a, Label("B", 30), b));
            FnsAvalonia.Add(screen.Body, FnsAvalonia.Row(
                FnsAvalonia.Button("Set A/B", () => Run(screen, () =>
                {
                    _app.SetCompare(Selected(a), Selected(b));
                    Refresh();
                    return "A/B pair: " + _app.CompareA + " / " + _app.CompareB + ".";
                }), 120),
                FnsAvalonia.Button("Toggle A/B", () => Run(screen, () =>
                {
                    string now = _app.ToggleCompare();
                    Refresh();
                    return "Now showing " + now + ".";
                }), 120)));
            FnsAvalonia.Add(screen.Body, FnsAvalonia.Hint("Set the pair first; Toggle A/B is also in the menu (Compare) and turns studio lighting on."));
        });
    }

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

    /// <summary>A drop-down list of names.</summary>
    internal static object List(List<string> names, string selected)
    {
        object list = FnsAvalonia.Control("Controls.ComboBox");
        FnsReflect.Set(list, "FontSize", FnsTokens.BodySize);
        FnsReflect.Set(list, "Width", 280.0);
        FnsReflect.Set(list, "ItemsSource", names);
        FnsReflect.Set(list, "SelectedItem", selected);
        return list;
    }

    internal static string? Selected(object list) => FnsReflect.Get(list, "SelectedItem") as string;

    private static string? Find(List<string> names, string? wanted)
    {
        foreach (string name in names)
            if (string.Equals(name, wanted, StringComparison.OrdinalIgnoreCase))
                return name;

        return null;
    }

    private static string Other(List<string> names, string taken)
    {
        foreach (string name in names)
            if (!string.Equals(name, taken, StringComparison.OrdinalIgnoreCase))
                return name;

        return taken;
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
        private object? _reasons;
        private bool _loading;

        public AdjustView(FnsScreen screen, StudioApp app, Action changed)
        {
            Screen = screen;
            _app = app;
            _changed = changed;
        }

        public FnsScreen Screen { get; }

        public bool Dirty { get; private set; }

        /// <summary>True after a change that is live but not saved yet.</summary>
        public bool Edited { get; set; }

        public object? Control(string key)
        {
            foreach (SliderRow row in _sliders)
                if (row.Name == key)
                    return row.Slider;

            return _boxes.TryGetValue(key, out object? box) ? box : null;
        }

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
            _reasons = FnsAvalonia.Hint(string.Empty);
            FnsReflect.Set(_reasons, "MaxWidth", 420.0);
            FnsAvalonia.Add(right, _reasons);
            FnsAvalonia.Add(Screen.Body, Scroll(FnsAvalonia.Row(left, right), 620));
            FnsAvalonia.Add(Screen.Body, FnsAvalonia.Row(
                FnsAvalonia.Button("Default (FNS Studio)", () => Run(Screen, () =>
                {
                    _app.LoadPreset(BuiltInPresets.Studio);
                    Load(_app.Current);
                    return "Loaded " + BuiltInPresets.Studio + ".";
                }))));
            FnsAvalonia.Add(Screen.Body, FnsAvalonia.Hint("Changes show at once on this client only and are kept when you close this screen. Name them under Presets to switch back to them later."));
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
                row.Write(v, row.Current);

            v.SunDisc = Checked(_boxes["SunDisc"]);
            v.SunFlares = Checked(_boxes["SunFlares"]);
            v.Shadows = Checked(_boxes["Shadows"]);
            v.Bloom = Checked(_boxes["Bloom"]);
            v.EyeAdaptation = Checked(_boxes["EyeAdaptation"]);
            v.FixedKeyDirection = Checked(_boxes["FixedKeyDirection"]);
            v.BlackBackdrop = Checked(_boxes["BlackBackdrop"]);
            // The slider template sets values again after it loads; that is not an edit.
            if (v.SameAs(_app.Current))
                return;

            _app.Preview(v);
            Edited = true;
        }

        private void Load(LightingValues v)
        {
            _loading = true;
            try
            {
                foreach (SliderRow row in _sliders)
                    row.Load(row.Read(v));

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

            UpdateEnabledStates();
        }

        private void Set(string key, bool value) => FnsReflect.Set(_boxes[key], "IsChecked", (bool?)value);

        private void Changed()
        {
            if (_loading)
                return;

            UpdateEnabledStates();
            Dirty = true;
            _changed();
        }

        /// <summary>Controls that do nothing right now are off, with the reason under the switches.</summary>
        private void UpdateEnabledStates()
        {
            bool keyAvailable = _app.KeyDirectionAvailable;
            bool eye = Checked(_boxes["EyeAdaptation"]);
            bool direction = keyAvailable && Checked(_boxes["FixedKeyDirection"]);
            Enable("Exposure (EV)", !eye);
            Enable("Key azimuth (°)", direction);
            Enable("Key elevation (°)", direction);
            Enable("FixedKeyDirection", keyAvailable);
            string reasons = eye ? "Exposure is off while eye adaptation sets it." : string.Empty;
            if (!direction)
                reasons += (reasons.Length > 0 ? Environment.NewLine : string.Empty) + (keyAvailable
                    ? "Key azimuth and elevation need a fixed key direction."
                    : "The key direction cannot be fixed in this game build.");

            if (_reasons != null)
                FnsAvalonia.SetText(_reasons, reasons);
        }

        private void Enable(string key, bool on)
        {
            if (Control(key) is { } control)
                FnsReflect.Set(control, "IsEnabled", on);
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
        private float _loaded;

        public SliderRow(string label, double min, double max, double step, string format,
            Func<LightingValues, float> read, Action<LightingValues, float> write, Action changed)
        {
            Name = label;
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

        public string Name { get; }

        public object Slider => _slider;

        public object Panel { get; }

        public Func<LightingValues, float> Read { get; }

        public Action<LightingValues, float> Write { get; }

        /// <summary>The value on show. One that was not moved stays exactly as loaded, also between two steps.</summary>
        public float Current => Math.Abs(Value - Snap(_loaded)) < _step / 2 ? _loaded : (float)Value;

        public void Load(float value)
        {
            _loaded = value;
            Value = value;
        }

        private double Snap(double raw) => Math.Round(raw / _step) * _step;

        private double Value
        {
            get
            {
                double raw = FnsReflect.Get(_slider, "Value") is double d ? d : 0;
                return Snap(raw);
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
