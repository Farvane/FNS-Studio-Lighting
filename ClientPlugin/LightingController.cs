using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using Keen.VRage.Library.Diagnostics;

namespace Farvane.StudioLighting;

/// <summary>
/// Reversible local-client studio lighting for any world. The values come from
/// <see cref="LightingValues"/>; settings and the Pulsar profile provide explicit opt-in.
/// </summary>
internal sealed class LightingController : IDisposable
{
    private const string Label = "[FNS Studio Lighting] ";
    internal const string OwnerId = "farvane.fns-studio-lighting";
    internal const string Version = "1.2.0";
    /// <summary>The build this release was checked on. Other builds load; a moved setting turns off alone.</summary>
    internal const string ValidatedBuild = "4.0.0.3169";
    private const string Waiting = "Waiting for a world to load";
    private const BindingFlags All = BindingFlags.Instance |
        BindingFlags.Public | BindingFlags.NonPublic;
    private Harmony? _harmony;
    private object? _service;
    private object? _before;
    private object? _profile;
    private bool _applied;
    private LightingValues _values;
    private readonly HashSet<string> _unavailable = new();

    private bool _enabled;
    private bool _supported;
    private bool _conflict;
    private object? _lastPublisher;
    private object[]? _lastArgs;
    public string Status { get; private set; } = "Starting";
    public bool IsSupported => _supported;
    /// <summary>The running renderer build, for the settings screen header.</summary>
    public string? RunningBuild { get; private set; }
    /// <summary>Settings this game build does not have; each one is skipped, the rest still apply.</summary>
    public IReadOnlyCollection<string> Unavailable => _unavailable;
    /// <summary>Called (on the publishing thread) whenever a world's environment is published: a world is loading or loaded.</summary>
    public Action? EnvironmentReady { get; set; }

    public LightingController(bool enabled, LightingValues values)
    {
        _enabled = enabled;
        _values = values.Clamped();
        try
        {
            var frameType = AccessTools.TypeByName("Keen.VRage.Render.Data.FrameSettingsConfiguration")
                ?? throw new InvalidOperationException("Frame configuration type unavailable");
            RunningBuild = frameType.Assembly.GetName().Version?.ToString();
            if (RunningBuild != ValidatedBuild)
                Log.Default.WriteLine(Label + "renderer " + RunningBuild + " differs from validated " + ValidatedBuild +
                    "; settings that moved are skipped one by one");
            if (Harmony.HasAnyPatches("farvane.fns-studio-lighting-poc"))
                throw new InvalidOperationException("Disable the experimental FNSStudioLightingPOC plugin and restart");
            if (_instance is not null)
                throw new InvalidOperationException("Another Studio Lighting instance is already running");
            _harmony = new Harmony(OwnerId);
            var publisherType = AccessTools.TypeByName(
                "Keen.VRage.Render.Data.EnvironmentResourcesConfigurationPostProcessor")
                ?? throw new InvalidOperationException("Environment publisher not found");
            var publisher = publisherType.GetMethods(All)
                .Single(m => m.Name == "Publish" && m.GetParameters().Length == 1);
            var callback = AccessTools.Method(typeof(LightingController), nameof(OnEnvironmentPublished))
                ?? throw new InvalidOperationException("POC callback not found");
            _instance = this;
            _harmony.Patch(publisher, postfix: new HarmonyMethod(callback));
            var framePublisherType = AccessTools.TypeByName(
                "Keen.VRage.Render.Data.FrameSettingsPostProcessor")
                ?? throw new InvalidOperationException("Frame publisher not found");
            var framePublisher = framePublisherType.GetMethods(All)
                .Single(m => m.Name == "Publish" && m.GetParameters().Length == 1);
            _harmony.Patch(framePublisher, postfix: new HarmonyMethod(
                AccessTools.Method(typeof(LightingController), nameof(OnFramePublished))));
            // The 11:41 live session returned to the menu without an observed
            // empty environment publication. Restore before the observed game
            // disconnect path tears down scenes; retain publication cleanup too.
            var appType = AccessTools.TypeByName("Keen.Game2.GameAppComponent")
                ?? throw new InvalidOperationException("Game lifecycle component not found");
            foreach (var name in new[] { "Disconnect", "ExitGame" })
            {
                var method = appType.GetMethods(All)
                    .Single(m => m.Name == name && m.GetParameters().Length == 0);
                _harmony.Patch(method, prefix: new HarmonyMethod(
                    AccessTools.Method(typeof(LightingController), nameof(BeforeLeavingWorld))));
            }
            SunOverride.Install(_harmony);
            _supported = true;
            SetStatus(_enabled ? Waiting : "Disabled in settings");
            Log.Default.WriteLine(Label + "READY v" + Version + "; renderer=" + RunningBuild +
                "; lifecycle=disconnect+exit; keyDirection=" + (SunOverride.Available ? "on" : "off"));
        }
        catch (Exception ex)
        {
            Log.Default.WriteLine(Label + "startup FAILED: " + ex.GetType().Name +
                ": " + ex.Message);
            _harmony?.UnpatchAll(OwnerId);
            _harmony = null;
            if (ReferenceEquals(_instance, this)) _instance = null;
            SetStatus("Unavailable: " + ex.Message);
        }
    }

    public void SetEnabled(bool enabled)
    {
        _enabled = enabled;
        _conflict = false;
        if (!enabled)
        {
            if (Restore("disabled in settings")) SetStatus("Disabled in settings");
            return;
        }
        if (!_supported) return;
        SetStatus(Waiting);
        if (_lastPublisher is not null && _lastArgs is not null)
            HandlePublished(_lastPublisher, _lastArgs);
    }

    /// <summary>New values from a slider or preset. Applied at once if studio lighting is live.</summary>
    public void SetValues(LightingValues values)
    {
        _values = values.Clamped();
        if (!_enabled || !_supported || _conflict) return;
        if (_applied) Reapply();
        else if (_lastPublisher is not null && _lastArgs is not null) HandlePublished(_lastPublisher, _lastArgs);
    }

    private void SetStatus(string status)
    {
        if (Status == status) return;
        Status = status;
        Log.Default.WriteLine(Label + status);
    }

    private static LightingController? _instance;

    private static void OnEnvironmentPublished(object __instance, object[] __args)
    {
        _instance?.HandlePublished(__instance, __args);
    }

    private static void BeforeLeavingWorld(MethodBase __originalMethod)
    {
        var controller = _instance;
        if (controller is null) return;
        controller._lastPublisher = null;
        controller._lastArgs = null;
        controller._conflict = false;
        controller.Restore("game " + __originalMethod.Name);
        SunOverride.Release();
    }

    private static void OnFramePublished(object __instance)
    {
        // The engine may replace our profile during a definition-set transition.
        // Never restore the old baseline over that newer configuration.
        try
        {
            var plugin = _instance;
            if (plugin?._applied == true &&
                ReferenceEquals(GetService(__instance), plugin._service) &&
                !ReferenceEquals(Member(plugin._service, "_activeFrameConfig"), plugin._profile))
            {
                plugin.Forget("engine published a replacement frame configuration");
                plugin._conflict = true;
                plugin.SetStatus("Paused: another frame configuration replaced studio lighting. Toggle off/on to retry.");
            }
        }
        catch (Exception ex)
        {
            Log.Default.WriteLine(Label + "frame observer failed: " + ex.GetType().Name);
        }
    }

    private void HandlePublished(object publisher, object[] args)
    {
        try
        {
            _lastPublisher = publisher;
            _lastArgs = args;
            if (!_enabled || !_supported)
            {
                Restore("studio lighting disabled");
                return;
            }
            var input = args.Length == 0 ? null : args[0];
            var count = Member(input, "Length") as int? ?? 0;
            if (count == 0)
            {
                // A world/environment unload or reload invalidated the resource.
                _conflict = false;
                _lastPublisher = null;
                _lastArgs = null;
                if (Restore("environment no longer published"))
                    SetStatus(Waiting);
                return;
            }
            try
            {
                EnvironmentReady?.Invoke();
            }
            catch (Exception ex)
            {
                Log.Default.WriteLine(Label + "world hook failed: " + ex.GetType().Name);
            }
            if (_conflict) return;
            var service = GetService(publisher);
            if (_applied)
            {
                if (ReferenceEquals(service, _service))
                {
                    if (ReferenceEquals(Member(service, "_activeFrameConfig"), _profile)) return;
                    Forget("active frame was replaced");
                    _conflict = true;
                    SetStatus("Paused: another frame configuration replaced studio lighting. Toggle off/on to retry.");
                    return;
                }
                if (!Restore("renderer service or active frame changed")) return;
            }
            if (service is null)
            {
                SetStatus("Inactive: renderer settings service is not available");
                return;
            }
            var active = Member(service, "_activeFrameConfig");
            if (active is null)
            {
                SetStatus("Inactive: renderer frame configuration is not available");
                return;
            }

            // Clone rather than modifying the engine's effective default object.
            var profile = BuildProfile(active, _values);
            var setter = FindFrameSetter(service);
            // Save originals only immediately before applying.
            _service = service;
            _before = active;
            _profile = profile;
            // Record ownership before invocation: SetSettings may assign the
            // profile and then throw while resetting downstream renderer state.
            _applied = true;
            setter.Invoke(service, new[] { profile });
            if (!ReferenceEquals(Member(service, "_activeFrameConfig"), profile))
                throw new InvalidOperationException("Active frame readback differs from studio profile");
            ApplyKeyDirection();
            Log.Default.WriteLine(Label + "APPLIED in memory: " + LightingValues.Describe(_values));
            SetStatus(AppliedStatus());
        }
        catch (Exception ex)
        {
            var restored = Restore("application failed");
            _supported = false;
            if (restored)
                SetStatus("Unavailable: renderer update failed (" + ex.GetType().Name + "). Restart after checking game compatibility.");
            Log.Default.WriteLine(Label + "NOT APPLIED: " +
                ex.GetType().Name + ": " + ex.Message);
        }
    }

    /// <summary>
    /// Live edit: a fresh profile from the world baseline (never from our own active profile).
    /// _profile is replaced before SetSettings so the frame observer sees our own object.
    /// </summary>
    private void Reapply()
    {
        try
        {
            if (_service is null || _before is null) return;
            if (!ReferenceEquals(Member(_service, "_activeFrameConfig"), _profile))
            {
                Forget("active frame was replaced before a live edit");
                _conflict = true;
                SetStatus("Paused: another frame configuration replaced studio lighting. Toggle off/on to retry.");
                return;
            }
            var previous = _profile;
            var profile = BuildProfile(_before, _values);
            _profile = profile;
            try
            {
                FindFrameSetter(_service).Invoke(_service, new[] { profile });
            }
            catch
            {
                // If SetSettings threw before assigning, the previous studio profile is still live:
                // keep owning it so Restore below can give the world its lighting back.
                if (ReferenceEquals(Member(_service, "_activeFrameConfig"), previous)) _profile = previous;
                throw;
            }
            if (!ReferenceEquals(Member(_service, "_activeFrameConfig"), profile))
                throw new InvalidOperationException("Active frame readback differs from studio profile");
            ApplyKeyDirection();
            SetStatus(AppliedStatus());
        }
        catch (Exception ex)
        {
            Log.Default.WriteLine(Label + "live edit failed: " + ex.GetType().Name + ": " + ex.Message);
            if (Restore("live edit failed"))
                SetStatus("Unavailable: live edit failed (" + ex.GetType().Name + "). Toggle off/on to retry.");
            _supported = false;
        }
    }

    private string AppliedStatus() => _unavailable.Count == 0
        ? "Applied: studio lighting"
        : "Applied: studio lighting (not available in this build: " + string.Join(", ", _unavailable) + ")";

    private void ApplyKeyDirection()
    {
        if (_values.FixedKeyDirection && SunOverride.Available) SunOverride.Set(_values.KeyAzimuth, _values.KeyElevation);
        else SunOverride.Set(null, null);
    }

    /// <summary>One place maps values onto a clone of the world baseline. Each setting fails alone.</summary>
    private object BuildProfile(object baseline, LightingValues v)
    {
        var profile = ShallowClone(baseline);
        Optional("Environment", () => UpdateSection(profile, "Environment", section =>
        {
            Optional("SunDisc", () => Set(section, "SunDisc", v.SunDisc));
            Optional("SkyboxBrightness", () => Set(section, "SkyboxBrightness", v.SkyboxBrightness));
            Optional("HideSkybox", () => Set(section, "HideSkybox", v.BlackBackdrop));
        }));
        Optional("Light", () => UpdateSection(profile, "Light", section =>
        {
            Optional("DirLightIntensity", () => Set(section, "DirLightIntensity", v.KeyIntensity));
            Optional("IndirectLightDiffuseFactor", () => Set(section, "IndirectLightDiffuseFactor", v.IndirectFill));
            Optional("AmbientLightColor", () => SetColor(section, "AmbientLightColor", (v.AmbientByte, v.AmbientByte, v.AmbientByte)));
            Optional("Flares", () => Set(section, "Flares", v.SunFlares));
        }));
        Optional("Shadow", () => UpdateSection(profile, "Shadow", section =>
            Optional("EnableDirectionalLightShadows", () => Set(section, "EnableDirectionalLightShadows", v.Shadows))));
        Optional("PostProcess", () => UpdateSection(profile, "PostProcess", section =>
        {
            Optional("EyeAdaptation", () => Set(section, "EyeAdaptation", v.EyeAdaptation));
            Optional("Bloom", () => Set(section, "Bloom", v.Bloom));
            // Offset from the world's own exposure; Keen's range for the field is -5..5 EV.
            Optional("LuminanceExposure", () =>
            {
                var world = Member(Member(baseline, "PostProcess"), "LuminanceExposure") as float? ?? 0f;
                Set(section, "LuminanceExposure", Math.Clamp(world + v.Exposure, LightingValues.ExposureMin, LightingValues.ExposureMax));
            });
        }));
        return profile;
    }

    private void Optional(string name, Action apply)
    {
        try
        {
            apply();
        }
        catch (Exception error)
        {
            // Only edits of our own clone run here, so skipping one never touches live state.
            if (_unavailable.Add(name))
                Log.Default.WriteLine(Label + "setting skipped (" + name + "): " + error.Message);
        }
    }

    /// <summary>ColorSRGB.PackedValue holds R in the low byte (ABGR).</summary>
    private static void SetColor(object section, string key, (byte R, byte G, byte B) rgb) =>
        UpdateSection(section, key, color => Set(color, "PackedValue",
            0xFF000000u | ((uint)rgb.B << 16) | ((uint)rgb.G << 8) | rgb.R));

    private static MethodInfo FindFrameSetter(object service) =>
        service.GetType().GetMethods(All).Single(m =>
            m.Name == "SetSettings" &&
            m.GetParameters().Length == 1 &&
            m.GetParameters()[0].ParameterType.Name == "FrameSettingsConfiguration");

    private bool Restore(string reason)
    {
        try
        {
            if (!_applied || _service is null || _before is null) return true;
            if (!ReferenceEquals(Member(_service, "_activeFrameConfig"), _profile))
            {
                Forget("active frame was replaced; " + reason);
                return true;
            }
            FindFrameSetter(_service).Invoke(_service, new[] { _before });
            if (!ReferenceEquals(Member(_service, "_activeFrameConfig"), _before))
                throw new InvalidOperationException("Original frame readback failed");
            Log.Default.WriteLine(Label + "RESTORED original frame settings: " + reason);
            Clear();
            SetStatus(_enabled ? Waiting : "Disabled in settings");
            return true;
        }
        catch (Exception ex)
        {
            Log.Default.WriteLine(Label + "restore failed: " + ex.GetType().Name);
            SetStatus("Restore failed: exit and restart SE2 before continuing (" + ex.GetType().Name + ")");
            // Retain ownership and baseline so the next lifecycle event can retry.
            return false;
        }
    }

    private void Forget(string reason)
    {
        Log.Default.WriteLine(Label + "RELEASED saved frame settings: " + reason);
        Clear();
    }

    private void Clear()
    {
        SunOverride.Set(null, null);
        _service = null;
        _before = null;
        _profile = null;
        _applied = false;
    }

    private static object? GetService(object publisher)
    {
        object? context = null;
        for (Type? t = publisher.GetType(); t != null; t = t.BaseType)
        {
            var contextProp = t.GetProperty(
                "Context", All | BindingFlags.DeclaredOnly);
            if (contextProp is null) continue;
            context = contextProp.GetValue(publisher);
            break;
        }
        var serviceType = AccessTools.TypeByName(
            "Keen.VRage.Render.Data.RenderSettingsManipulator");
        if (context is null || serviceType is null) return null;
        var method = context.GetType().GetMethods(All)
            .Single(m => m.Name == "TryGet" && m.IsGenericMethodDefinition
                && m.GetGenericArguments().Length == 1
                && m.GetParameters().Length == 0);
        return method.MakeGenericMethod(serviceType).Invoke(context, null);
    }

    private static object ShallowClone(object original) =>
        typeof(object).GetMethod("MemberwiseClone",
            BindingFlags.Instance | BindingFlags.NonPublic)!
            .Invoke(original, null)!;

    private static object? Member(object? source, string name)
    {
        if (source is null) return null;
        var t = source.GetType();
        return t.GetProperty(name, All)?.GetValue(source) ??
            t.GetField(name, All)?.GetValue(source);
    }

    // Change the boxed struct, or clone a nested reference, and assign it back.
    private static void UpdateSection(object parent, string key, Action<object> change)
    {
        var original = Member(parent, key) ??
            throw new InvalidOperationException("Section not present: " + key);
        var section = original.GetType().IsValueType ? original : ShallowClone(original);
        change(section);
        Set(parent, key, section);
    }

    private static void Set(object target, string key, object value)
    {
        var t = target.GetType();
        var property = t.GetProperty(key, All);
        var field = t.GetField(key, All);
        if (property?.CanWrite == true)
        {
            property.SetValue(target, ConvertValue(value, property.PropertyType));
            return;
        }
        if (field is { IsInitOnly: false })
        {
            field.SetValue(target, ConvertValue(value, field.FieldType));
            return;
        }
        throw new InvalidOperationException("Writable field/property unavailable: " +
            t.Name + "." + key);
    }

    private static object ConvertValue(object value, Type targetType)
    {
        var underlying = Nullable.GetUnderlyingType(targetType) ?? targetType;
        if (underlying.IsInstanceOfType(value)) return value;
        return Convert.ChangeType(value, underlying, CultureInfo.InvariantCulture);
    }

    public void Dispose()
    {
        _enabled = false;
        _supported = false;
        _lastPublisher = null;
        _lastArgs = null;
        Restore("plugin unload");
        _harmony?.UnpatchAll(OwnerId);
        if (ReferenceEquals(_instance, this)) _instance = null;
    }
}
