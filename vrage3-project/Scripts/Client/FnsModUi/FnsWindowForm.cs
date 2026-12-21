// FNS mod UI kit: window helpers on top of FnsScreen and FnsAvalonia: docking a window beside the view, left-aligned
// text, "press it again" confirmations and press-a-key hotkeys. Was WindowForm.cs in FNS Studio Lighting, FNS Paint Gun
// Color Picker and FNS PiP (the same file three times); kit 0.5.0.
#nullable enable
using System;
using System.Collections.Generic;

namespace Fns.ModUi;

/// <summary>One open window: runs its buttons, reports on the feedback line, asks before replacing or deleting.</summary>
public sealed class FnsWindowForm
{
    private static readonly TimeSpan CaptureFor = TimeSpan.FromSeconds(8);

    private readonly FnsUi _ui;
    private readonly FnsScreen _screen;
    private readonly Func<Exception, string> _describe;
    private readonly List<Action> _updates = new List<Action>();
    private string? _armed;
    private string? _pending;
    private Action<string>? _captured;
    private bool _captureReleased;
    private DateTime _captureUntil;

    /// <summary>A form on <paramref name="screen"/>; <paramref name="describe"/> turns an action's exception into its feedback line.</summary>
    public FnsWindowForm(FnsUi ui, FnsScreen screen, Func<Exception, string> describe)
    {
        _ui = ui;
        _screen = screen;
        _describe = describe;
    }

    /// <summary>Adds something to refresh after every action.</summary>
    public void OnUpdate(Action update) => _updates.Add(update);

    /// <summary>Runs every <see cref="OnUpdate"/> refresh.</summary>
    public void Update()
    {
        foreach (Action update in _updates)
            update();
    }

    /// <summary>Runs an action and shows its result; an empty result clears the line, null leaves it alone.</summary>
    public void Run(Func<string?> action)
    {
        _armed = _pending;
        _pending = null;
        try
        {
            string? message = action();
            if (_screen.IsOpen && message != null)
                _screen.Feedback(message, _pending != null ? FnsTokens.Caution : FnsTokens.TextSecondary);
        }
        catch (Exception error)
        {
            string text = _describe(error);
            if (_screen.IsOpen)
                _screen.Feedback(text, FnsTokens.Warning);
        }

        if (_screen.IsOpen)
            Update();
    }

    /// <summary>
    /// For actions that cannot be undone: false the first time (the caller then says "press it again"), true when the very
    /// next action is the same one. Any other action forgets it. Only inside <see cref="Run"/>.
    /// </summary>
    public bool Confirmed(string what)
    {
        if (_armed == what)
            return true;

        _pending = what;
        return false;
    }

    /// <summary>A button whose action runs through <see cref="Run"/>.</summary>
    public object Button(string label, Func<string?> action, double minWidth = 0) =>
        FnsAvalonia.Button(label, () => Run(action), minWidth);

    /// <summary>A key setting: press the button, then the new keys. Call <see cref="Tick"/> every frame.</summary>
    public object KeyRow(string label, Func<string> current, Func<string, string> set, string standard)
    {
        object key = FnsAvalonia.Button(string.Empty, () => { }, 230);
        object normal = Button("Default", () => set(standard));
        object off = Button("Turn off", () => set(string.Empty));
        OnUpdate(() =>
        {
            string now = current();
            if (_captured == null)
                FnsReflect.Set(key, "Content", now.Length == 0 ? "Off" : now);

            FnsAvalonia.SetEnabled(normal, now != standard);
            FnsAvalonia.SetEnabled(off, now.Length > 0);
        });
        FnsReflect.On(key, "Click", (_, _) =>
        {
            if (_captured != null)
                return;

            FnsReflect.Set(key, "Content", "Press the new keys…");
            _captureReleased = false;
            _captureUntil = DateTime.UtcNow + CaptureFor;
            _captured = held => Run(() => held.IndexOf('+') < 0
                ? throw new InvalidOperationException("Hold Ctrl, Alt or Shift as well: " + held + " alone would open the menu while you play")
                : set(held));
        });
        return FnsAvalonia.Row(Text(label, 170), key, normal, off);
    }

    /// <summary>Per frame while the window is open: reads the new keys of a <see cref="KeyRow"/>.</summary>
    public void Tick()
    {
        if (_captured == null || !_screen.IsOpen)
            return;

        string? held = FnsChord.Held(_ui);
        _captureReleased |= held == null; // Enter or Space may have pressed the button
        if (held != null && _captureReleased)
        {
            Action<string> captured = _captured;
            _captured = null;
            captured(held);
        }
        else if (DateTime.UtcNow >= _captureUntil)
        {
            _captured = null;
            Update();
        }
    }

    // ---- Controls ----

    /// <summary>Moves a window to the left edge and takes the dimming away, so the game view beside it shows true colours.</summary>
    public static void Dock(FnsScreen screen)
    {
        object panel = Parent(Parent(screen.Body));
        FnsAvalonia.Align(panel, "Left", "Center");
        FnsReflect.Set(panel, "Margin", FnsAvalonia.Thickness(24, 0, 0, 0));
        FnsReflect.Set(Parent(panel), "Background", FnsAvalonia.Brush("#00000000"));
    }

    /// <summary>Left-aligned wrapped text of a fixed width (with only a MaxWidth the block would be centred).</summary>
    public static object Text(string text, double width, string color = FnsTokens.TextPrimary)
    {
        object block = FnsAvalonia.Text(text, FnsTokens.BodySize, color);
        FnsReflect.Set(block, "Width", width);
        FnsAvalonia.Align(block, "Left", "Center");
        return block;
    }

    /// <summary>Secondary text of a fixed width.</summary>
    public static object Note(string text, double width) => Text(text, width, FnsTokens.TextSecondary);

    /// <summary>Shows a note, or takes its space away when there is nothing to say.</summary>
    public static void SetNote(object note, string text)
    {
        FnsAvalonia.SetText(note, text);
        FnsReflect.Set(note, "IsVisible", text.Length > 0);
    }

    /// <summary>A text box whose selected text stays readable on the game's highlight colour.</summary>
    public static object Input(string hint, int maxLength, double width)
    {
        object box = FnsAvalonia.Input(hint, maxLength, width);
        FnsReflect.Set(box, "SelectionBrush", FnsAvalonia.Brush(FnsTokens.Panel));
        FnsReflect.Set(box, "SelectionForegroundBrush", FnsAvalonia.Brush(FnsTokens.InputText));
        return box;
    }

    /// <summary>A check box that reports each change.</summary>
    public static object CheckBox(string text, bool value, Action<bool> changed)
    {
        object box = FnsAvalonia.Control("Controls.CheckBox");
        FnsReflect.Set(box, "Content", FnsAvalonia.Text(text));
        FnsReflect.Set(box, "IsChecked", (bool?)value);
        FnsReflect.On(box, "IsCheckedChanged", (_, _) => changed(FnsReflect.Get(box, "IsChecked") is true));
        return box;
    }

    /// <summary>A scroll viewer around <paramref name="content"/>.</summary>
    public static object Scroll(object content, double maxHeight)
    {
        object scroll = FnsAvalonia.Control("Controls.ScrollViewer");
        FnsReflect.Set(scroll, "Content", content);
        FnsReflect.Set(scroll, "MaxHeight", maxHeight);
        return scroll;
    }

    private static object Parent(object control) =>
        FnsReflect.Get(control, "Parent") ?? throw new InvalidOperationException("The window has no panel");
}
