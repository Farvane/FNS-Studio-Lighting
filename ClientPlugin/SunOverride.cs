using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Reflection;
using HarmonyLib;
using Keen.VRage.Library.Diagnostics;

namespace Farvane.StudioLighting;

/// <summary>
/// Fixed key-light direction. A prefix on SunRenderSessionComponent.UpdateSun (the per-frame
/// job that copies the world sun into render settings) calls the component's own debug
/// Override(azimuth, elevation) in degrees. Render-only and never saved. Because it runs every
/// frame, it survives world loads with no lifecycle hooks. It resets only an override it set,
/// so another tool's override (FNS Dev MCP lookdev_sun) is left alone while this one is off.
/// </summary>
internal static class SunOverride
{
    private const string Label = "[FNS Studio Lighting] ";
    private sealed record Direction(float Azimuth, float Elevation);

    private static volatile Direction? _desired;
    // The client and server sessions may each run a sun component; reset every one we override.
    private static readonly HashSet<object> _owned = new(ReferenceEqualityComparer.Instance);
    private static readonly HashSet<object> _seen = new(ReferenceEqualityComparer.Instance);
    private static readonly object _gate = new();
    private static MethodInfo? _override;
    private static MethodInfo? _reset;

    public static bool Available { get; private set; }

    public static void Install(Harmony harmony)
    {
        try
        {
            var type = AccessTools.TypeByName("Keen.VRage.Render.SessionComponents.SunRenderSessionComponent")
                ?? throw new InvalidOperationException("sun component type not found");
            var update = AccessTools.Method(type, "UpdateSun")
                ?? throw new InvalidOperationException("UpdateSun not found");
            _override = AccessTools.Method(type, "Override", new[] { typeof(float), typeof(float) })
                ?? throw new InvalidOperationException("Override(float, float) not found");
            _reset = AccessTools.Method(type, "ResetOverride", Type.EmptyTypes)
                ?? throw new InvalidOperationException("ResetOverride() not found");
            harmony.Patch(update, prefix: new HarmonyMethod(AccessTools.Method(typeof(SunOverride), nameof(BeforeUpdateSun))));
            Available = true;
        }
        catch (Exception error)
        {
            Available = false;
            Log.Default.WriteLine(Label + "fixed key direction unavailable: " + error.Message);
        }
    }

    /// <summary>Null gives the sun back to the world on the next frame.</summary>
    public static void Set(float? azimuth, float? elevation) =>
        _desired = azimuth is { } a && elevation is { } e ? new Direction(a, e) : null;

    /// <summary>On leaving a world: stop overriding and drop the old session's component.</summary>
    public static void Release()
    {
        _desired = null;
        lock (_gate)
        {
            _owned.Clear();
            _seen.Clear();
        }
    }

    private static void BeforeUpdateSun(object __instance)
    {
        try
        {
            var want = _desired;
            bool reset;
            lock (_gate)
            {
                // One line per component proves the patch fires and counts the instances.
                if (_seen.Add(__instance))
                    Log.Default.WriteLine(Label + "sun component seen: " + __instance.GetType().Name + "#" +
                        RuntimeHelpers.GetHashCode(__instance) + " (" + _seen.Count + " this session)");
                if (want is not null) _owned.Add(__instance);
                reset = want is null && _owned.Remove(__instance);
            }
            if (want is not null) _override!.Invoke(__instance, new object[] { want.Azimuth, want.Elevation });
            else if (reset) _reset!.Invoke(__instance, null);
        }
        catch (Exception error)
        {
            _desired = null;
            Available = false;
            Log.Default.WriteLine(Label + "key direction override failed: " + error.GetType().Name);
        }
    }
}
