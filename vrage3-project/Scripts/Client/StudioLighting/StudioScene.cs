// FNS Studio Lighting (vanilla mod): what the mod reads from the running game: the client and server sessions, the loaded
// world's identity, the render camera and the grids around it. Port of the plugin's ClientPlugin/StudioScene.cs, with
// every Game2 type reached by reflection. Everything returns null instead of throwing when no world is loaded.
#nullable enable
using System;
using System.Collections.Generic;
using System.Reflection;
using Fns.ModUi;
using Keen.VRage.Core;
using Keen.VRage.Core.Game.Components;
using Keen.VRage.Core.Game.GameSystems.Gravity;
using Keen.VRage.Core.Game.Systems;
using Keen.VRage.DCS.Components;
using Keen.VRage.Library.Mathematics;
using Keen.VRage.Library.Threading;
using Keen.VRage.Library.Utils;

namespace Farvane.StudioLighting.Mod;

/// <summary>A grid's world centre, up axis, forward axis and bounding radius (metres).</summary>
internal sealed class GridView
{
    public GridView(Entity grid, string name, Vector3D centre, Vector3 up, Vector3 forward, double radius)
    {
        Grid = grid;
        Name = name;
        Centre = centre;
        Up = up;
        Forward = forward;
        Radius = radius;
    }

    public Entity Grid { get; }

    public string Name { get; }

    public Vector3D Centre { get; }

    public Vector3 Up { get; }

    public Vector3 Forward { get; }

    public double Radius { get; }
}

/// <summary>Game reads (UI thread).</summary>
internal static class StudioScene
{
    private const string Game2Simulation = "Game2.Simulation";
    private const string Game2Client = "Game2.Client";

    /// <summary>The client session the kit runs in.</summary>
    public static Session? Client => FnsUi.Session.GameSession;

    /// <summary>The in-process server session (single player or hosting), or null.</summary>
    public static Session? Server => App() is { } app ? Rf.TryGetValue(app, "ServerSession") as Session : null;

    /// <summary>Keen.Game2.GameAppComponent from the engine, or null.</summary>
    public static object? App()
    {
        object? engine = Singleton<VRageCore>.Instance?.Engine;
        Type? appType = Rf.TypeOrNull("Keen.Game2.GameAppComponent", "SpaceEngineers2") ?? FindType("Keen.Game2.GameAppComponent");
        if (engine == null || appType == null)
            return null;

        foreach (MethodInfo m in engine.GetType().GetMethods(BindingFlags.Instance | BindingFlags.Public))
        {
            if (m.Name == "Get" && m.IsGenericMethodDefinition && m.GetGenericArguments().Length == 1 && m.GetParameters().Length == 1)
                return m.MakeGenericMethod(appType).Invoke(engine, new object[] { default(StringId) });
        }

        return null;
    }

    /// <summary>
    /// True while <paramref name="app"/> loads or leaves a world (GameAppComponent._isTransitioning). Leaving sets it
    /// before the save wait and the last frames of the old session. False when the game moved the flag.
    /// </summary>
    public static bool Transitioning(object? app) =>
        Rf.TryGetValue(app, "_isTransitioning") is AtomicFlag flag && flag.IsSet;

    /// <summary>The loaded world: its persistent id and save name, or null until the save info has replicated.</summary>
    public static (string Id, string Name)? World()
    {
        Type? infoType = Rf.TypeOrNull("Keen.Game2.Simulation.RuntimeSystems.Saves.GameSaveInfoSessionComponent", Game2Simulation);
        if (infoType == null)
            return null;

        foreach (Session? session in new[] { Client, Server })
        {
            object? info = Rf.SessionComponent(session, infoType);
            if (info == null || Rf.TryGetValue(info, "PersistentID") is not Guid id || id == Guid.Empty)
                continue;

            string name = Rf.TryGetValue(info, "SaveName") as string ?? string.Empty;
            return (id.ToString("D"), string.IsNullOrWhiteSpace(name) ? "Unnamed world" : name);
        }

        return null;
    }

    /// <summary>The client entity with this debug name ("CompositeRenderCamera", "Character", ...), or null.</summary>
    public static Entity? Entity(string debugName)
    {
        Session? session = Client;
        if (session == null)
            return null;

        foreach (Entity e in session.Entities)
            if (e.DebugName == debugName)
                return e;

        return null;
    }

    /// <summary>The render camera's CameraComponent (Game2.Client), or null.</summary>
    public static object? Camera()
    {
        Type? type = Rf.TypeOrNull("Keen.Game2.Client.GameSystems.CameraSystems.CameraComponent", Game2Client);
        return type == null ? null : Rf.Component(Entity("CompositeRenderCamera"), type);
    }

    public static WorldTransform? CameraTransform() =>
        Entity("CompositeRenderCamera")?.TryGet<WorldTransformComponent>(default)?.WorldTransform;

    /// <summary>The grid the camera looks at: the closest to the view ray within 30 degrees, else the nearest.</summary>
    public static GridView? LookedAtGrid()
    {
        Session? session = Client;
        Type? gridType = Rf.TypeOrNull("Keen.Game2.Simulation.WorldObjects.CubeGrids.CubeGridComponent", Game2Simulation);
        if (session == null || gridType == null || CameraTransform() is not { } camera)
            return null;

        Vector3 forward = Vector3.Transform(new Vector3(0, 0, -1), camera.Orientation);
        GridView? best = null;
        double bestScore = double.MaxValue;
        foreach (Entity e in session.Entities)
        {
            object? grid = Rf.Component(e, gridType);
            if (grid == null || Rf.TryGetValue(grid, "GridClosing") is true)
                continue;

            GridView? view = View(e, grid);
            if (view == null)
                continue;

            Vector3D to = view.Centre - camera.Position;
            double distance = to.Length();
            if (distance > 2000)
                continue;

            double angle = distance < 1e-3 ? 0 : Math.Acos(Math.Clamp(Vector3D.Dot(to / distance, new Vector3D(forward)), -1, 1));
            // Prefer grids in front of the camera; among them the nearest edge.
            double score = (angle < Math.PI / 6 ? 0 : 1e6) + Math.Max(0, distance - view.Radius);
            if (score >= bestScore)
                continue;

            bestScore = score;
            best = view;
        }

        return best;
    }

    private static GridView? View(Entity entity, object grid)
    {
        MethodInfo? bounds = grid.GetType().GetMethod("ComputeBoundingBox", Rf.Any, null, Type.EmptyTypes, null);
        if (bounds?.Invoke(grid, null) is not BoundingBoxI box || box.Min.X > box.Max.X)
            return null;

        const float c = 0.25f;
        Vector3 min = new Vector3(box.Min.X - 0.5f, box.Min.Y - 0.5f, box.Min.Z - 0.5f) * c;
        Vector3 max = new Vector3(box.Max.X + 0.5f, box.Max.Y + 0.5f, box.Max.Z + 0.5f) * c;
        Vector3 local = (min + max) * 0.5f;
        if (entity.TryGet<WorldTransformComponent>(default)?.WorldTransform is not { } wt)
            return null;

        Vector3D centre = wt.Position + new Vector3D(Vector3.Transform(local, wt.Orientation));
        Vector3 up = Vector3.Transform(Vector3.UnitY, wt.Orientation);
        Vector3 fwd = Vector3.Transform(new Vector3(0, 0, -1), wt.Orientation);
        string name = Rf.TryGetValue(grid, "DisplayName")?.ToString() ?? string.Empty;
        return new GridView(entity, string.IsNullOrWhiteSpace(name) ? "Grid" : name, centre, up, fwd, (max - min).Length() * 0.5);
    }

    /// <summary>"Up" at a grid: against gravity on the grid or the local character, else the grid's own up (zero-g).</summary>
    public static Vector3 UpAt(GridView grid)
    {
        foreach (Entity? entity in new[] { grid.Grid, Entity("Character") })
        {
            if (entity == null || !entity.Data.TryGet<GravityEffectData>(out GravityEffectData gravity))
                continue;

            if (gravity.GravitySum.LengthSquared() > 0.01f)
                return -Vector3.Normalize(gravity.GravitySum);
        }

        return grid.Up;
    }

    /// <summary>The look-at orientation for a camera at <paramref name="from"/> facing <paramref name="to"/>.</summary>
    public static Quaternion LookAt(Vector3D from, Vector3D to, Vector3 up)
    {
        Vector3D d = to - from;
        Vector3 forward = Vector3.Normalize(new Vector3((float)d.X, (float)d.Y, (float)d.Z));
        if (Math.Abs(Vector3.Dot(forward, up)) > 0.999f)
            up = Math.Abs(forward.Y) < 0.9f ? Vector3.UnitY : Vector3.UnitX;

        return Quaternion.CreateFromForwardUp(forward, up);
    }

    /// <summary>Hides (or restores) the local character in the main view, as the plugin does.</summary>
    public static void HideCharacter(bool hide)
    {
        Entity? character = Entity("Character");
        Type? strategyType = Rf.TypeOrNull("Keen.Game2.Client.WorldObjects.Character.CharacterRenderStrategyComponent", Game2Client);
        if (character == null || strategyType == null)
            return;

        var strategies = new List<object>();
        if (Rf.TryGetValue(character, "Components") is System.Collections.IEnumerable components)
            foreach (object? c in components)
                if (c != null && strategyType.IsInstanceOfType(c))
                    strategies.Add(c);

        if (hide)
        {
            foreach (object s in strategies)
                Rf.Call(s, "SetHiddenInMainView", true);

            return;
        }

        if (strategies.Count == 2)
        {
            string mode = ActiveCameraName();
            bool firstPerson = mode.IndexOf("FirstPerson", StringComparison.Ordinal) >= 0;
            Rf.Call(strategies[0], "SetHiddenInMainView", firstPerson);
            Rf.Call(strategies[1], "SetHiddenInMainView", !firstPerson);
        }
        else
        {
            foreach (object s in strategies)
                Rf.Call(s, "SetHiddenInMainView", false);
        }
    }

    private static string ActiveCameraName()
    {
        Type? systemType = Rf.TypeOrNull("Keen.Game2.Client.GameSystems.CameraSystems.CameraSystemComponent", Game2Client);
        object? system = systemType == null ? null : Rf.Component(Entity("CompositeController"), systemType);
        object? controller = Rf.TryGetValue(system, "ActiveCameraController");
        return Rf.TryGetValue(controller, "DebugName") as string ?? string.Empty;
    }

    private static Type? FindType(string fullName)
    {
        foreach (Assembly assembly in AppDomain.CurrentDomain.GetAssemblies())
        {
            Type? t = assembly.GetType(fullName, false);
            if (t != null)
                return t;
        }

        return null;
    }
}
