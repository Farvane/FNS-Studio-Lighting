using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using Keen.Game2.Client.GameSystems.CameraSystems;
using Keen.Game2.Simulation.RuntimeSystems.Saves;
using Keen.Game2.Simulation.WorldObjects.CubeGrids;
using Keen.VRage.Core;
using Keen.VRage.Core.Game.Components;
using Keen.VRage.Core.Game.Systems;
using Keen.VRage.DCS.Components;
using Keen.VRage.Library.Mathematics;
using Keen.VRage.Library.Utils;

namespace Farvane.StudioLighting;

/// <summary>
/// What Studio Lighting reads from the running game: the client and server sessions, the loaded world's identity,
/// the render camera and the grids around it. Everything returns null instead of throwing when no world is loaded.
/// Camera recipe as verified for FNS Dev MCP's camera tool (2026-11-15): the "CompositeRenderCamera" entity's
/// CameraComponent; SetTransformOverride places the view, null releases it.
/// </summary>
internal static class StudioScene
{
    private const BindingFlags Instance = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance;
    private static readonly MethodInfo? BoundsMethod = AccessTools.Method(typeof(CubeGridComponent), "ComputeBoundingBox", Type.EmptyTypes);

    private static object? App()
    {
        var engine = Singleton<VRageCore>.Instance?.Engine;
        var appType = AccessTools.TypeByName("Keen.Game2.GameAppComponent");
        if (engine is null || appType is null) return null;
        var get = AccessTools.FirstMethod(engine.GetType(), m => m.Name == "Get" && m.IsGenericMethodDefinition &&
            m.GetGenericArguments().Length == 1 && m.GetParameters().Length == 1);
        return get?.MakeGenericMethod(appType).Invoke(engine, new object[] { default(StringId) });
    }

    private static Session? SessionNamed(string property) =>
        App() is { } app ? app.GetType().GetProperty(property, Instance)?.GetValue(app) as Session : null;

    public static Session? Client => SessionNamed("ClientSession");
    public static Session? Server => SessionNamed("ServerSession");

    /// <summary>The loaded world: its persistent id (survives renames and save-as copies keep it) and save name.</summary>
    public static (string Id, string Name)? World()
    {
        foreach (var session in new[] { Client, Server })
        {
            if (session?.SessionComponents.TryGet<GameSaveInfoSessionComponent>() is not { } info) continue;
            if (info.PersistentID == Guid.Empty) continue;
            return (info.PersistentID.ToString("D"), string.IsNullOrWhiteSpace(info.SaveName) ? "Unnamed world" : info.SaveName);
        }
        return null;
    }

    public static Entity? Entity(string debugName) => Client?.Entities.FirstOrDefault(e => e.DebugName == debugName);

    public static CameraComponent? Camera() => Entity("CompositeRenderCamera")?.TryGet<CameraComponent>(default);

    public static WorldTransform? CameraTransform() =>
        Entity("CompositeRenderCamera")?.TryGet<WorldTransformComponent>(default)?.WorldTransform;

    /// <summary>A grid's world centre, up axis, forward axis and bounding radius (metres).</summary>
    public sealed record GridView(Entity Grid, string Name, Vector3D Centre, Vector3 Up, Vector3 Forward, double Radius);

    /// <summary>The grid the camera looks at: the closest to the view ray within 30 degrees, else the nearest.</summary>
    public static GridView? LookedAtGrid()
    {
        if (Client is not { } session || CameraTransform() is not { } camera) return null;
        var forward = Vector3.Transform(new Vector3(0, 0, -1), camera.Orientation);
        GridView? best = null;
        var bestScore = double.MaxValue;
        foreach (var e in session.Entities)
        {
            if (e.TryGet<CubeGridComponent>(default) is not { GridClosing: false } grid) continue;
            if (View(e, grid) is not { } view) continue;
            var to = view.Centre - camera.Position;
            var distance = to.Length();
            if (distance > 2000) continue;
            var angle = distance < 1e-3 ? 0 : Math.Acos(Math.Clamp(Vector3D.Dot(to / distance, new Vector3D(forward)), -1, 1));
            // Prefer grids in front of the camera; among them the nearest edge.
            var score = (angle < Math.PI / 6 ? 0 : 1e6) + Math.Max(0, distance - view.Radius);
            if (score >= bestScore) continue;
            bestScore = score;
            best = view;
        }
        return best;
    }

    private static GridView? View(Entity entity, CubeGridComponent grid)
    {
        // Non-public in 4.0.0.3169 (the MCP camera tool calls it the same way).
        if (BoundsMethod?.Invoke(grid, null) is not BoundingBoxI box) return null;
        if (box.Min.X > box.Max.X) return null;
        const float c = 0.25f;
        var min = new Vector3(box.Min.X - 0.5f, box.Min.Y - 0.5f, box.Min.Z - 0.5f) * c;
        var max = new Vector3(box.Max.X + 0.5f, box.Max.Y + 0.5f, box.Max.Z + 0.5f) * c;
        var local = (min + max) * 0.5f;
        var world = entity.TryGet<WorldTransformComponent>(default)?.WorldTransform;
        if (world is not { } wt) return null;
        var centre = wt.Position + new Vector3D(Vector3.Transform(local, wt.Orientation));
        var up = Vector3.Transform(Vector3.UnitY, wt.Orientation);
        var forward = Vector3.Transform(new Vector3(0, 0, -1), wt.Orientation);
        var name = grid.DisplayName.ToString();
        return new GridView(entity, string.IsNullOrWhiteSpace(name) ? "Grid" : name, centre, up, forward, (max - min).Length() * 0.5);
    }

    /// <summary>
    /// "Up" at a grid: against gravity (GravityEffectData.GravitySum, world space) on the grid or else the local character,
    /// the grid's own up axis in zero-g.
    /// </summary>
    public static Vector3 UpAt(GridView grid)
    {
        foreach (var entity in new[] { grid.Grid, Entity("Character") })
        {
            if (entity is null || !entity.Data.TryGet<Keen.VRage.Core.Game.GameSystems.Gravity.GravityEffectData>(out var gravity)) continue;
            if (gravity.GravitySum.LengthSquared() > 0.01f) return -Vector3.Normalize(gravity.GravitySum);
        }
        return grid.Up;
    }

    /// <summary>The look-at orientation for a camera at <paramref name="from"/> facing <paramref name="to"/>, with <paramref name="up"/> kept up.</summary>
    public static Quaternion LookAt(Vector3D from, Vector3D to, Vector3 up)
    {
        var d = to - from;
        var forward = Vector3.Normalize(new Vector3((float)d.X, (float)d.Y, (float)d.Z));
        if (Math.Abs(Vector3.Dot(forward, up)) > 0.999f) up = Math.Abs(forward.Y) < 0.9f ? Vector3.UnitY : Vector3.UnitX;
        return Quaternion.CreateFromForwardUp(forward, up);
    }

    /// <summary>
    /// Hides (or restores) the local character in the main view, as the MCP camera tool does: restoring follows the
    /// game's layout (first person shows strategy 1 only, third person strategy 0).
    /// </summary>
    public static void HideCharacter(bool hide)
    {
        if (Entity("Character") is not { } character) return;
        var field = typeof(Entity).GetField("Components", Instance);
        if (field?.GetValue(character) is not ImmutableArray<Component> components) return;
        var strategies = components.OfType<Keen.Game2.Client.WorldObjects.Character.CharacterRenderStrategyComponent>().ToList();
        if (hide)
        {
            foreach (var s in strategies) s.SetHiddenInMainView(true);
            return;
        }
        if (strategies.Count == 2)
        {
            var mode = Entity("CompositeController")?.TryGet<CameraSystemComponent>(default)?.ActiveCameraController?.DebugName ?? "";
            var firstPerson = mode.Contains("FirstPerson", StringComparison.Ordinal);
            strategies[0].SetHiddenInMainView(firstPerson);
            strategies[1].SetHiddenInMainView(!firstPerson);
        }
        else foreach (var s in strategies) s.SetHiddenInMainView(false);
    }
}
