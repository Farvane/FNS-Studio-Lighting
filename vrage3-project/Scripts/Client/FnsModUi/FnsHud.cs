// FNS mod UI kit: hides the game's own HUD screens and brings them back (FNS PiP, 2026-12-20: the engineer's HUD while
// the player flies PiP). The game's own "hide HUD" hides every screen, the mod's overlay too, so the chosen screens are
// made clear one by one. Opacity of each screen's content, not visibility and not the screen's own opacity: the game
// switches visibility and animates the screen's opacity itself, and keeps these screens for use again.
#nullable enable
using System;
using System.Collections;
using System.Collections.Generic;

namespace Fns.ModUi;

/// <summary>Hides chosen HUD screens while something runs, and gives them back (main thread).</summary>
public sealed class FnsHud
{
    /// <summary>The player's own HUD: toolbar, crosshair, health and suit, weapon, hints, block integrity and missions.
    /// GPS markers and messages stay.</summary>
    public static readonly string[] PlayerHud =
    {
        "CharacterHUDScreen", "CockpitHUDScreen", "CockpitGyroScreen", "ToolbarScreen", "ReticleScreen", "InteractionHintScreen",
        "ProjectileWeaponScreen", "WeaponGroupScreen", "BlockIntegrityScreen", "MissionScreen",
    };

    private readonly HashSet<string> _screens;
    private readonly Dictionary<object, double> _was = new Dictionary<object, double>();
    private DateTime _next;

    /// <summary>Hides the screens whose type names are given (default <see cref="PlayerHud"/>).</summary>
    public FnsHud(params string[] screens)
    {
        _screens = new HashSet<string>(screens.Length == 0 ? PlayerHud : screens, StringComparer.Ordinal);
    }

    /// <summary>How many screens are hidden now.</summary>
    public int Hidden => _was.Count;

    /// <summary>Why it could not, or null. Once set, <see cref="Hide"/> does nothing (the HUD stays) until <see cref="Show"/>.</summary>
    public string? Fault { get; private set; }

    /// <summary>Call every frame while the HUD should be hidden; looks for newly made screens five times a second.</summary>
    public void Hide(FnsUi ui)
    {
        DateTime now = DateTime.UtcNow;
        if (Fault != null || now < _next)
            return;

        _next = now.AddSeconds(0.2);
        try
        {
            object? manager = FnsReflect.TryGet(FnsReflect.TryGet(ui.InGameUi(), "_uiEngineComponent"), "ScreenManager");
            if (FnsReflect.TryGet(manager, "_loadedScreens") is not IEnumerable loaded)
                throw new MissingMemberException("ScreenManager", "_loadedScreens");

            var contents = new List<object>();
            foreach (object? screen in loaded)
                if (screen != null && _screens.Contains(screen.GetType().Name) && FnsReflect.TryGet(screen, "Content") is { } content)
                    contents.Add(content);

            foreach (object content in contents)
            {
                // Already clear means another FnsHud (another mod) hides it: give back full opacity, never "clear", so the
                // HUD cannot stay invisible whichever of the two lets go last.
                if (!_was.ContainsKey(content))
                    _was[content] = FnsReflect.TryGet(content, "Opacity") is double opacity && opacity > 0.01 ? opacity : 1.0;

                FnsReflect.Set(content, "Opacity", 0.0);
            }
        }
        catch (Exception error)
        {
            Fault = (error.InnerException ?? error).Message;
            ui.Log("the HUD stays: " + Fault);
        }
    }

    /// <summary>Gives every hidden screen its opacity back. Call it however the hiding ends.</summary>
    public void Show()
    {
        foreach (KeyValuePair<object, double> screen in _was)
        {
            try
            {
                FnsReflect.Set(screen.Key, "Opacity", screen.Value);
            }
            catch (Exception)
            {
                // a screen the game has dropped meanwhile
            }
        }

        _was.Clear();
        _next = default;
        Fault = null;                                                      // try again the next time
    }
}
