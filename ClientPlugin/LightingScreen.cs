using System;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Keen.VRage.UI.Screens;

namespace Farvane.StudioLighting;

internal sealed class LightingScreenModel : ScreenViewModel
{
    internal Plugin Plugin { get; }
    public LightingScreenModel(Plugin plugin)
    {
        Plugin = plugin;
        KeepsOtherScreensVisible = false;
        AllowsInputBelowUI = false;
        AllowsInputFromLowerScreens = false;
        InitializeInputContext();
    }
}

// Uses the same ScreenView/CreateScreen extension points as the SE2 plugin template.
internal sealed class LightingScreen : ScreenView
{
    // The game's slider theme shows the value itself, so a row is just a label and the slider.
    private sealed class SliderRow
    {
        public required Slider Slider { get; init; }
        public required Panel Row { get; init; }
    }

    private readonly TextBlock _header = new() { TextWrapping = TextWrapping.Wrap };
    private readonly TextBlock _status = new() { TextWrapping = TextWrapping.Wrap };
    private readonly TextBlock _feedback = new() { TextWrapping = TextWrapping.Wrap };
    private readonly TextBlock _active = new() { TextWrapping = TextWrapping.Wrap };
    private readonly CheckBox _enabled = new() { Content = "Enable studio lighting (any world)" };
    private readonly ComboBox _presetPicker = new() { Width = 260 };
    private readonly TextBox _presetName = new() { Width = 260, Watermark = "Preset name", MaxLength = Settings.MaxPresetNameLength };
    private readonly StackPanel _savedPresets = new() { Spacing = 6 };

    private readonly SliderRow _key, _ambient, _indirect, _skybox, _exposure, _azimuth, _elevation, _fill, _rim;
    private readonly ComboBox _compareA = new() { Width = 200 };
    private readonly ComboBox _compareB = new() { Width = 200 };
    private readonly TextBlock _world = new() { TextWrapping = TextWrapping.Wrap };
    private readonly ComboBox _frames = new() { Width = 120, ItemsSource = new[] { 12, 24, 36, 72 }, SelectedIndex = 1 };
    private readonly CheckBox _sunDisc = new() { Content = "Sun disc" };
    private readonly CheckBox _flares = new() { Content = "Sun flares" };
    private readonly CheckBox _shadows = new() { Content = "Directional shadows" };
    private readonly CheckBox _bloom = new() { Content = "Bloom" };
    private readonly CheckBox _eyeAdaptation = new() { Content = "Eye adaptation (auto exposure)" };
    private readonly CheckBox _fixedKey = new() { Content = "Fixed key-light direction (otherwise the world's sun)" };
    private readonly CheckBox _backdrop = new() { Content = "Black backdrop (hides the skybox and its fill light; raise Ambient fill to compensate)" };

    private readonly DispatcherTimer _statusTimer = new() { Interval = TimeSpan.FromSeconds(1) };
    private readonly DispatcherTimer _previewTimer = new() { Interval = TimeSpan.FromMilliseconds(150) };
    private bool _loading;
    private bool _dirty;

    public LightingScreen()
    {
        _key = Slider("Key light", 0, LightingValues.KeyMax, 1);
        _ambient = Slider("Ambient fill", 0, 1, 0.01);
        _indirect = Slider("Indirect fill", 0, LightingValues.IndirectMax, 0.05);
        _skybox = Slider("Skybox brightness", 0, LightingValues.SkyboxMax, 0.05);
        _exposure = Slider("Exposure (EV)", LightingValues.ExposureMin, LightingValues.ExposureMax, 0.1);
        _azimuth = Slider("Key azimuth", 0, 359, 1);
        _elevation = Slider("Key elevation", -90, 90, 1);
        _fill = Slider("Fill light (camera)", 0, LightingValues.ExtraLightMax, 0.1);
        _rim = Slider("Rim light (behind grid)", 0, LightingValues.ExtraLightMax, 0.1);

        var setPair = new Button { Content = "Set A/B" };
        setPair.Click += (_, _) => Run(() =>
        {
            Plugin()!.SetCompare(_compareA.SelectedItem as string, _compareB.SelectedItem as string);
            return "A/B pair: " + _compareA.SelectedItem + " / " + _compareB.SelectedItem + ". Toggle here or from the Build Tools radial.";
        });
        var toggle = new Button { Content = "Toggle A/B" };
        toggle.Click += (_, _) => Run(() =>
        {
            var now = Plugin()!.ToggleCompare();
            Show(Plugin()!.Current);
            return "Now showing " + now + ".";
        });
        var useHere = new Button { Content = "Load the preset in use in this world" };
        useHere.Click += (_, _) => Run(() =>
        {
            var preset = Plugin()!.ActivePreset ?? throw new InvalidOperationException("Load or save a preset first (custom values have no name).");
            var text = Plugin()!.SetWorldPreset(preset);
            RefreshWorld();
            return text;
        });
        var forget = new Button { Content = "Forget" };
        forget.Click += (_, _) => Run(() =>
        {
            var text = Plugin()!.SetWorldPreset(null);
            RefreshWorld();
            return text;
        });
        var capture = new Button { Content = "Capture turntable" };
        capture.Click += (_, _) =>
        {
            if (Plugin() is not { } plugin) return;
            var frames = _frames.SelectedItem is int n ? n : 24;
            // Close first: the window would hide the view, and the capture reports through the log and a status line.
            Run(() => plugin.StartTurntable(frames, message => Log(message)));
            Dispose();
        };

        _enabled.IsCheckedChanged += (_, _) =>
        {
            if (_loading || DataContext is not LightingScreenModel model) return;
            Run(() =>
            {
                model.Plugin.Apply(_enabled.IsChecked == true);
                return _enabled.IsChecked == true ? "Studio lighting on." : "Studio lighting off; world lighting restored.";
            });
        };
        foreach (var box in new[] { _sunDisc, _flares, _shadows, _bloom, _eyeAdaptation, _fixedKey, _backdrop })
            box.IsCheckedChanged += (_, _) => Changed();

        var load = new Button { Content = "Load" };
        load.Click += (_, _) => Run(() => LoadPreset(_presetPicker.SelectedItem as string));
        var reset = new Button { Content = "Default" };
        reset.Click += (_, _) => Run(() => LoadPreset(BuiltInPresets.Studio));
        var save = new Button { Content = "Save as preset" };
        save.Click += (_, _) => Run(() =>
        {
            Flush();
            var name = Settings.NormalizeName(_presetName.Text);
            Plugin()!.SavePreset(name);
            RebuildPresets();
            return "Saved preset " + name + ".";
        });
        var close = new Button { Content = "Close" };
        close.Click += (_, _) => Dispose();

        var panel = new StackPanel { Margin = new Thickness(30), Spacing = 14 };
        panel.Children.Add(new TextBlock { Text = "[FNS] GRIDWORX - Studio Lighting", FontSize = 25, TextWrapping = TextWrapping.Wrap });
        panel.Children.Add(_header);
        panel.Children.Add(_status);
        panel.Children.Add(_enabled);
        panel.Children.Add(Row(new TextBlock { Text = "Preset", Width = 170, VerticalAlignment = VerticalAlignment.Center }, _presetPicker, load, reset));
        panel.Children.Add(_active);
        panel.Children.Add(Heading("Light"));
        foreach (var row in new[] { _key, _ambient, _indirect, _skybox, _exposure }) panel.Children.Add(row.Row);
        panel.Children.Add(Row(_sunDisc, _flares, _shadows));
        panel.Children.Add(Row(_bloom, _eyeAdaptation));
        panel.Children.Add(Heading("Key direction"));
        panel.Children.Add(_fixedKey);
        panel.Children.Add(_azimuth.Row);
        panel.Children.Add(_elevation.Row);
        panel.Children.Add(Heading("Backdrop"));
        panel.Children.Add(_backdrop);
        panel.Children.Add(Heading("Fill and rim lights"));
        panel.Children.Add(_fill.Row);
        panel.Children.Add(_rim.Row);
        panel.Children.Add(Note("Two extra point lights, local to this client: the fill sits above the camera and follows it; the rim sits behind the grid you look at, on the far side from you. Saved with presets; 0 turns a light off."));
        panel.Children.Add(Heading("A/B compare"));
        panel.Children.Add(Row(new TextBlock { Text = "A", VerticalAlignment = VerticalAlignment.Center }, _compareA,
            new TextBlock { Text = "B", VerticalAlignment = VerticalAlignment.Center }, _compareB, setPair, toggle));
        panel.Children.Add(Heading("This world"));
        panel.Children.Add(_world);
        panel.Children.Add(Row(useHere, forget));
        panel.Children.Add(Note("A world remembered here loads its preset (and turns studio lighting on) each time it loads. Worlds are told apart by their persistent id, so two saves with the same name stay separate."));
        panel.Children.Add(Heading("Turntable"));
        panel.Children.Add(Row(new TextBlock { Text = "Frames", VerticalAlignment = VerticalAlignment.Center }, _frames, capture));
        panel.Children.Add(Note("Look at a grid, then capture: the camera orbits it from your current distance and height and saves one screenshot per frame without the HUD to Pictures\\FNS Turntable. The window closes while it runs; keep the game focused."));
        panel.Children.Add(Heading("Saved presets"));
        panel.Children.Add(Row(_presetName, save));
        panel.Children.Add(_savedPresets);
        panel.Children.Add(new TextBlock
        {
            Text = "Changes show at once on this client only; nothing in the world or save changes. " +
                   "Planets can blend their own lighting over these values near the surface. Default restores the FNS Studio values.",
            TextWrapping = TextWrapping.Wrap
        });
        panel.Children.Add(Row(close));
        panel.Children.Add(_feedback);

        var border = new Border
        {
            Width = 780,
            MaxHeight = 900,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            Background = new SolidColorBrush(Color.FromRgb(23, 31, 39)),
            BorderBrush = new SolidColorBrush(Color.FromRgb(66, 82, 96)),
            BorderThickness = new Thickness(1),
            Child = new ScrollViewer { Content = panel }
        };
        var overlay = new Grid { Background = new SolidColorBrush(Color.FromArgb(160, 0, 0, 0)) };
        overlay.Children.Add(border);
        HorizontalAlignment = HorizontalAlignment.Stretch;
        VerticalAlignment = VerticalAlignment.Stretch;
        Background = Brushes.Transparent;
        Content = overlay;
        _statusTimer.Tick += (_, _) => RefreshStatus();
        _previewTimer.Tick += (_, _) => Flush();
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        if (Plugin() is { } plugin)
        {
            _header.Text = "v" + LightingController.Version + " • SE2 " + (plugin.RunningBuild ?? "unknown") +
                (plugin.RunningBuild == LightingController.ValidatedBuild ? "" : " (validated on " + LightingController.ValidatedBuild + ")") +
                " • local-client rendering";
            _loading = true;
            _enabled.IsChecked = plugin.Enabled;
            _loading = false;
            Show(plugin.Current);
            _dirty = false;
            _previewTimer.Stop();
            RebuildPresets();
            RefreshWorld();
            if (plugin.LoadWarnings.Count > 0) _feedback.Text = string.Join(Environment.NewLine, plugin.LoadWarnings);
        }
        RefreshStatus();
        _statusTimer.Start();
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        _statusTimer.Stop();
        // Keep the last slider values for the next session.
        try
        {
            Flush();
            Plugin()?.SaveCurrent();
        }
        catch (Exception)
        {
            // The values stay live for this session; a later save retries.
        }
        _previewTimer.Stop();
        base.OnDetachedFromVisualTree(e);
    }

    private Plugin? Plugin() => (DataContext as LightingScreenModel)?.Plugin;

    private SliderRow Slider(string label, double min, double max, double step)
    {
        var slider = new Slider
        {
            Minimum = min, Maximum = max, SmallChange = step, LargeChange = step * 10,
            TickFrequency = step, IsSnapToTickEnabled = true, Width = 340, VerticalAlignment = VerticalAlignment.Center
        };
        var row = Row(new TextBlock { Text = label, Width = 170, VerticalAlignment = VerticalAlignment.Center }, slider);
        slider.PropertyChanged += (_, args) =>
        {
            if (args.Property == RangeBase.ValueProperty) Changed();
        };
        return new SliderRow { Slider = slider, Row = row };
    }

    private void Show(LightingValues v)
    {
        _loading = true;
        try
        {
            _key.Slider.Value = v.KeyIntensity;
            _ambient.Slider.Value = v.Ambient;
            _indirect.Slider.Value = v.IndirectFill;
            _skybox.Slider.Value = v.SkyboxBrightness;
            _exposure.Slider.Value = v.Exposure;
            _azimuth.Slider.Value = v.KeyAzimuth;
            _elevation.Slider.Value = v.KeyElevation;
            _sunDisc.IsChecked = v.SunDisc;
            _flares.IsChecked = v.SunFlares;
            _shadows.IsChecked = v.Shadows;
            _bloom.IsChecked = v.Bloom;
            _eyeAdaptation.IsChecked = v.EyeAdaptation;
            _fixedKey.IsChecked = v.FixedKeyDirection;
            _backdrop.IsChecked = v.BlackBackdrop;
            _fill.Slider.Value = v.FillLight;
            _rim.Slider.Value = v.RimLight;
        }
        finally
        {
            _loading = false;
        }
        UpdateEnabledStates();
        _active.Text = "In use: " + (Plugin()?.ActivePreset ?? "custom values");
    }

    private LightingValues Read() => new LightingValues
    {
        KeyIntensity = (float)_key.Slider.Value,
        Ambient = (float)_ambient.Slider.Value,
        IndirectFill = (float)_indirect.Slider.Value,
        SkyboxBrightness = (float)_skybox.Slider.Value,
        Exposure = (float)_exposure.Slider.Value,
        KeyAzimuth = (float)_azimuth.Slider.Value,
        KeyElevation = (float)_elevation.Slider.Value,
        SunDisc = _sunDisc.IsChecked == true,
        SunFlares = _flares.IsChecked == true,
        Shadows = _shadows.IsChecked == true,
        Bloom = _bloom.IsChecked == true,
        EyeAdaptation = _eyeAdaptation.IsChecked == true,
        FixedKeyDirection = _fixedKey.IsChecked == true,
        BlackBackdrop = _backdrop.IsChecked == true,
        FillLight = (float)_fill.Slider.Value,
        RimLight = (float)_rim.Slider.Value,
    }.Clamped();

    private void Changed()
    {
        if (_loading || Plugin() is null) return;
        UpdateEnabledStates();
        _dirty = true;
        // Not restarted on every tick of a drag: about one renderer update per 150 ms while dragging.
        if (!_previewTimer.IsEnabled) _previewTimer.Start();
    }

    /// <summary>Sends pending slider changes to the renderer now.</summary>
    private void Flush()
    {
        _previewTimer.Stop();
        if (!_dirty || Plugin() is not { } plugin) return;
        _dirty = false;
        var values = Read();
        // The slider template re-sets values after it loads; that is not an edit.
        if (values.SameAs(plugin.Current)) return;
        try
        {
            plugin.Preview(values);
            _active.Text = "In use: custom values (Save as preset to keep them under a name)";
        }
        catch (Exception error)
        {
            _feedback.Text = error is InvalidOperationException ? error.Message : "Could not apply: " + error.GetType().Name;
        }
        RefreshStatus();
    }

    private void UpdateEnabledStates()
    {
        // LuminanceExposure only takes effect while eye adaptation is off.
        _exposure.Slider.IsEnabled = _eyeAdaptation.IsChecked != true;
        var keyAvailable = Plugin()?.KeyDirectionAvailable ?? false;
        _fixedKey.IsEnabled = keyAvailable;
        _azimuth.Slider.IsEnabled = _elevation.Slider.IsEnabled = keyAvailable && _fixedKey.IsChecked == true;
    }

    private string LoadPreset(string? name)
    {
        if (string.IsNullOrWhiteSpace(name)) throw new InvalidOperationException("Pick a preset first.");
        _dirty = false;
        _previewTimer.Stop();
        var values = Plugin()!.LoadPreset(name);
        Show(values);
        return "Loaded " + name + (Plugin()!.Enabled ? "." : ". Turn studio lighting on to see it.");
    }

    private void RebuildPresets()
    {
        if (Plugin() is not { } plugin) return;
        var names = plugin.Presets.ToList();
        var selected = _presetPicker.SelectedItem as string ?? plugin.ActivePreset ?? BuiltInPresets.Studio;
        _presetPicker.ItemsSource = names.Select(p => p.Name).ToList();
        _presetPicker.SelectedItem = names.Select(p => p.Name).FirstOrDefault(n => string.Equals(n, selected, StringComparison.OrdinalIgnoreCase))
            ?? BuiltInPresets.Studio;
        var all = names.Select(p => p.Name).ToList();
        string? Pick(string? want) => all.FirstOrDefault(n => string.Equals(n, want, StringComparison.OrdinalIgnoreCase));
        _compareA.ItemsSource = all;
        _compareB.ItemsSource = all;
        _compareA.SelectedItem = Pick(plugin.CompareA) ?? Pick(BuiltInPresets.Studio);
        _compareB.SelectedItem = Pick(plugin.CompareB) ?? all.FirstOrDefault(n => !string.Equals(n, _compareA.SelectedItem as string, StringComparison.OrdinalIgnoreCase));

        _savedPresets.Children.Clear();
        foreach (var (name, builtIn) in names.Where(p => !p.BuiltIn))
        {
            var load = new Button { Content = "Load" };
            load.Click += (_, _) => Run(() => LoadPreset(name));
            var rename = new Button { Content = "Rename to name above" };
            rename.Click += (_, _) => Run(() =>
            {
                var target = Settings.NormalizeName(_presetName.Text);
                plugin.RenamePreset(name, target);
                RebuildPresets();
                return "Renamed " + name + " to " + target + ".";
            });
            var delete = new Button { Content = "Delete" };
            delete.Click += (_, _) => Run(() => { plugin.DeletePreset(name); RebuildPresets(); return "Deleted " + name + "."; });
            _savedPresets.Children.Add(Row(new TextBlock
            {
                Text = name, Width = 240, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis
            }, load, rename, delete));
        }
        if (_savedPresets.Children.Count == 0)
            _savedPresets.Children.Add(new TextBlock { Text = "No saved presets yet. Built in: " + string.Join(", ", BuiltInPresets.All.Select(p => p.Name)) + "." });
    }

    private void Run(Func<string> action)
    {
        try
        {
            _feedback.Text = action();
        }
        catch (Exception error) when (error is InvalidOperationException or ArgumentException)
        {
            _feedback.Text = error.Message;
        }
        catch (Exception error)
        {
            _feedback.Text = "Could not save settings (" + error.GetType().Name + "). Check available disk space and permissions.";
        }
        if (Plugin() is { } plugin)
        {
            _loading = true;
            _enabled.IsChecked = plugin.Enabled;
            _loading = false;
        }
        RefreshStatus();
    }

    private void RefreshStatus()
    {
        if (Plugin() is { } plugin) _status.Text = "Status: " + plugin.Status;
    }

    private void RefreshWorld()
    {
        if (Plugin() is not { } plugin) return;
        try
        {
            _world.Text = plugin.World() is { } w
                ? "\"" + w.Name + "\": " + (w.Preset is null ? "no preset chosen" : "loads " + w.Preset)
                : "No world loaded.";
        }
        catch (Exception error)
        {
            _world.Text = "World unavailable (" + error.GetType().Name + ")";
        }
    }

    private static void Log(string message) => Keen.VRage.Library.Diagnostics.Log.Default.WriteLine("[FNS Studio Lighting] " + message);

    private static TextBlock Note(string text) => new() { Text = text, TextWrapping = TextWrapping.Wrap, Opacity = 0.85 };

    private static TextBlock Heading(string text) => new() { Text = text, FontSize = 19, Margin = new Thickness(0, 8, 0, 0) };

    private static StackPanel Row(params Control[] children)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 12 };
        foreach (var child in children) row.Children.Add(child);
        return row;
    }
}
