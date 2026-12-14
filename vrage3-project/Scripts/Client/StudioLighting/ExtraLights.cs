// FNS Studio Lighting (vanilla mod): fill and rim lights. Port of the plugin's ClientPlugin/ExtraLights.cs: two point
// lights (RenderContracts.CreatePointLightEntity, reached by reflection) on their own render roots. The fill sits just
// above the camera and follows it; the rim sits behind the looked-at grid, on the far side from the camera. Local client
// only. Removed when studio lighting turns off or the world changes. Driven from the frame tick (every 2nd frame).
#nullable enable
using System;
using System.Reflection;
using Keen.VRage.Core;
using Keen.VRage.Core.Game.Systems;
using Keen.VRage.Library.Mathematics;

namespace Farvane.StudioLighting.Mod;

/// <summary>The fill and rim lights (UI thread).</summary>
internal sealed class ExtraLights
{
    /// <summary>Radiant intensity per slider step (the plugin's calibration).</summary>
    internal const float IntensityPerStep = 2000f;

    private object? _fillRoot, _fillLight, _rimRoot, _rimLight;
    private Session? _session;
    private float _fillStrength, _rimStrength;
    private bool _failed;
    private GridView? _rimTarget;
    private DateTime _rimTargetAt;
    private int _frame;

    /// <summary>Why the lights are unavailable, or null.</summary>
    public string? Problem { get; private set; }

    /// <summary>True while at least one light exists.</summary>
    public bool Active => _fillLight != null || _rimLight != null;

    public void Set(bool enabled, float fill, float rim)
    {
        _fillStrength = enabled ? fill : 0;
        _rimStrength = enabled ? rim : 0;
        if (_fillStrength <= 0 && _rimStrength <= 0)
            Remove();
    }

    public void Tick(Session? session)
    {
        if (_failed)
            return;

        if (!ReferenceEquals(session, _session))
        {
            // A new world (or none): the old render entities belong to the old scene.
            Forget();
            _session = session;
        }

        if ((_fillStrength <= 0 && _rimStrength <= 0) || session == null || (++_frame & 1) != 0)
            return;

        try
        {
            if (StudioScene.CameraTransform() is not { } camera)
                return;

            Vector3 up = Vector3.Transform(Vector3.UnitY, camera.Orientation);
            Place(ref _fillRoot, ref _fillLight, "FNS fill light", _fillStrength, camera.Position + new Vector3D(up * 0.6f));
            Vector3D? rimAt = null;
            // Re-pick the rim's grid twice a second, not every frame.
            if (_rimStrength > 0 && DateTime.UtcNow - _rimTargetAt > TimeSpan.FromMilliseconds(500))
            {
                _rimTarget = StudioScene.LookedAtGrid();
                _rimTargetAt = DateTime.UtcNow;
            }

            if (_rimStrength > 0 && _rimTarget is { } grid)
            {
                Vector3D away = grid.Centre - camera.Position;
                double length = away.Length();
                Vector3D direction = length < 1e-3 ? new Vector3D(grid.Forward) : away / length;
                rimAt = grid.Centre + direction * (grid.Radius * 1.2 + 2) + new Vector3D(grid.Up) * (grid.Radius * 0.6);
            }

            Place(ref _rimRoot, ref _rimLight, "FNS rim light", rimAt == null ? 0 : _rimStrength, rimAt ?? camera.Position);
        }
        catch (Exception error)
        {
            _failed = true;
            Remove();
            Problem = "Fill and rim lights unavailable in this game build (" + error.GetType().Name + ")";
            StudioLog.Info(Problem + ": " + error);
        }
    }

    public void Remove()
    {
        Dispose(ref _fillRoot, ref _fillLight);
        Dispose(ref _rimRoot, ref _rimLight);
    }

    // The scene that owned them is gone: drop the handles without calling into a disposed renderer scene.
    private void Forget()
    {
        Remove();
    }

    private static void Place(ref object? root, ref object? light, string name, float strength, Vector3D at)
    {
        if (strength <= 0)
        {
            Dispose(ref root, ref light);
            return;
        }

        var transform = new WorldTransform(at, Quaternion.Identity);
        var color = new ColorLinear(strength * IntensityPerStep, strength * IntensityPerStep, strength * IntensityPerStep, 1f);
        if (root != null && light != null)
        {
            Rf.Call(root, "UpdateTransform", transform);
            Rf.Call(light, "SetParameters", color, null);
            return;
        }

        object contracts = Contracts();
        root = Rf.Call(contracts, "CreateRootEntity", name, transform)
            ?? throw new InvalidOperationException("CreateRootEntity returned nothing");
        MethodInfo create = Method(contracts.GetType(), "CreatePointLightEntity");
        light = InvokeNamed(create, contracts, new object?[] { name, color, RelativeTransform.Identity, root }, "castShadows", false);
    }

    private static void Dispose(ref object? root, ref object? light)
    {
        object? l = light, r = root;
        light = null;
        root = null;
        try
        {
            if (l is IDisposable dl)
                dl.Dispose();
        }
        catch (Exception)
        {
            // Already gone with its scene.
        }

        try
        {
            if (r is IDisposable dr)
                dr.Dispose();
        }
        catch (Exception)
        {
            // Already gone with its scene.
        }
    }

    /// <summary>RenderEngineComponent.Instance.RenderContracts.</summary>
    internal static object Contracts()
    {
        Type engineType = Rf.TypeOf("Keen.VRage.Render.EngineComponents.RenderEngineComponent", "VRage.Render");
        object engine = Rf.GetStatic(engineType, "Instance") ?? throw new InvalidOperationException("The renderer is not running");
        return Rf.Get(engine, "RenderContracts") ?? throw new InvalidOperationException("Render contracts unavailable");
    }

    private static MethodInfo Method(Type type, string name)
    {
        foreach (MethodInfo m in type.GetMethods(BindingFlags.Instance | BindingFlags.Public))
            if (m.Name == name)
                return m;

        throw new MissingMemberException(type.Name, name);
    }

    /// <summary>Invokes with the first arguments by position, one by name, and every other parameter at its default.</summary>
    internal static object? InvokeNamed(MethodInfo method, object target, object?[] positional, string name, object? value)
    {
        ParameterInfo[] ps = method.GetParameters();
        var args = new object?[ps.Length];
        for (int i = 0; i < ps.Length; i++)
        {
            if (i < positional.Length)
                args[i] = positional[i];
            else if (ps[i].Name == name)
                args[i] = value;
            else if (ps[i].HasDefaultValue && ps[i].RawDefaultValue != null && ps[i].RawDefaultValue is not DBNull)
                args[i] = ps[i].ParameterType.IsEnum ? Enum.ToObject(ps[i].ParameterType, ps[i].RawDefaultValue!) : ps[i].RawDefaultValue;
            else
                args[i] = ps[i].ParameterType.IsValueType && Nullable.GetUnderlyingType(ps[i].ParameterType) == null
                    ? Activator.CreateInstance(ps[i].ParameterType)
                    : null;
        }

        try
        {
            return method.Invoke(target, args);
        }
        catch (TargetInvocationException e) when (e.InnerException != null)
        {
            throw e.InnerException;
        }
    }
}
