// FNS mod UI kit: the host. One per mod (its own Client assembly). Driven every client frame by FnsHook, on the
// UI thread. Finds the mod's IFnsModUiApp, tracks open kit UI (Esc closes the top one), and gives apps the
// client session, the keyboard, toasts and logging.
#nullable enable
using System;
using System.Collections.Generic;
using System.Reflection;
using Keen.VRage.Core.Game.Components;
using Keen.VRage.Core.Game.Systems;
using Keen.VRage.Core.Input;
using Keen.VRage.Library.Diagnostics;

namespace Fns.ModUi;

/// <summary>Something the kit opened that Esc closes.</summary>
public interface IFnsClosable
{
    /// <summary>Closes it (idempotent).</summary>
    void Close();
}

/// <summary>The kit host (one instance per mod session; the KN023 singleton).</summary>
public sealed class FnsUi
{
    /// <summary>This mod's kit host.</summary>
    public static readonly FnsUi Session = new FnsUi();

    /// <summary>Kit version; mod_ui_kit records it in the mod's copy.</summary>
    public const string KitVersion = "0.5.2";

    private const int MaxOnceKeys = 256;

    private readonly HashSet<string> _once = new HashSet<string>(StringComparer.Ordinal);
    private readonly List<IFnsClosable> _open = new List<IFnsClosable>();
    private readonly List<(IDisposable Handle, DateTime Since)> _lingering = new List<(IDisposable, DateTime)>();
    private int _escapeUpFrames;
    private IFnsModUiApp? _app;
    private bool _appSearched;
    private bool _started;
    private bool _escapeWasDown;
    private object? _inGameUi;

    private FnsUi()
    {
    }

    /// <summary>The client session of the last frame (null before the first). It keeps the old session after a world is left
    /// (no frames run in the main menu); a new world replaces it and raises <see cref="SessionChanged"/>.</summary>
    public Session? GameSession { get; private set; }

    /// <summary>The keyboard device, or null when VRage.Input cannot be reached.</summary>
    public IInputDevice? Keyboard { get; private set; }

    /// <summary>The mod's app, once found.</summary>
    public IFnsModUiApp? App => _app;

    /// <summary>The log prefix in use.</summary>
    public string Prefix => _app?.LogPrefix ?? "[FNS] ";

    /// <summary>True while any kit screen or radial is open.</summary>
    public bool AnyOpen => _open.Count > 0;

    /// <summary>True while Esc is held down.</summary>
    public bool EscapeDown => Keyboard is { } keyboard && KeyboardInputs.Escape.IsActive(keyboard);

    /// <summary>True while a closed screen still holds the keyboard until Esc is let go (see <see cref="Release"/>).</summary>
    public bool Lingering => _lingering.Count > 0;

    /// <summary>Writes a log line with the app's prefix.</summary>
    public void Log(string message)
    {
        try
        {
            Keen.VRage.Library.Diagnostics.Log.Default?.Info(Prefix + message);
        }
        catch (Exception)
        {
            // Logging is best effort.
        }
    }

    /// <summary>Writes <paramref name="message"/> the first time <paramref name="key"/> is seen this session.</summary>
    public void LogOnce(string key, string message)
    {
        if (_once.Count >= MaxOnceKeys || !_once.Add(key))
            return;

        Log(message);
    }

    /// <summary>Shows the game's own toast: title = the tool name unless given.</summary>
    public void Toast(string text, string? title = null)
    {
        try
        {
            object? ui = InGameUi();
            if (ui == null)
            {
                LogOnce("toast-ui", "toast: the in-game UI is not reachable");
                return;
            }

            Type vmType = FnsReflect.Type("Keen.Game2.Client.UI.Shared.SystemNotification.NotificationViewModel", "Game2.Client");
            ConstructorInfo? ctor = null;
            foreach (ConstructorInfo c in vmType.GetConstructors())
                if (c.GetParameters().Length == 4 && c.GetParameters()[0].ParameterType == typeof(string))
                    ctor = c;

            if (ctor == null)
                throw new MissingMemberException(vmType.Name, ".ctor(string, string, TimeSpan?, icon)");

            object vm = ctor.Invoke(new object?[] { title ?? _app?.Name ?? "FNS", text, (TimeSpan?)TimeSpan.FromSeconds(FnsTokens.ToastSeconds), null });
            FnsReflect.Call(ui, "DisplayNotification", vm);
        }
        catch (Exception ex)
        {
            LogOnce("toast:" + ex.GetType().Name, "toast failed " + ex.GetType().Name + ": " + ex.Message);
        }
    }

    /// <summary>The client session's SessionInGameUISessionComponent (implements InGameUI), or null.</summary>
    public object? InGameUi()
    {
        if (_inGameUi != null)
            return _inGameUi;

        Session? session = GameSession;
        if (session == null)
            return null;

        Type type = FnsReflect.Type("Keen.Game2.Client.UI.InGame.SessionInGameUISessionComponent", "Game2.Client");
        _inGameUi = FnsReflect.CallGeneric(session.SessionComponents, "TryGet", type);
        return _inGameUi;
    }

    /// <summary>The game's SharedUIComponent (screens), or null.</summary>
    public object? SharedUi()
    {
        object? ui = InGameUi();
        return ui == null ? null : FnsReflect.Get(ui, "_sharedUI");
    }

    /// <summary>Called by kit UI when it opens.</summary>
    public void Opened(IFnsClosable ui)
    {
        _open.Remove(ui);
        _open.Add(ui);
    }

    /// <summary>Called by kit UI when it closes.</summary>
    public void Closed(IFnsClosable ui) => _open.Remove(ui);

    /// <summary>
    /// Disposes a closed screen's handle, but not while Esc is down: Esc closes kit UI on the frame it goes down, and a
    /// screen gone on that same frame lets the game read the press as its own and open the pause menu (seen in FNS PiP,
    /// 2026-12-18). Until Esc is up for two frames (3 s at most) the screen stays, emptied, and keeps the input.
    /// </summary>
    public void Release(IDisposable handle, object? view = null)
    {
        if (!EscapeDown)
        {
            handle.Dispose();
            return;
        }

        try
        {
            if (view != null)
                FnsReflect.Set(view, "Content", null);
        }
        catch (Exception ex)
        {
            LogOnce("linger-clear", "linger: could not empty the screen: " + ex.Message);
        }

        _lingering.Add((handle, DateTime.UtcNow));
        _escapeUpFrames = 0;
    }

    /// <summary>The local player's controller (ClientPlayersSessionComponent.LocalPlayerController), or null.</summary>
    public object? PlayerController()
    {
        Session? session = GameSession;
        if (session == null)
            return null;

        Type type = FnsReflect.Type("Keen.Game2.Client.GameSystems.PlayerControl.ClientPlayersSessionComponent", "Game2.Client");
        object? players = FnsReflect.CallGeneric(session.SessionComponents, "TryGet", type);
        return players == null ? null : FnsReflect.Get(players, "LocalPlayerController");
    }

    /// <summary>The local player's character entity (also while seated), or null while there is none.</summary>
    public object? Character()
    {
        object? controller = PlayerController();
        object? bottom = controller == null ? null : FnsReflect.Call(controller, "GetBottomControllable");
        return bottom == null ? null : FnsReflect.Get(bottom, "Entity");
    }

    /// <summary>The frame: called by FnsHook with the client session's ClientManagedWorldAreaSessionComponent.</summary>
    internal void Tick(SessionComponent from)
    {
        try
        {
            Session? session = SessionOf(from);
            if (!ReferenceEquals(session, GameSession))
            {
                GameSession = session;
                _inGameUi = null;
                _open.Clear();
                DropLingering();
                if (_started)
                    RaiseSessionChanged();
            }

            FnsReload.Install(this);
            Keyboard = KeyboardDevice();
            CloseOnEscape();
            Linger();

            if (!_appSearched)
            {
                _appSearched = true;
                _app = FindApp();
                if (_app == null)
                    LogOnce("no-app", "no IFnsModUiApp in " + typeof(FnsUi).Assembly.GetName().Name);
            }

            if (_app == null || GameSession == null)
                return;

            if (!_started)
            {
                _started = true;
                Log("FNS mod UI kit " + KitVersion + " started for " + _app.Name);
                _app.Start(this);
            }

            _app.Tick(this);
        }
        catch (Exception ex)
        {
            LogOnce("tick:" + ex.GetType().Name + ex.Message, "tick fault " + ex.GetType().Name + ": " + ex.Message);
        }
    }

    private void CloseOnEscape()
    {
        IInputDevice? keyboard = Keyboard;
        bool down = keyboard != null && KeyboardInputs.Escape.IsActive(keyboard);
        if (down && !_escapeWasDown && _open.Count > 0)
            _open[_open.Count - 1].Close();

        _escapeWasDown = down;
    }

    /// <summary>Raised on the first frame of each new world after the first (the app's Start covers the first): reset
    /// anything held from the last world, e.g. <see cref="FnsToolbar.Forget"/>.</summary>
    public event Action? SessionChanged;

    private void RaiseSessionChanged()
    {
        try
        {
            SessionChanged?.Invoke();
        }
        catch (Exception ex)
        {
            LogOnce("session-changed:" + ex.GetType().Name, "session change fault " + ex.GetType().Name + ": " + ex.Message);
        }
    }

    private void Linger()
    {
        if (_lingering.Count == 0)
            return;

        _escapeUpFrames = EscapeDown ? 0 : _escapeUpFrames + 1;
        DateTime now = DateTime.UtcNow;
        for (int i = _lingering.Count - 1; i >= 0; i--)
        {
            if (_escapeUpFrames < 2 && now - _lingering[i].Since < TimeSpan.FromSeconds(3))
                continue;

            IDisposable handle = _lingering[i].Handle;
            _lingering.RemoveAt(i);
            Dispose(handle);
        }
    }

    private void DropLingering()
    {
        foreach ((IDisposable handle, DateTime _) in _lingering)
            Dispose(handle);

        _lingering.Clear();
    }

    private void Dispose(IDisposable handle)
    {
        try
        {
            handle.Dispose();
        }
        catch (Exception ex)
        {
            LogOnce("linger-dispose", "linger: closing a screen failed: " + ex.Message);
        }
    }

    private static Session? SessionOf(SessionComponent component) =>
        typeof(SessionComponent).GetProperty("Session", FnsReflect.Any)?.GetValue(component) as Session;

    private IInputDevice? KeyboardDevice()
    {
        try
        {
            Type manager = FnsReflect.Type("Keen.VRage.Input.InputDeviceManager", "VRage.Input");
            object? devices = manager.GetProperty("Instance", BindingFlags.Public | BindingFlags.Static | BindingFlags.FlattenHierarchy)?.GetValue(null);
            return devices == null ? null : FnsReflect.Get(devices, "Keyboard") as IInputDevice;
        }
        catch (Exception ex)
        {
            LogOnce("keyboard", "keyboard not reachable: " + ex.Message);
            return null;
        }
    }

    private static IFnsModUiApp? FindApp()
    {
        foreach (Type t in typeof(FnsUi).Assembly.GetTypes())
            if (typeof(IFnsModUiApp).IsAssignableFrom(t) && !t.IsAbstract && !t.IsInterface && t.GetConstructor(Type.EmptyTypes) != null)
                return (IFnsModUiApp)Activator.CreateInstance(t)!;

        return null;
    }
}
