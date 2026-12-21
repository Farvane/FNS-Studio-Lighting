// FNS mod UI kit: work that must run just before the game handles input (InputDeviceManager.OnBeforeProcessInput, the
// start of the engine's input job, FrameUpdateSystem.VRageInputJob). That job runs outside the session's scene tick, as
// the game's own key handlers do. Switching the player's camera mode (first / third person) belongs here: done inside
// the scene tick (from the kit's frame job, or a job group ordered before RenderSubmissionBegin) the switch removed the
// old camera entity while the scene's jobs ran, and the render thread crashed ("owt.RefCount >= 0"; FNS PiP, 2026-12-18).
// VRage.Input is not a script reference, so the event is reached by reflection. Client-only; nothing is saved.
#nullable enable
using System;
using System.Collections.Generic;
using System.Reflection;

namespace Fns.ModUi;

/// <summary>Runs registered actions each frame just before the game handles input (main thread).</summary>
public static class FnsInput
{
    private static readonly List<Action> Actions = new List<Action>();
    private static object? _manager;
    private static EventInfo? _event;
    private static Delegate? _handler;

    /// <summary>
    /// Runs <paramref name="action"/> before every input frame from now on, also in the main menu and in later worlds
    /// (until <see cref="Remove"/> or the mod's scripts are released): an action must check its own state is still valid. Returns false when the input manager cannot be
    /// reached. An action that throws is logged once and stays registered; it can never break the game's input.
    /// </summary>
    public static bool BeforeInput(Action action)
    {
        if (!Actions.Contains(action))
            Actions.Add(action);

        return Ensure();
    }

    /// <summary>Stops running <paramref name="action"/>.</summary>
    public static void Remove(Action action) => Actions.Remove(action);

    private static bool Ensure()
    {
        if (_handler != null)
            return true;

        try
        {
            Type manager = FnsReflect.Type("Keen.VRage.Input.InputDeviceManager", "VRage.Input");
            object? instance = manager.GetProperty("Instance", BindingFlags.Public | BindingFlags.Static | BindingFlags.FlattenHierarchy)?.GetValue(null);
            EventInfo? input = manager.GetEvent("OnBeforeProcessInput", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
            if (instance == null || input?.EventHandlerType == null)
                return false;

            Delegate handler = Delegate.CreateDelegate(input.EventHandlerType, typeof(FnsInput).GetMethod(nameof(Run), BindingFlags.NonPublic | BindingFlags.Static)!);
            input.AddEventHandler(instance, handler);
            _manager = instance;
            _event = input;
            _handler = handler;
            FnsReload.Released -= Unhook;
            FnsReload.Released += Unhook;      // the next copy of these scripts hooks itself
            return true;
        }
        catch (Exception ex)
        {
            FnsUi.Session.LogOnce("input-hook", "before-input hook not installed: " + ex.Message);
            return false;
        }
    }

    private static void Unhook()
    {
        try
        {
            if (_manager != null && _event != null && _handler != null)
                _event.RemoveEventHandler(_manager, _handler);
        }
        catch (Exception)
        {
            // best effort: the game is unloading this mod
        }

        _handler = null;
        Actions.Clear();
    }

    // The input manager's event (one argument: the manager).
    private static void Run(object manager)
    {
        for (int i = 0; i < Actions.Count; i++)
        {
            try
            {
                Actions[i]();
            }
            catch (Exception ex)
            {
                FnsUi.Session.LogOnce("input:" + ex.GetType().Name, "before-input fault " + ex.GetType().Name + ": " + ex.Message);
            }
        }
    }
}
