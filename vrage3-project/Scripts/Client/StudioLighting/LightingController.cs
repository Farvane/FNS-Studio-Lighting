// FNS Studio Lighting (vanilla mod): reversible local-client studio lighting. Port of the plugin's
// ClientPlugin/LightingController.cs and SunOverride.cs without Harmony:
// - the plugin's postfixes on the environment and frame publishers become a per-frame look at the renderer's active
//   frame configuration (RenderSettingsManipulator._activeFrameConfig): a configuration that is not ours is the world's
//   baseline, so a world load is seen on the next frame and studio lighting goes on top of it again;
// - the per-frame prefix on SunRenderSessionComponent.UpdateSun becomes the component's own sticky debug override
//   (ISunDebug.Override, degrees), set again when it changes or a new session brings a new component;
// - the plugin's restore before Disconnect becomes a look at the game's transition flag (StudioScene.Transitioning): the
//   game sets it, waits for saving and runs about 15 more frames before it drops the world, so the last frames restore.
//   Ownership is also kept in AppDomain data, so a later session still recognises our profile if those frames never ran.
// Render-only: nothing is sent to the server, saved, or written to definitions.
#nullable enable
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Reflection;
using Keen.VRage.Core.Game.GameSystems.Sun;
using Keen.VRage.Core.Game.Systems;

namespace Farvane.StudioLighting.Mod;

/// <summary>Applies <see cref="LightingValues"/> to the renderer's frame settings while enabled (UI thread).</summary>
internal sealed class LightingController
{
    /// <summary>The build this release was checked on. Other builds load; a moved setting turns off alone.</summary>
    internal const string ValidatedBuild = "4.1.1.97";

    private const string Waiting = "Waiting for a world to load";
    private const string OwnershipKey = "Farvane.StudioLighting.Mod.FrameOwnership";
    private const int SunCheckFrames = 30;

    private readonly HashSet<string> _unavailable = new HashSet<string>(StringComparer.Ordinal);
    private readonly HashSet<object> _ownedSuns = new HashSet<object>(ReferenceEqualityComparer.Instance);
    private readonly List<DateTime> _replacements = new List<DateTime>();
    private object? _service;
    private object? _before;
    private object? _profile;
    private bool _applied;
    private bool _enabled;
    private bool _conflict;
    private bool _supported;
    private LightingValues _values;
    private int _sunCountdown;
    private Session? _sunSession;

    public LightingController(bool enabled, LightingValues values)
    {
        _enabled = enabled;
        _values = values.Clamped();
        try
        {
            Type frameType = Rf.TypeOf("Keen.VRage.Render.Data.FrameSettingsConfiguration", "VRage.Render");
            RunningBuild = frameType.Assembly.GetName().Version?.ToString();
            if (RunningBuild != ValidatedBuild)
                StudioLog.Info("renderer " + RunningBuild + " differs from validated " + ValidatedBuild + "; settings that moved are skipped one by one");

            if (Service() == null)
                throw new InvalidOperationException("renderer settings service not found");

            _supported = true;
            SetStatus(_enabled ? Waiting : "Disabled in settings");
        }
        catch (Exception error)
        {
            SetStatus("Unavailable: " + error.Message);
            StudioLog.Info("startup FAILED: " + error.GetType().Name + ": " + error.Message);
        }
    }

    public string Status { get; private set; } = "Starting";

    public bool IsSupported => _supported;

    /// <summary>True until the next frame or world applies the profile.</summary>
    public bool IsWaiting => Status == Waiting;

    public string? RunningBuild { get; }

    /// <summary>Settings this game build does not have; each one is skipped, the rest still apply.</summary>
    public IReadOnlyCollection<string> Unavailable => _unavailable;

    /// <summary>True while our profile is the renderer's active frame configuration.</summary>
    public bool Applied => _applied;

    /// <summary>True while the fixed key direction is held on at least one sun component.</summary>
    public bool KeyDirectionHeld => _ownedSuns.Count > 0;

    /// <summary>False when this game build has no sun component the fixed key direction can hold.</summary>
    public bool KeyDirectionAvailable { get; } = SunType() is { } sun && typeof(ISunDebug).IsAssignableFrom(sun);

    public void SetEnabled(bool enabled)
    {
        _enabled = enabled;
        _conflict = false;
        _replacements.Clear();
        if (!enabled)
        {
            if (Restore("disabled in settings"))
                SetStatus("Disabled in settings");

            return;
        }

        if (_supported)
            SetStatus(Waiting);
    }

    /// <summary>New values from a control or preset: applied on the next frame if studio lighting is live.</summary>
    public void SetValues(LightingValues values)
    {
        _values = values.Clamped();
        if (_applied && _enabled && !_conflict)
            Reapply();

        _sunCountdown = 0;
    }

    /// <summary>
    /// Once per client frame (UI thread). <paramref name="leaving"/>: the game is about to drop this world, so it gets
    /// its own lighting back; the setting stays on and the next world is lit on its own baseline.
    /// </summary>
    public void Tick(Session? session, bool leaving)
    {
        if (!_supported)
            return;

        try
        {
            object? service = Service();
            object? active = service == null ? null : Rf.Get(service, "_activeFrameConfig");
            if (!_enabled)
            {
                if (_applied)
                    Restore("disabled");
                else if (active != null && service != null)
                    RecoverOwnership(service, active, restore: true);

                return;
            }

            if (leaving)
            {
                _replacements.Clear();
                if (_applied)
                    Restore("leaving the world");

                return;
            }

            if (_conflict)
                return;

            if (service == null || active == null)
            {
                SetStatus(Waiting);
                return;
            }

            if (_applied)
            {
                if (ReferenceEquals(active, _profile) && ReferenceEquals(service, _service))
                {
                    TickSun(session);
                    return;
                }

                // The engine published another frame configuration: a world (re)load or a definition change. It is the
                // new baseline. A tool replacing it over and over means a fight: pause instead.
                Forget("the renderer's frame configuration was replaced");
                DateTime now = DateTime.UtcNow;
                _replacements.Add(now);
                _replacements.RemoveAll(t => now - t > TimeSpan.FromSeconds(20));
                if (_replacements.Count >= 4)
                {
                    _conflict = true;
                    SetStatus("Paused: something else keeps replacing the frame settings. Turn studio lighting off and on to retry.");
                    return;
                }
            }
            else if (RecoverOwnership(service, active, restore: false))
            {
                Reapply();
                return;
            }

            Apply(service, active);
        }
        catch (Exception error)
        {
            _supported = false;
            Restore("frame check failed");
            SetStatus("Unavailable: renderer access failed (" + error.GetType().Name + "). Restart after checking game compatibility.");
            StudioLog.Info("tick failed: " + error);
        }
    }

    /// <summary>Self-test readback: section.key of the renderer's active frame configuration, or null.</summary>
    internal object? ActiveValue(string section, string key)
    {
        object? service = Service();
        object? active = service == null ? null : Rf.TryGetValue(service, "_activeFrameConfig");
        return Rf.TryGetValue(Rf.TryGetValue(active, section), key);
    }

    /// <summary>Self-test readback: the active frame configuration is the world's own (not ours).</summary>
    internal bool WorldFrameActive()
    {
        object? service = Service();
        object? active = service == null ? null : Rf.TryGetValue(service, "_activeFrameConfig");
        return active != null && !ReferenceEquals(active, _profile) && !_applied;
    }

    /// <summary>Turns studio lighting off without saving (the mod is standing down for the Pulsar plugin).</summary>
    public void Release() => Restore("mod standing down");

    private void Apply(object service, object active)
    {
        try
        {
            object profile = BuildProfile(active, _values);
            MethodInfo setter = FrameSetter(service);
            _service = service;
            _before = active;
            _profile = profile;
            // Record ownership before invocation: SetSettings may assign the profile and then throw.
            _applied = true;
            StoreOwnership();
            Invoke(setter, service, profile);
            if (!ReferenceEquals(Rf.Get(service, "_activeFrameConfig"), profile))
                throw new InvalidOperationException("Active frame readback differs from studio profile");

            _sunCountdown = 0;
            StudioLog.Info("APPLIED in memory: " + LightingValues.Describe(_values));
            SetStatus(AppliedStatus());
        }
        catch (Exception error)
        {
            bool restored = Restore("application failed");
            _supported = false;
            if (restored)
                SetStatus("Unavailable: renderer update failed (" + error.GetType().Name + "). Restart after checking game compatibility.");

            StudioLog.Info("NOT APPLIED: " + error.GetType().Name + ": " + error.Message);
        }
    }

    /// <summary>Live edit: a fresh profile from the world baseline (never from our own active profile).</summary>
    private void Reapply()
    {
        try
        {
            if (_service == null || _before == null)
                return;

            if (!ReferenceEquals(Rf.Get(_service, "_activeFrameConfig"), _profile))
                return; // The next Tick sees the replacement and re-applies on the new baseline.

            object? previous = _profile;
            object profile = BuildProfile(_before, _values);
            _profile = profile;
            StoreOwnership();
            try
            {
                Invoke(FrameSetter(_service), _service, profile);
            }
            catch
            {
                if (ReferenceEquals(Rf.Get(_service, "_activeFrameConfig"), previous))
                {
                    _profile = previous;
                    StoreOwnership();
                }

                throw;
            }

            if (!ReferenceEquals(Rf.Get(_service, "_activeFrameConfig"), profile))
                throw new InvalidOperationException("Active frame readback differs from studio profile");

            SetStatus(AppliedStatus());
        }
        catch (Exception error)
        {
            StudioLog.Info("live edit failed: " + error.GetType().Name + ": " + error.Message);
            if (Restore("live edit failed"))
                SetStatus("Unavailable: live edit failed (" + error.GetType().Name + "). Turn it off and on to retry.");

            _supported = false;
        }
    }

    /// <summary>
    /// Our profile from an earlier session or script assembly is still active (no world publish replaced it): take it
    /// back over (to restore or edit it). Returns true when ownership was recovered and not restored.
    /// </summary>
    private bool RecoverOwnership(object service, object active, bool restore)
    {
        if (AppDomain.CurrentDomain.GetData(OwnershipKey) is not object[] owned || owned.Length != 3)
            return false;

        if (!ReferenceEquals(owned[0], service) || !ReferenceEquals(owned[1], active) || owned[2] == null)
        {
            if (!ReferenceEquals(owned[1], active))
                AppDomain.CurrentDomain.SetData(OwnershipKey, null);

            return false;
        }

        _service = service;
        _profile = active;
        _before = owned[2];
        _applied = true;
        StudioLog.Info("recovered studio lighting from an earlier session");
        if (!restore)
            return true;

        Restore("disabled (recovered from an earlier session)");
        return false;
    }

    private void StoreOwnership() =>
        AppDomain.CurrentDomain.SetData(OwnershipKey, _applied ? new object?[] { _service, _profile, _before } : null);

    private bool Restore(string reason)
    {
        ReleaseSuns();
        try
        {
            if (!_applied || _service == null || _before == null)
            {
                Clear();
                return true;
            }

            if (!ReferenceEquals(Rf.Get(_service, "_activeFrameConfig"), _profile))
            {
                Forget("active frame was replaced; " + reason);
                return true;
            }

            Invoke(FrameSetter(_service), _service, _before);
            if (!ReferenceEquals(Rf.Get(_service, "_activeFrameConfig"), _before))
                throw new InvalidOperationException("Original frame readback failed");

            StudioLog.Info("RESTORED original frame settings: " + reason);
            Clear();
            SetStatus(_enabled ? Waiting : "Disabled in settings");
            return true;
        }
        catch (Exception error)
        {
            StudioLog.Info("restore failed: " + error.GetType().Name + ": " + error.Message);
            SetStatus("Restore failed: exit and restart SE2 before continuing (" + error.GetType().Name + ")");
            return false;
        }
    }

    private void Forget(string reason)
    {
        StudioLog.Info("RELEASED saved frame settings: " + reason);
        Clear();
    }

    private void Clear()
    {
        _service = null;
        _before = null;
        _profile = null;
        _applied = false;
        StoreOwnership();
    }

    private void SetStatus(string status)
    {
        if (Status == status)
            return;

        Status = status;
        StudioLog.Info(status);
    }

    private string AppliedStatus() => _unavailable.Count == 0
        ? "Applied: studio lighting"
        : "Applied: studio lighting (not available in this build: " + string.Join(", ", _unavailable) + ")";

    // ---- Key direction (sun override) ----

    private void TickSun(Session? session)
    {
        if (!ReferenceEquals(session, _sunSession))
        {
            _sunSession = session;
            _ownedSuns.Clear();
            _sunCountdown = 0;
        }

        if (--_sunCountdown > 0)
            return;

        _sunCountdown = SunCheckFrames;
        bool want = _values.FixedKeyDirection;
        foreach (ISunDebug sun in Suns(session))
        {
            if (want)
            {
                sun.Override(_values.KeyAzimuth, _values.KeyElevation);
                if (_ownedSuns.Add(sun))
                    StudioLog.Debug("key direction held on " + sun.GetType().Name);
            }
            else if (_ownedSuns.Remove(sun))
            {
                sun.ResetOverride();
            }
        }
    }

    private void ReleaseSuns()
    {
        foreach (object sun in _ownedSuns)
        {
            try
            {
                ((ISunDebug)sun).ResetOverride();
            }
            catch (Exception)
            {
                // Its session is gone.
            }
        }

        _ownedSuns.Clear();
    }

    /// <summary>The sun render components of the client and the in-process server session (one per session).</summary>
    private static List<ISunDebug> Suns(Session? client)
    {
        var suns = new List<ISunDebug>();
        Type? type = SunType();
        if (type == null)
            return suns;

        foreach (Session? session in new[] { client, StudioScene.Server })
        {
            if (Rf.SessionComponent(session, type) is ISunDebug sun && !suns.Contains(sun))
                suns.Add(sun);
        }

        return suns;
    }

    private static Type? SunType() =>
        Rf.TypeOrNull("Keen.VRage.Render.SessionComponents.SunRenderSessionComponent", "VRage.Render");

    // ---- Frame profile ----

    /// <summary>RenderEngineComponent.Instance.RenderSettingsManipulator, or null before the renderer exists.</summary>
    private static object? Service()
    {
        Type engineType = Rf.TypeOf("Keen.VRage.Render.EngineComponents.RenderEngineComponent", "VRage.Render");
        object? engine = Rf.GetStatic(engineType, "Instance");
        return engine == null ? null : Rf.TryGetValue(engine, "RenderSettingsManipulator");
    }

    /// <summary>One place maps values onto a clone of the world baseline. Each setting fails alone.</summary>
    private object BuildProfile(object baseline, LightingValues v)
    {
        object profile = Rf.ShallowClone(baseline);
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
            Optional("AmbientLightColor", () => SetGrey(section, "AmbientLightColor", v.AmbientByte));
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
                float world = Rf.TryGetValue(Rf.TryGetValue(baseline, "PostProcess"), "LuminanceExposure") is float f ? f : 0f;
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
                StudioLog.Info("setting skipped (" + name + "): " + error.Message);
        }
    }

    /// <summary>ColorSRGB.PackedValue holds R in the low byte (ABGR).</summary>
    private static void SetGrey(object section, string key, byte grey) =>
        UpdateSection(section, key, color => Set(color, "PackedValue", 0xFF000000u | ((uint)grey << 16) | ((uint)grey << 8) | grey));

    private static MethodInfo FrameSetter(object service)
    {
        foreach (MethodInfo m in service.GetType().GetMethods(Rf.Any))
        {
            ParameterInfo[] ps = m.GetParameters();
            if (m.Name == "SetSettings" && ps.Length == 1 && ps[0].ParameterType.Name == "FrameSettingsConfiguration")
                return m;
        }

        throw new MissingMemberException(service.GetType().Name, "SetSettings(FrameSettingsConfiguration)");
    }

    private static void Invoke(MethodInfo method, object target, object? argument)
    {
        try
        {
            method.Invoke(target, new[] { argument });
        }
        catch (TargetInvocationException e) when (e.InnerException != null)
        {
            throw e.InnerException;
        }
    }

    // Change the boxed struct, or clone a nested reference, and assign it back.
    private static void UpdateSection(object parent, string key, Action<object> change)
    {
        object original = Rf.TryGetValue(parent, key) ?? throw new InvalidOperationException("Section not present: " + key);
        object section = original.GetType().IsValueType ? original : Rf.ShallowClone(original);
        change(section);
        Set(parent, key, section);
    }

    private static void Set(object target, string key, object value)
    {
        MemberInfo m = Rf.Member(target.GetType(), key) ?? throw new InvalidOperationException("Field not present: " + target.GetType().Name + "." + key);
        if (m is PropertyInfo p && p.CanWrite)
        {
            p.SetValue(target, ConvertValue(value, p.PropertyType));
            return;
        }

        if (m is FieldInfo f && !f.IsInitOnly)
        {
            f.SetValue(target, ConvertValue(value, f.FieldType));
            return;
        }

        throw new InvalidOperationException("Writable field/property unavailable: " + target.GetType().Name + "." + key);
    }

    private static object ConvertValue(object value, Type targetType)
    {
        Type underlying = Nullable.GetUnderlyingType(targetType) ?? targetType;
        if (underlying.IsInstanceOfType(value))
            return value;

        return Convert.ChangeType(value, underlying, CultureInfo.InvariantCulture);
    }
}
