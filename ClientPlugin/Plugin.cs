using System;
using System.Collections.Generic;
using System.IO;
using HarmonyLib;
using Keen.Game2.Client.UI.Library;
using Keen.VRage.Core;
using Keen.VRage.Core.Plugins;
using Keen.VRage.Library.Diagnostics;
using Keen.VRage.Library.Utils;

namespace Farvane.StudioLighting;

public sealed class Plugin : IPlugin, IDisposable
{
    public const string Name = "FNSStudioLighting";
    private const string Label = "[FNS Studio Lighting] ";
    // Pulsar injects this delegate before constructing the plugin.
#pragma warning disable CS0649
    private static Func<string, string?, string>? GetConfigPath;
#pragma warning restore CS0649
    private readonly string? _configFile;
    private Settings _settings = new();
    private readonly LightingController? _controller;
    private readonly string? _startupError;

    /// <summary>Problems found while loading settings, shown once on the settings screen.</summary>
    internal List<string> LoadWarnings { get; } = new();

    public Plugin()
    {
        try
        {
            var directory = GetConfigPath?.Invoke(Name, null)
                ?? throw new InvalidOperationException("Pulsar configuration directory is unavailable");
            _configFile = Path.Combine(directory, "settings.json");
            _settings = LoadOrReset(_configFile);
            _controller = new LightingController(_settings.Enabled, _settings.Current);
        }
        catch (Exception error)
        {
            _startupError = "Unavailable: settings could not be loaded (" + error.GetType().Name + ")";
            Log.Default.WriteLine(Label + _startupError);
        }
        StudioLightingBridge.Attach(this);
    }

    /// <summary>
    /// An unreadable file is kept as settings.invalid.json and the plugin starts from the
    /// defaults (disabled), instead of staying inactive until the file is fixed by hand.
    /// </summary>
    private Settings LoadOrReset(string file)
    {
        try
        {
            var settings = Settings.Load(file, LoadWarnings);
            foreach (var warning in LoadWarnings) Log.Default.WriteLine(Label + warning);
            return settings;
        }
        catch (Exception error) when (error is System.Text.Json.JsonException or IOException)
        {
            var backup = Path.Combine(Path.GetDirectoryName(file)!, "settings.invalid.json");
            File.Copy(file, backup, overwrite: true);
            var message = "settings.json could not be read (" + error.GetType().Name + "); kept as settings.invalid.json and started from the defaults.";
            LoadWarnings.Add(message);
            Log.Default.WriteLine(Label + message);
            return new Settings();
        }
    }

    public void OpenConfigDialog()
    {
        try
        {
            var engine = Singleton<VRageCore>.Instance?.Engine;
            var appType = AccessTools.TypeByName("Keen.Game2.GameAppComponent");
            if (engine is null || appType is null) return;
            var get = AccessTools.FirstMethod(engine.GetType(), method => method.Name == "Get" &&
                method.IsGenericMethodDefinition && method.GetGenericArguments().Length == 1 &&
                method.GetParameters().Length == 1)
                ?? throw new InvalidOperationException("Engine component lookup is unavailable");
            var app = get.MakeGenericMethod(appType).Invoke(engine, new object[] { default(StringId) });
            var ui = AccessTools.Method(appType, "GetSharedUI")?.Invoke(app, null) as SharedUIComponent;
            if (ui is null) return;
            ui.CreateScreen<LightingScreen>(new LightingScreenModel(this), showCursor: true);
        }
        catch (Exception error)
        {
            Log.Default.WriteLine(Label + "Settings screen unavailable: " + error.GetType().Name);
        }
    }

    internal bool Enabled => _settings.Enabled;
    internal string Status => _controller?.Status ?? _startupError ?? "Unavailable";
    internal string? RunningBuild => _controller?.RunningBuild;
    internal bool KeyDirectionAvailable => SunOverride.Available;
    internal LightingValues Current => _settings.Current.Clone();
    internal string? ActivePreset => _settings.ActivePreset;
    internal IEnumerable<(string Name, bool BuiltIn)> Presets => _settings.PresetNames;

    internal void Apply(bool enabled)
    {
        if (enabled && _controller?.IsSupported != true)
            throw new InvalidOperationException("This runtime is unavailable; see the status above");
        var next = _settings.Clone();
        next.Enabled = enabled;
        Commit(next);
        _controller!.SetEnabled(enabled);
    }

    /// <summary>Live preview: applies at once, saved by <see cref="SaveCurrent"/> or any preset action.</summary>
    internal void Preview(LightingValues values)
    {
        RequireController();
        _settings.Current = values.Clamped();
        _settings.ActivePreset = null;
        _controller!.SetValues(_settings.Current);
    }

    internal void SaveCurrent() => Commit(_settings.Clone());

    internal LightingValues LoadPreset(string name)
    {
        var next = _settings.WithLoadedPreset(name);
        Commit(next);
        _controller!.SetValues(next.Current);
        return next.Current.Clone();
    }

    internal void SavePreset(string name) => Commit(_settings.WithPreset(name));
    internal void DeletePreset(string name) => Commit(_settings.WithoutPreset(name));
    internal void RenamePreset(string from, string to) => Commit(_settings.WithRenamedPreset(from, to));

    /// <summary>Save first: a disk failure leaves both the previous settings and runtime unchanged.</summary>
    private void Commit(Settings next)
    {
        RequireController();
        next.Save(_configFile!);
        _settings = next;
    }

    private void RequireController()
    {
        if (_controller is null || _configFile is null)
            throw new InvalidOperationException("Restart SE2 after fixing the settings file");
    }

    public void Dispose()
    {
        StudioLightingBridge.Detach(this);
        _controller?.Dispose();
    }
}
