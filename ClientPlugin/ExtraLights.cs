using System;
using Avalonia.Threading;
using Keen.VRage.Core;
using Keen.VRage.Core.Game.Systems;
using Keen.VRage.Library.Diagnostics;
using Keen.VRage.Library.Mathematics;
using Keen.VRage.Render.Contracts;
using Keen.VRage.Render.EngineComponents;

namespace Farvane.StudioLighting;

/// <summary>
/// Fill and rim lights: two plugin point lights (RenderContracts.CreatePointLightEntity) on their own render roots.
/// The fill sits just above the camera and follows it; the rim sits behind the looked-at grid, on the far side from
/// the camera, so its silhouette gets an edge. Local client only. Removed when studio lighting turns off, the world
/// changes or the plugin unloads.
/// </summary>
internal sealed class ExtraLights : IDisposable
{
    private const string Label = "[FNS Studio Lighting] ";
    /// <summary>Radiant intensity per slider step (calibrated in game, see README).</summary>
    internal const float IntensityPerStep = 4000f;

    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromMilliseconds(33) };
    private (RootEntity Root, PointLightEntity Light)? _fill, _rim;
    private Session? _session;
    private float _fillStrength, _rimStrength;
    private bool _failed;
    private StudioScene.GridView? _rimTarget;
    private DateTime _rimTargetAt;

    public ExtraLights() => _timer.Tick += (_, _) => Update();

    /// <summary>Why the lights are unavailable, or null.</summary>
    public string? Problem { get; private set; }

    public void Set(bool enabled, float fill, float rim)
    {
        _fillStrength = enabled ? fill : 0;
        _rimStrength = enabled ? rim : 0;
        if (_fillStrength <= 0 && _rimStrength <= 0)
        {
            _timer.Stop();
            Remove();
            return;
        }
        if (_failed) return;
        Update();
        if (!_timer.IsEnabled) _timer.Start();
    }

    private void Update()
    {
        try
        {
            var session = StudioScene.Client;
            if (!ReferenceEquals(session, _session))
            {
                // A new world (or none): the old render entities belong to the old scene.
                Remove();
                _session = session;
            }
            if (session is null || StudioScene.CameraTransform() is not { } camera) return;
            var up = Vector3.Transform(Vector3.UnitY, camera.Orientation);
            Place(ref _fill, "FNS fill light", _fillStrength, camera.Position + new Vector3D(up * 0.6f));
            var rimAt = (Vector3D?)null;
            // Re-pick the rim's grid twice a second, not every frame.
            if (_rimStrength > 0 && DateTime.UtcNow - _rimTargetAt > TimeSpan.FromMilliseconds(500))
            {
                _rimTarget = StudioScene.LookedAtGrid();
                _rimTargetAt = DateTime.UtcNow;
            }
            if (_rimStrength > 0 && _rimTarget is { } grid)
            {
                var away = grid.Centre - camera.Position;
                var length = away.Length();
                var direction = length < 1e-3 ? new Vector3D(grid.Forward) : away / length;
                rimAt = grid.Centre + direction * (grid.Radius * 1.2 + 2) + new Vector3D(grid.Up) * (grid.Radius * 0.6);
            }
            Place(ref _rim, "FNS rim light", rimAt is null ? 0 : _rimStrength, rimAt ?? camera.Position);
        }
        catch (Exception error)
        {
            _failed = true;
            _timer.Stop();
            Remove();
            Problem = "Fill and rim lights unavailable in this game build (" + error.GetType().Name + ")";
            Log.Default.WriteLine(Label + Problem + ": " + error);
        }
    }

    private static void Place(ref (RootEntity Root, PointLightEntity Light)? slot, string name, float strength, Vector3D at)
    {
        if (strength <= 0)
        {
            Dispose(ref slot);
            return;
        }
        var transform = new WorldTransform(at, Quaternion.Identity);
        var color = new ColorLinear(strength * IntensityPerStep, strength * IntensityPerStep, strength * IntensityPerStep, 1f);
        if (slot is { } existing)
        {
            existing.Root.UpdateTransform(in transform);
            existing.Light.SetParameters(color, null!);
            return;
        }
        var contracts = RenderEngineComponent.Instance.RenderContracts;
        var root = contracts.CreateRootEntity(name, in transform);
        var light = contracts.CreatePointLightEntity(name, color, RelativeTransform.Identity, root, castShadows: false);
        slot = (root, light);
    }

    private static void Dispose(ref (RootEntity Root, PointLightEntity Light)? slot)
    {
        if (slot is not { } s) return;
        slot = null;
        try { s.Light.Dispose(); } catch (Exception) { /* already gone with its scene */ }
        try { s.Root.Dispose(); } catch (Exception) { /* already gone with its scene */ }
    }

    private void Remove()
    {
        Dispose(ref _fill);
        Dispose(ref _rim);
    }

    public void Dispose()
    {
        _timer.Stop();
        Remove();
    }
}
