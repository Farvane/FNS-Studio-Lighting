// FNS Studio Lighting (vanilla mod, needs -loadScripts): the kit app. Port of the plugin's ClientPlugin/Plugin.cs. One
// hotkey (default Ctrl+Alt+F6, see FNS-Dev-MCP docs/UI_STANDARDS.md) opens the FNS radial: Studio on/off, Presets,
// Adjust, Compare (A/B), World, Turntable, Settings. Client-only: render settings in memory, never sent or saved into the
// world. When the Studio Lighting Pulsar plugin is loaded the mod stands down (two owners would fight over the frame).
#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using Fns.ModUi;
using Keen.VRage.Core.Game.Systems;

namespace Farvane.StudioLighting.Mod;

/// <summary>The mod's kit app.</summary>
public sealed class StudioApp : IFnsModUiApp
{
    /// <summary>Mod version (tags mod-vX.Y.Z).</summary>
    public const string Version = "1.1.1";

    private const string PluginAssembly = "FNSStudioLighting";
    private const string PowerIcon = "M12 3 V12 M6.3 6.3 A8 8 0 1 0 17.7 6.3";
    private const string PresetsIcon = "M6 3 H18 V21 L12 16 L6 21 Z";
    private const string AdjustIcon = "M4 6 H20 M4 12 H20 M4 18 H20 M9 4 V8 M15 10 V14 M7 16 V20";
    private const string CompareIcon = "M4 5 H11 V19 H4 Z M13 5 H20 V19 H13 Z";
    private const string WorldIcon = "M12 3 A9 9 0 1 0 12.01 3 M3 12 H21 M12 3 A4.5 9 0 0 0 12 21 A4.5 9 0 0 0 12 3";
    private const string TurntableIcon = "M4 12 A8 4 0 1 0 20 12 A8 4 0 1 0 4 12 M12 4 V12 M17 15 L20 12 L21 16";
    private const string SettingsIcon = "M12 8 A4 4 0 1 0 12.01 8 M12 2 V5 M12 19 V22 M2 12 H5 M19 12 H22 M5 5 L7 7 M17 17 L19 19 M5 19 L7 17 M17 7 L19 5";

    private readonly List<string> _loadWarnings = new List<string>();
    private string _file = LightingSettings.DefaultFile();
    private LightingSettings _settings = new LightingSettings();
    private LightingController? _controller;
    private ExtraLights? _lights;
    private Turntable? _turntable;
    private LightingScreens? _screens;
    private SelfTest? _selfTest;
    private FnsChord? _hotkey;
    private bool _pluginLoaded;
    private bool _readOnly;
    private Session? _session;
    private Session? _settledSession;
    private object? _gameApp;
    private bool _leaving;
    private string? _worldId;
    private DateTime _worldCheckAt;
    private int _worldChecks;

    /// <inheritdoc/>
    public string Name => "Studio Lighting";

    /// <inheritdoc/>
    public string LogPrefix => "[FNS Studio Lighting] ";

    internal IReadOnlyList<string> LoadWarnings => _loadWarnings;

    internal string SettingsFile => _file;

    internal bool StandingDown => _pluginLoaded && !_settings.IgnorePlugin;

    internal bool Enabled => _settings.Enabled;

    internal string Status => StandingDown
        ? "Standing down: the Studio Lighting Pulsar plugin is loaded and owns the lighting"
        : _controller?.Status ?? "Starting";

    /// <summary>What keeps studio lighting from showing (or limits it), or null when it is fine or off.</summary>
    internal string? Problem => StandingDown ? Status
        : !Enabled || _controller == null || _controller.IsWaiting || (_controller.Applied && _controller.Unavailable.Count == 0) ? null
        : Status;

    internal string PlainStatus => Problem ?? (Enabled ? "on" : "off");

    internal LightingController? Controller => _controller;

    internal string? RunningBuild => _controller?.RunningBuild;

    internal LightingValues Current => _settings.Current.Clone();

    internal string? ActivePreset => _settings.ActivePreset;

    internal string? CompareA => _settings.CompareA;

    internal string? CompareB => _settings.CompareB;

    internal LightingSettings Settings => _settings;

    internal bool KeyDirectionAvailable => _controller?.KeyDirectionAvailable == true;

    internal string? LightsProblem => _lights?.Problem;

    internal bool LightsActive => _lights?.Active == true;

    internal Turntable? TurntableTool => _turntable;

    internal LightingScreens? Screens => _screens;

    internal FnsChord? Hotkey => _hotkey;

    /// <inheritdoc/>
    public void Start(FnsUi ui)
    {
        _settings = LightingSettings.LoadOrReset(_file, _loadWarnings, out _readOnly);
        foreach (string warning in _loadWarnings)
            StudioLog.Info(warning);

        StudioLog.DebugEnabled = _settings.DebugLogging;
        _pluginLoaded = IsPluginLoaded();
        _hotkey = ParseHotkey(_settings.Hotkey);
        _controller = new LightingController(_settings.Enabled && !StandingDown, _settings.Current);
        _lights = new ExtraLights();
        _turntable = new Turntable();
        _screens = new LightingScreens(ui, this);
        StudioLightingBridge.Attach(this);
        UpdateLights();
        StudioLog.Info("mod v" + Version + " loaded on SE2 " + (_controller.RunningBuild ?? "unknown") + "; hotkey " + (_hotkey?.Text ?? "off") +
                       "; studio lighting " + (_settings.Enabled ? "on" : "off") + (StandingDown ? "; standing down (Pulsar plugin loaded)" : string.Empty) +
                       "; settings " + _file);
        if (StandingDown)
            ui.Toast("The Studio Lighting Pulsar plugin is loaded and owns the lighting; the mod stays idle.");

        if (_settings.SelfTest)
            _selfTest = new SelfTest(this);
    }

    /// <inheritdoc/>
    public void Tick(FnsUi ui)
    {
        Session? session = ui.GameSession;
        if (!ReferenceEquals(session, _session))
        {
            _session = session;
            _worldChecks = 0;
            _worldCheckAt = DateTime.UtcNow + TimeSpan.FromSeconds(1);
            _turntable?.Abort("the world changed");
        }

        CheckLeaving(session);
        if (!StandingDown)
        {
            _controller!.Tick(session, _leaving);
            _lights!.Tick(session);
            _turntable!.Tick();
            CheckWorld();
        }

        _screens!.Tick();
        _selfTest?.Tick(ui);
        if (_hotkey != null && _hotkey.Pressed(ui) && !ui.AnyOpen && !(_turntable?.Running ?? false))
            OpenRadial(ui);
    }

    /// <summary>
    /// The game sets its transition flag both while a world loads and while one is left. Only a session that has already
    /// run without the flag is being left; a cancelled transition clears the flag and the lighting comes back.
    /// </summary>
    private void CheckLeaving(Session? session)
    {
        _gameApp ??= StudioScene.App();
        bool transitioning = StudioScene.Transitioning(_gameApp);
        if (!transitioning)
            _settledSession = session;

        bool leaving = transitioning && session != null && ReferenceEquals(session, _settledSession);
        if (leaving == _leaving)
            return;

        _leaving = leaving;
        if (leaving)
        {
            StudioLog.Info("leaving the world: its own lighting comes back");
            _screens!.SaveEdits();
            _turntable!.Abort("the world is closing");
        }

        UpdateLights();
    }

    // ---- Actions (also used by the screens, the bridge and the self-test) ----

    internal void Apply(bool enabled)
    {
        RequireRunning();
        if (enabled && _controller?.IsSupported != true)
            throw new InvalidOperationException("Studio lighting is unavailable in this game build: " + Status);

        LightingSettings next = _settings.Clone();
        next.Enabled = enabled;
        Commit(next);
        _controller!.SetEnabled(enabled);
        UpdateLights();
    }

    /// <summary>Live preview: applies at once, saved by <see cref="SaveCurrent"/> or any preset action.</summary>
    internal void Preview(LightingValues values)
    {
        RequireRunning();
        _settings.Current = values.Clamped();
        _settings.ActivePreset = null;
        _controller!.SetValues(_settings.Current);
        UpdateLights();
    }

    internal void SaveCurrent() => Commit(_settings.Clone());

    internal LightingValues LoadPreset(string name)
    {
        RequireRunning();
        LightingSettings next = _settings.WithLoadedPreset(name);
        Commit(next);
        _controller!.SetValues(next.Current);
        UpdateLights();
        return next.Current.Clone();
    }

    /// <summary>Loads a preset and turns studio lighting on; returns the status line.</summary>
    internal string ApplyPreset(string name)
    {
        LoadPreset(name);
        if (!Enabled)
            Apply(true);

        return name + ": " + Status;
    }

    /// <summary><see cref="ApplyPreset"/> with a message for players.</summary>
    internal string LoadMessage(string name)
    {
        ApplyPreset(name);
        return name + (Problem == null ? " is on." : ": " + Problem);
    }

    internal void SavePreset(string name) => Commit(_settings.WithPreset(name));

    internal void DeletePreset(string name) => Commit(_settings.WithoutPreset(name));

    internal void RenamePreset(string from, string to) => Commit(_settings.WithRenamedPreset(from, to));

    internal void SetCompare(string? a, string? b) => Commit(_settings.WithCompare(a, b));

    /// <summary>Shows A or B of the pair; turns studio lighting on.</summary>
    internal void ShowCompare(bool first) =>
        ApplyPreset((first ? _settings.CompareA : _settings.CompareB) ?? throw new InvalidOperationException("Choose A and B first"));

    /// <summary>Loads B while A is in use, otherwise A; turns studio lighting on.</summary>
    internal string ToggleCompare()
    {
        string next = _settings.NextCompare();
        LoadPreset(next);
        if (!Enabled)
            Apply(true);

        return next + (string.Equals(next, _settings.CompareA, StringComparison.OrdinalIgnoreCase) ? " (A)" : " (B)");
    }

    /// <summary>The loaded world (id, save name) and its chosen preset, or null before the save info arrives.</summary>
    internal (string Id, string Name, string? Preset)? World()
    {
        if (StudioScene.World() is not { } world)
            return null;

        return (world.Id, world.Name, _settings.WorldPresets.TryGetValue(world.Id, out WorldChoice? choice) ? choice.Preset : null);
    }

    /// <summary>Remembers <paramref name="preset"/> (null forgets) for the loaded world.</summary>
    internal string SetWorldPreset(string? preset)
    {
        (string Id, string Name) world = StudioScene.World() ?? throw new InvalidOperationException("The world's save info has not arrived yet; try again in a few seconds");
        Commit(_settings.WithWorldPreset(world.Id, world.Name, preset));
        _worldId = world.Id;
        return preset == null ? "\"" + world.Name + "\" no longer picks a preset" : "\"" + world.Name + "\" will load " + preset + " when it loads";
    }

    internal string StartTurntable(int frames)
    {
        RequireRunning();
        return _turntable!.Start(frames, message => FnsUi.Session.Toast(message));
    }

    /// <summary>Saves a new chord ("" turns the hotkey off) and starts using it.</summary>
    internal string SetHotkey(string text)
    {
        string chord = text.Trim();
        FnsChord? parsed = chord.Length == 0 ? null : FnsChord.Parse(chord);
        LightingSettings next = _settings.Clone();
        next.Hotkey = chord;
        Commit(next);
        _hotkey = parsed;
        return parsed == null ? "Hotkey off. Without it the menu cannot be opened: set one before you close this window." : "The menu now opens with " + parsed.Text + ".";
    }

    internal string SetDebug(bool on)
    {
        LightingSettings next = _settings.Clone();
        next.DebugLogging = on;
        Commit(next);
        StudioLog.DebugEnabled = on;
        return on ? "Detailed logging is on." : "Detailed logging is off.";
    }

    /// <summary>Restores settings captured before a self-test (written straight to disk and applied).</summary>
    internal void RestoreSettings(LightingSettings saved)
    {
        Commit(saved.Clone());
        _controller!.SetEnabled(_settings.Enabled);
        _controller.SetValues(_settings.Current);
        UpdateLights();
    }

    /// <summary>Save first: a disk failure leaves the previous settings and the runtime unchanged.</summary>
    private void Commit(LightingSettings next)
    {
        if (_readOnly)
            throw new InvalidOperationException("settings.json could not be read or backed up; fix or delete it and restart SE2 (it is not overwritten)");

        next.Save(_file);
        _settings = next;
    }

    private void RequireRunning()
    {
        if (StandingDown)
            throw new InvalidOperationException("The Studio Lighting Pulsar plugin is loaded and owns the lighting; use its screen");

        if (_controller == null)
            throw new InvalidOperationException("Studio lighting is starting");
    }

    private void UpdateLights()
    {
        LightingValues v = _settings.Current;
        _lights?.Set(_settings.Enabled && !StandingDown && !_leaving, v.FillLight, v.RimLight);
    }

    /// <summary>When a world loads, applies its preset (studio lighting turns on). Save info arrives up to ~30 s late.</summary>
    private void CheckWorld()
    {
        if (_session == null || _worldChecks >= 60 || DateTime.UtcNow < _worldCheckAt)
            return;

        _worldCheckAt = DateTime.UtcNow + TimeSpan.FromSeconds(1);
        _worldChecks++;
        try
        {
            if (StudioScene.World() is not { } world)
                return;

            _worldChecks = int.MaxValue;
            if (world.Id == _worldId && _settings.WorldPresets.Count == 0)
                return;

            _worldId = world.Id;
            if (!_settings.WorldPresets.TryGetValue(world.Id, out WorldChoice? choice))
                return;

            if (!_settings.HasPreset(choice.Preset))
            {
                StudioLog.Info("World preset " + choice.Preset + " for " + world.Name + " no longer exists");
                return;
            }

            LoadPreset(choice.Preset);
            if (!Enabled)
                Apply(true);

            StudioLog.Info("World " + world.Name + ": applied preset " + choice.Preset);
        }
        catch (Exception error)
        {
            _worldChecks = int.MaxValue;
            StudioLog.Info("World preset check failed: " + error.GetType().Name + " " + error.Message);
        }
    }

    // ---- Radial ----

    internal void OpenRadial(FnsUi ui)
    {
        StudioLog.Debug("Hotkey: opening the radial");
        FnsRadial.Open(ui, new[]
        {
            new FnsRadialItem("Studio")
            {
                Icon = PowerIcon,
                IsOn = () => Enabled,
                Disabled = NotRunning,
                Run = () => ToastResult(ui, () =>
                {
                    Apply(!Enabled);
                    return Enabled ? "Studio lighting on." : "Studio lighting off; world lighting restored.";
                }),
            },
            new FnsRadialItem("Presets") { Icon = PresetsIcon, Disabled = NotRunning, Children = PresetRing },
            new FnsRadialItem("Adjust") { Icon = AdjustIcon, Disabled = NotRunning, Run = () => _screens!.OpenAdjust() },
            new FnsRadialItem("Compare") { Icon = CompareIcon, Disabled = NotRunning, Children = CompareRing },
            new FnsRadialItem("World") { Icon = WorldIcon, Disabled = NotRunning, Children = WorldRing },
            new FnsRadialItem("Turntable") { Icon = TurntableIcon, Disabled = NotRunning, Children = TurntableRing },
            new FnsRadialItem("Settings") { Icon = SettingsIcon, Run = () => _screens!.OpenSettings() },
        });
    }

    private string? NotRunning() => StandingDown ? "The Studio Lighting Pulsar plugin is loaded and owns the lighting" : null;

    // Presets to load directly (up to 7, built-ins first), then the full Presets screen: 3 to 9 items.
    private IReadOnlyList<FnsRadialItem> PresetRing()
    {
        var items = new List<FnsRadialItem>();
        List<string> names = _settings.PresetNames();
        for (int i = 0; i < names.Count && i < 7; i++)
        {
            string name = names[i];
            items.Add(new FnsRadialItem(name)
            {
                IsOn = () => string.Equals(_settings.ActivePreset, name, StringComparison.OrdinalIgnoreCase) && Enabled,
                Run = () => ToastResult(FnsUi.Session, () => LoadMessage(name)),
            });
        }

        items.Add(new FnsRadialItem(names.Count > 7 ? "More presets…" : "Save and edit…") { Run = () => _screens!.OpenPresets() });
        return items;
    }

    private IReadOnlyList<FnsRadialItem> CompareRing()
    {
        string? noPair = _settings.CompareReady() ? null : "Choose A and B first";
        FnsRadialItem Side(string letter, string? preset, bool first) => new FnsRadialItem(letter + (noPair != null ? string.Empty : ": " + preset))
        {
            IsOn = () => noPair == null && Enabled && string.Equals(_settings.ActivePreset, preset, StringComparison.OrdinalIgnoreCase),
            Disabled = () => noPair,
            Run = () => ToastResult(FnsUi.Session, () =>
            {
                ShowCompare(first);
                return "Showing " + letter + ": " + preset + ".";
            }),
        };
        return new[]
        {
            new FnsRadialItem("Toggle A/B")
            {
                Disabled = () => noPair,
                Run = () => ToastResult(FnsUi.Session, () => "Showing " + ToggleCompare() + "."),
            },
            Side("A", _settings.CompareA, true),
            Side("B", _settings.CompareB, false),
            new FnsRadialItem("Choose A and B…") { Run = () => _screens!.OpenCompare() },
        };
    }

    private IReadOnlyList<FnsRadialItem> WorldRing()
    {
        string? active = _settings.ActivePreset;
        (string Id, string Name, string? Preset)? world = World();
        string? noWorld = world == null ? "Save this world first (after loading a saved world, wait a few seconds)" : null;
        return new[]
        {
            new FnsRadialItem("Always use " + (active ?? "a preset") + " here")
            {
                Disabled = () => noWorld ?? (active == null ? "Load or save a preset first" : null),
                Run = () => ToastResult(FnsUi.Session, () => SetWorldPreset(active)),
            },
            new FnsRadialItem("Stop using a preset here")
            {
                Disabled = () => noWorld ?? (world?.Preset == null ? "This world has no preset of its own" : null),
                Run = () => ToastResult(FnsUi.Session, () => SetWorldPreset(null)),
            },
            new FnsRadialItem("What does this world use?")
            {
                Disabled = () => noWorld,
                Run = () => ToastResult(FnsUi.Session, () => World() is { } w
                    ? "\"" + w.Name + "\" " + (w.Preset == null ? "has no preset of its own." : "loads " + w.Preset + " each time.")
                    : "The world is still loading; try again in a few seconds."),
            },
        };
    }

    private IReadOnlyList<FnsRadialItem> TurntableRing()
    {
        string? noGrid = StudioScene.LookedAtGrid() == null ? "Look at a grid first" : null;
        var items = new List<FnsRadialItem>();
        foreach (int frames in new[] { 12, 24, 36, 72 })
        {
            int n = frames;
            items.Add(new FnsRadialItem(n + " frames")
            {
                Disabled = () => _turntable!.Running ? "A capture is running" : noGrid,
                Run = () => ToastResult(FnsUi.Session, () => StartTurntable(n)),
            });
        }

        return items;
    }

    internal static void ToastResult(FnsUi ui, Func<string> action)
    {
        try
        {
            ui.Toast(action());
        }
        catch (Exception error)
        {
            if (!(error is InvalidOperationException || error is ArgumentException))
                StudioLog.Info("Action failed: " + error);

            ui.Toast(StudioLog.Describe(error));
        }
    }

    // ---- Startup helpers ----

    private static FnsChord? ParseHotkey(string text)
    {
        try
        {
            return FnsChord.Parse(text);
        }
        catch (FormatException error)
        {
            StudioLog.Info("Hotkey '" + text + "' in settings.json is not valid (" + error.Message + "); using " + LightingSettings.DefaultHotkey);
            return FnsChord.Parse(LightingSettings.DefaultHotkey);
        }
    }

    private static bool IsPluginLoaded()
    {
        foreach (Assembly assembly in AppDomain.CurrentDomain.GetAssemblies())
            if (assembly.GetName().Name == PluginAssembly)
                return true;

        return false;
    }
}
