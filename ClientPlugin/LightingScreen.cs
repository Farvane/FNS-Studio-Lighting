using System;
using System.Globalization;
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
    private sealed class SliderRow
    {
        public required Slider Slider { get; init; }
        public required TextBlock Value { get; init; }
        public required Func<double, string> Format { get; init; }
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

    private readonly SliderRow _key, _ambient, _indirect, _skybox, _exposure, _azimuth, _elevation;
    private readonly CheckBox _sunDisc = new() { Content = "Sun disc" };
    private readonly CheckBox _flares = new() { Content = "Sun flares" };
    private readonly CheckBox _shadows = new() { Content = "Directional shadows" };
    private readonly CheckBox _bloom = new() { Content = "Bloom" };
    private readonly CheckBox _eyeAdaptation = new() { Content = "Eye adaptation (auto exposure)" };
    private readonly CheckBox _fixedKey = new() { Content = "Fixed key-light direction (otherwise the world's sun)" };
    private readonly CheckBox _backdrop = new() { Content = "Plain backdrop instead of the skybox" };
    private readonly TextBox _backdropColor = new() { Width = 130, Watermark = "#RRGGBB", MaxLength = 7 };

    private readonly DispatcherTimer _statusTimer = new() { Interval = TimeSpan.FromSeconds(1) };
    private readonly DispatcherTimer _previewTimer = new() { Interval = TimeSpan.FromMilliseconds(150) };
    private bool _loading;
    private bool _dirty;

    public LightingScreen()
    {
        _key = Slider("Key light", 0, LightingValues.KeyMax, 1, v => v.ToString("0", CultureInfo.InvariantCulture));
        _ambient = Slider("Ambient fill", 0, 1, 0.01, v => v.ToString("0.00", CultureInfo.InvariantCulture));
        _indirect = Slider("Indirect fill", 0, LightingValues.IndirectMax, 0.05, v => v.ToString("0.00", CultureInfo.InvariantCulture));
        _skybox = Slider("Skybox brightness", 0, LightingValues.SkyboxMax, 0.05, v => v.ToString("0.00", CultureInfo.InvariantCulture));
        _exposure = Slider("Exposure (EV)", LightingValues.ExposureMin, LightingValues.ExposureMax, 0.1, v => v.ToString("+0.0;-0.0;0.0", CultureInfo.InvariantCulture));
        _azimuth = Slider("Key azimuth", 0, 359, 1, v => v.ToString("0", CultureInfo.InvariantCulture) + "°");
        _elevation = Slider("Key elevation", -90, 90, 1, v => v.ToString("0", CultureInfo.InvariantCulture) + "°");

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
        _backdropColor.TextChanged += (_, _) => Changed();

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
        panel.Children.Add(Row(_backdrop, _backdropColor));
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

    private SliderRow Slider(string label, double min, double max, double step, Func<double, string> format)
    {
        var slider = new Slider
        {
            Minimum = min, Maximum = max, SmallChange = step, LargeChange = step * 10,
            TickFrequency = step, IsSnapToTickEnabled = true, Width = 340, VerticalAlignment = VerticalAlignment.Center
        };
        var value = new TextBlock { Width = 70, VerticalAlignment = VerticalAlignment.Center };
        var row = Row(new TextBlock { Text = label, Width = 170, VerticalAlignment = VerticalAlignment.Center }, slider, value);
        var result = new SliderRow { Slider = slider, Value = value, Format = format, Row = row };
        slider.PropertyChanged += (_, args) =>
        {
            if (args.Property != RangeBase.ValueProperty) return;
            value.Text = format(slider.Value);
            Changed();
        };
        value.Text = format(slider.Value);
        return result;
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
            _backdrop.IsChecked = v.PlainBackdrop;
            _backdropColor.Text = v.BackdropColor;
            foreach (var row in new[] { _key, _ambient, _indirect, _skybox, _exposure, _azimuth, _elevation })
                row.Value.Text = row.Format(row.Slider.Value);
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
        PlainBackdrop = _backdrop.IsChecked == true,
        // Keep the last valid colour while the player is still typing one.
        BackdropColor = LightingValues.TryParseColor(_backdropColor.Text, out var rgb)
            ? LightingValues.FormatColor(rgb)
            : Plugin()?.Current.BackdropColor ?? "#2A2E33",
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
        try
        {
            plugin.Preview(Read());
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
        _backdropColor.IsEnabled = _backdrop.IsChecked == true;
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

    private static TextBlock Heading(string text) => new() { Text = text, FontSize = 19, Margin = new Thickness(0, 8, 0, 0) };

    private static StackPanel Row(params Control[] children)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 12 };
        foreach (var child in children) row.Children.Add(child);
        return row;
    }
}
