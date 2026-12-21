// FNS Studio Lighting (vanilla mod): the standard FNS screens (kit FnsScreen; docs/UI_STANDARDS.md section 3). The
// plugin's one long settings screen becomes four: Adjust (every value, live, saved on close), Presets (save, load, rename,
// delete), Compare (the A/B pair) and Settings (hotkey, debug, file). The first three sit at the left edge without the
// usual dimming, because the player must see the true light while changing it.
#nullable enable
using System;
using System.Collections.Generic;
using Fns.ModUi;

namespace Farvane.StudioLighting.Mod;

/// <summary>Opens the mod's screens and applies slider changes at most every 150 ms.</summary>
internal sealed class LightingScreens
{
    private const double DockedWidth = 600;
    private static readonly TimeSpan PreviewDelay = TimeSpan.FromMilliseconds(150);

    private readonly FnsUi _ui;
    private readonly StudioApp _app;
    private AdjustView? _adjust;
    private FnsWindowForm? _form;
    private DateTime _flushAt;
    private DateTime _statusAt;

    public LightingScreens(FnsUi ui, StudioApp app)
    {
        _ui = ui;
        _app = app;
    }

    /// <summary>Per frame: key capture, pending slider changes, and the status line once a second.</summary>
    public void Tick()
    {
        _form?.Tick();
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

    public void OpenAdjust()
    {
        FnsScreen.Open(_ui, "Adjust", screen =>
        {
            FnsWindowForm.Dock(screen);
            var view = new AdjustView(screen, Form(screen), _app, () => _flushAt = DateTime.UtcNow + PreviewDelay);
            _adjust = view;
            view.Build();
        });
    }

    /// <summary>"Compare": choose any two presets as A and B (saved at once), and switch between them.</summary>
    public void OpenCompare()
    {
        FnsScreen.Open(_ui, "Compare", screen =>
        {
            FnsWindowForm.Dock(screen);
            FnsWindowForm form = Form(screen);
            List<string> names = _app.Settings.PresetNames();
            string first = Find(names, _app.CompareA) ?? BuiltInPresets.Studio;
            string second = Find(names, _app.CompareB) ?? Other(names, first);
            object a = List(names, first);
            object b = List(names, second);
            object showA = form.Button("Show A", () => Show(a, b, true), 130);
            object showB = form.Button("Show B", () => Show(a, b, false), 130);
            object note = FnsWindowForm.Note(string.Empty, DockedWidth);

            form.OnUpdate(() =>
            {
                string? left = Selected(a), right = Selected(b);
                bool same = string.Equals(left, right, StringComparison.OrdinalIgnoreCase);
                bool onA = IsShowing(left), onB = IsShowing(right);
                FnsAvalonia.SetEnabled(showA, !same && !onA);
                FnsAvalonia.SetEnabled(showB, !same && !onB);
                FnsAvalonia.SetText(note, same ? "Choose two different presets."
                    : onA ? "Showing A: " + left
                    : onB ? "Showing B: " + right
                    : "Press Show A or Show B to switch the light. The menu has the same switch under Compare.");
            });
            foreach (object list in new[] { a, b })
                FnsReflect.On(list, "SelectionChanged", (_, _) => form.Run(() =>
                {
                    if (!string.Equals(Selected(a), Selected(b), StringComparison.OrdinalIgnoreCase))
                        _app.SetCompare(Selected(a), Selected(b));

                    return string.Empty;
                }));

            FnsAvalonia.Add(screen.Body, FnsAvalonia.Row(FnsWindowForm.Text("A", 20), a, showA));
            FnsAvalonia.Add(screen.Body, FnsAvalonia.Row(FnsWindowForm.Text("B", 20), b, showB));
            FnsAvalonia.Add(screen.Body, note);
            form.Update();
        });
    }

    private bool IsShowing(string? preset) =>
        preset != null && _app.Enabled && string.Equals(_app.ActivePreset, preset, StringComparison.OrdinalIgnoreCase);

    private string Show(object a, object b, bool first)
    {
        _app.SetCompare(Selected(a), Selected(b));
        _app.ShowCompare(first);
        return string.Empty;
    }

    public void OpenPresets()
    {
        FnsScreen.Open(_ui, "Presets", screen =>
        {
            FnsWindowForm.Dock(screen);
            FnsWindowForm form = Form(screen);
            object active = FnsWindowForm.Text(string.Empty, DockedWidth);
            object name = FnsWindowForm.Input("New name", LightingSettings.MaxPresetNameLength, 280);
            object list = FnsAvalonia.Stack();
            var needName = new List<object>();
            string Typed() => LightingSettings.NormalizeName(FnsAvalonia.TextOf(name));
            void NameChanged()
            {
                foreach (object button in needName)
                    FnsAvalonia.SetEnabled(button, Typed().Length > 0);
            }

            object save = form.Button("Save current light", () =>
            {
                string preset = Typed();
                if (_app.Settings.Presets.ContainsKey(preset) && !form.Confirmed("save " + preset))
                    return "\"" + preset + "\" already exists. Press Save again to replace it.";

                _app.SavePreset(preset);
                FnsAvalonia.SetText(name, string.Empty);
                return "Saved \"" + preset + "\".";
            });

            void Rebuild()
            {
                FnsAvalonia.SetText(active, "In use: " + (_app.ActivePreset ?? "your own values, not saved as a preset") + (_app.Enabled ? string.Empty : " (studio lighting is off)"));
                FnsAvalonia.Clear(list);
                needName.Clear();
                needName.Add(save);
                foreach (string each in _app.Settings.PresetNames())
                {
                    string preset = each;
                    bool builtIn = BuiltInPresets.IsBuiltIn(preset);
                    object load = form.Button("Load", () => _app.LoadMessage(preset), 80);
                    FnsAvalonia.SetEnabled(load, !IsShowing(preset));
                    object row = FnsAvalonia.Row(FnsWindowForm.Text(preset + (builtIn ? " (built in)" : string.Empty), 260), load);
                    if (!builtIn)
                    {
                        object rename = form.Button("Rename", () =>
                        {
                            string to = Typed();
                            _app.RenamePreset(preset, to);
                            FnsAvalonia.SetText(name, string.Empty);
                            return "\"" + preset + "\" is now \"" + to + "\".";
                        }, 80);
                        needName.Add(rename);
                        FnsAvalonia.Add(row, rename);
                        FnsAvalonia.Add(row, form.Button("Delete", () =>
                        {
                            if (!form.Confirmed("delete " + preset))
                                return "Press Delete again to delete \"" + preset + "\".";

                            _app.DeletePreset(preset);
                            return "Deleted \"" + preset + "\".";
                        }, 80));
                    }

                    FnsAvalonia.Add(list, row);
                }

                NameChanged();
            }

            form.OnUpdate(Rebuild);
            FnsAvalonia.OnTextChanged(name, NameChanged);
            FnsAvalonia.Add(screen.Body, active);
            FnsAvalonia.Add(screen.Body, FnsWindowForm.Scroll(list, 460));
            FnsAvalonia.Add(screen.Body, FnsAvalonia.Heading("Save or rename"));
            FnsAvalonia.Add(screen.Body, FnsAvalonia.Row(name, save));
            FnsAvalonia.Add(screen.Body, FnsWindowForm.Note("Type a name first. Save keeps the light you see now; Rename gives the name to a saved preset above.", DockedWidth));
            Rebuild();
        });
    }

    public void OpenSettings()
    {
        FnsScreen.Open(_ui, "Settings", screen =>
        {
            FnsWindowForm form = Form(screen);
            object status = FnsWindowForm.Text(string.Empty, 760);
            form.OnUpdate(() => FnsAvalonia.SetText(status, "Studio lighting: " + _app.PlainStatus + (_app.LightsProblem == null ? string.Empty : Environment.NewLine + _app.LightsProblem)));
            FnsAvalonia.Add(screen.Body, status);
            FnsAvalonia.Add(screen.Body, form.KeyRow("Menu hotkey", () => _app.Settings.Hotkey, _app.SetHotkey, LightingSettings.DefaultHotkey));
            FnsAvalonia.Add(screen.Body, FnsAvalonia.Heading("Troubleshooting"));
            FnsAvalonia.Add(screen.Body, FnsWindowForm.CheckBox("Write detailed steps to the game log", _app.Settings.DebugLogging, on => form.Run(() => _app.SetDebug(on))));
            FnsAvalonia.Add(screen.Body, FnsWindowForm.Note("Settings file: " + _app.SettingsFile, 760));
            FnsAvalonia.Add(screen.Body, FnsWindowForm.Note("Mod v" + StudioApp.Version + " on SE2 " + (_app.RunningBuild ?? "unknown") +
                (_app.RunningBuild == LightingController.ValidatedBuild ? string.Empty : " (checked on " + LightingController.ValidatedBuild + ")"), 760));
            form.Update();
            if (_app.LoadWarnings.Count > 0)
                screen.Feedback(string.Join(Environment.NewLine, _app.LoadWarnings), FnsTokens.Caution);
        });
    }

    // ---- Shared helpers ----

    private FnsWindowForm Form(FnsScreen screen) => _form = new FnsWindowForm(_ui, screen, error =>
    {
        if (!(error is InvalidOperationException || error is ArgumentException))
            StudioLog.Info("Screen action failed: " + error);

        return StudioLog.Describe(error);
    });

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

    /// <summary>A drop-down list of names.</summary>
    internal static object List(List<string> names, string selected)
    {
        object list = FnsAvalonia.Control("Controls.ComboBox");
        FnsReflect.Set(list, "FontSize", FnsTokens.BodySize);
        FnsReflect.Set(list, "Width", 300.0);
        FnsReflect.Set(list, "ItemsSource", names);
        FnsReflect.Set(list, "SelectedItem", selected);
        FnsAvalonia.Align(list, null, "Center");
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
        private readonly FnsWindowForm _form;
        private readonly Action _changed;
        private readonly List<SliderRow> _sliders = new List<SliderRow>();
        private readonly Dictionary<string, object> _boxes = new Dictionary<string, object>(StringComparer.Ordinal);
        private object? _status;
        private object? _enabled;
        private object? _reasons;
        private bool _loading;

        public AdjustView(FnsScreen screen, FnsWindowForm form, StudioApp app, Action changed)
        {
            Screen = screen;
            _form = form;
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
            _status = FnsWindowForm.Note(string.Empty, DockedWidth);
            _enabled = FnsWindowForm.CheckBox("Studio lighting on", _app.Enabled, on =>
            {
                if (_loading)
                    return;

                _form.Run(() =>
                {
                    _app.Apply(on);
                    RefreshStatus();
                    return string.Empty;
                });
            });

            object values = FnsAvalonia.Stack();
            Add(values, "Key light", 0, LightingValues.KeyMax, 1, v => v.KeyIntensity, (v, x) => v.KeyIntensity = x);
            Add(values, "Ambient fill", 0, 1, 0.01, v => v.Ambient, (v, x) => v.Ambient = x);
            Add(values, "Indirect fill", 0, LightingValues.IndirectMax, 0.05, v => v.IndirectFill, (v, x) => v.IndirectFill = x);
            Add(values, "Skybox brightness", 0, LightingValues.SkyboxMax, 0.05, v => v.SkyboxBrightness, (v, x) => v.SkyboxBrightness = x);
            Add(values, "Exposure (EV)", LightingValues.ExposureMin, LightingValues.ExposureMax, 0.1, v => v.Exposure, (v, x) => v.Exposure = x);
            Add(values, "Key azimuth (°)", 0, 359, 1, v => v.KeyAzimuth, (v, x) => v.KeyAzimuth = x);
            Add(values, "Key elevation (°)", -90, 90, 1, v => v.KeyElevation, (v, x) => v.KeyElevation = x);
            Add(values, "Fill light (camera)", 0, LightingValues.ExtraLightMax, 0.1, v => v.FillLight, (v, x) => v.FillLight = x);
            Add(values, "Rim light (behind grid)", 0, LightingValues.ExtraLightMax, 0.1, v => v.RimLight, (v, x) => v.RimLight = x);

            LightingValues current = _app.Current;
            object left = FnsAvalonia.Stack();
            object right = FnsAvalonia.Stack();
            FnsReflect.Set(left, "Width", 300.0);
            AddBox(left, "SunDisc", "Sun disc", current.SunDisc);
            AddBox(left, "SunFlares", "Sun flares", current.SunFlares);
            AddBox(left, "Shadows", "Shadows", current.Shadows);
            AddBox(left, "Bloom", "Bloom", current.Bloom);
            AddBox(right, "EyeAdaptation", "Eye adaptation", current.EyeAdaptation);
            AddBox(right, "FixedKeyDirection", "Fixed key direction", current.FixedKeyDirection);
            AddBox(right, "BlackBackdrop", "Black backdrop", current.BlackBackdrop);
            FnsAvalonia.Add(values, FnsAvalonia.Row(left, right));
            _reasons = FnsWindowForm.Note(string.Empty, DockedWidth);
            FnsAvalonia.Add(values, _reasons);

            FnsAvalonia.Add(Screen.Body, _enabled);
            FnsAvalonia.Add(Screen.Body, _status);
            FnsAvalonia.Add(Screen.Body, FnsWindowForm.Scroll(values, 720));
            FnsAvalonia.Add(Screen.Body, FnsAvalonia.Row(_form.Button("Back to FNS Studio", () =>
            {
                _app.LoadPreset(BuiltInPresets.Studio);
                Load(_app.Current);
                RefreshStatus();
                return string.Empty;
            })));
            Load(current);
            RefreshStatus();
        }

        public void RefreshStatus()
        {
            if (_status != null)
                FnsAvalonia.SetText(_status, !_app.Enabled
                    ? "Off: turn it on to see your changes."
                    : _app.Problem ?? (_app.ActivePreset == null
                        ? "Your own values, kept when you close. Name them under Presets."
                        : "Preset: " + _app.ActivePreset));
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
            RefreshStatus();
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

        /// <summary>Controls that do nothing right now are off and faded, with the reason under the switches.</summary>
        private void UpdateEnabledStates()
        {
            bool keyAvailable = _app.KeyDirectionAvailable;
            bool eye = Checked(_boxes["EyeAdaptation"]);
            bool direction = keyAvailable && Checked(_boxes["FixedKeyDirection"]);
            foreach (SliderRow row in _sliders)
            {
                if (row.Name.StartsWith("Exposure", StringComparison.Ordinal))
                    row.SetEnabled(!eye);
                else if (row.Name.StartsWith("Key azimuth", StringComparison.Ordinal) || row.Name.StartsWith("Key elevation", StringComparison.Ordinal))
                    row.SetEnabled(direction);
            }

            FnsAvalonia.SetEnabled(_boxes["FixedKeyDirection"], keyAvailable);
            var reasons = new List<string>();
            if (eye)
                reasons.Add("Eye adaptation sets the exposure.");

            if (!direction)
                reasons.Add(keyAvailable ? "Azimuth and elevation need Fixed key direction." : "The key direction cannot be fixed in this game build.");

            if (Checked(_boxes["BlackBackdrop"]))
                reasons.Add("Black backdrop also takes the sky's light away: raise Ambient fill.");

            if (_reasons != null)
                FnsWindowForm.SetNote(_reasons, string.Join(Environment.NewLine, reasons));
        }

        private void Add(object panel, string label, double min, double max, double step, Func<LightingValues, float> read, Action<LightingValues, float> write)
        {
            var row = new SliderRow(label, min, max, step, read, write, Changed);
            _sliders.Add(row);
            FnsAvalonia.Add(panel, row.Panel);
        }

        private void AddBox(object panel, string key, string label, bool value)
        {
            object box = FnsWindowForm.CheckBox(label, value, _ => Changed());
            _boxes[key] = box;
            FnsAvalonia.Add(panel, box);
        }
    }

    /// <summary>Label and slider (the game's slider shows its own value).</summary>
    private sealed class SliderRow
    {
        private readonly object _slider;
        private readonly double _step;
        private float _loaded;

        public SliderRow(string label, double min, double max, double step, Func<LightingValues, float> read, Action<LightingValues, float> write, Action changed)
        {
            Name = label;
            Read = read;
            Write = write;
            _step = step;
            _slider = FnsAvalonia.Control("Controls.Slider");
            FnsReflect.Set(_slider, "Minimum", min);
            FnsReflect.Set(_slider, "Maximum", max);
            FnsReflect.Set(_slider, "SmallChange", step);
            FnsReflect.Set(_slider, "LargeChange", step * 10);
            FnsReflect.Set(_slider, "TickFrequency", step);
            FnsReflect.Set(_slider, "IsSnapToTickEnabled", true);
            FnsReflect.Set(_slider, "Width", 360.0);
            FnsAvalonia.Align(_slider, null, "Center");
            FnsReflect.On(_slider, "ValueChanged", (_, _) => changed());
            Panel = FnsAvalonia.Row(FnsWindowForm.Text(label, 220), _slider);
        }

        public string Name { get; }

        public object Slider => _slider;

        public object Panel { get; }

        public Func<LightingValues, float> Read { get; }

        public Action<LightingValues, float> Write { get; }

        /// <summary>The value on show. One that was not moved stays exactly as loaded, also between two steps.</summary>
        public float Current => Math.Abs(Value - Snap(_loaded)) < _step / 2 ? _loaded : (float)Value;

        private double Value => Snap(FnsReflect.Get(_slider, "Value") is double d ? d : 0);

        public void Load(float value)
        {
            _loaded = value;
            FnsReflect.Set(_slider, "Value", (double)value);
        }

        /// <summary>The game's theme makes a disabled slider brighter than a working one, so the whole row fades.</summary>
        public void SetEnabled(bool enabled)
        {
            FnsAvalonia.SetEnabled(_slider, enabled);
            FnsReflect.Set(Panel, "Opacity", enabled ? 1.0 : 0.35);
        }

        private double Snap(double raw) => Math.Round(raw / _step) * _step;
    }
}
