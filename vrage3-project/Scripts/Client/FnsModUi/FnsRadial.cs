// FNS mod UI kit: the FNS radial menu in the FNS screen look (owner, 2026-12-20: the PiP Fabricator screens' look everywhere;
// docs/UI_STANDARDS.md section 4). From FNS PiP's PipRadial (mock-ups and owner approval 2026-12-20). Wedges are the Fabricator's
// cut plates bent round a hub; the one under the pointer turns white with an orange edge; a card beside the ring says what it
// does and, when it cannot be used now, why. Click picks (the menu closes first, then the action runs); a right click or the
// hub goes back a ring, or closes on the top ring; a click outside the ring and Esc close. A disabled item stays in place,
// dimmed, and picking it does nothing (the card says why); a locked one also says LOCKED.
#nullable enable
using System;
using System.Collections.Generic;
using System.Text;

namespace Fns.ModUi;

/// <summary>One radial entry: an action, a sub-ring, or both a label and a state.</summary>
public sealed class FnsRadialItem
{
    /// <summary>An entry labelled <paramref name="label"/>.</summary>
    public FnsRadialItem(string label)
    {
        Label = label;
    }

    /// <summary>One word on the top ring, a short phrase on sub-rings.</summary>
    public string Label { get; }

    /// <summary>Stroked SVG path on a 24 x 24 grid with absolute commands only (M L H V Q C A Z), or null (label only).</summary>
    public string? Icon { get; init; }

    /// <summary>What it does, one or two sentences for the card beside the ring.</summary>
    public string? Does { get; init; }

    /// <summary>What picking it does (after the menu closes). Null with <see cref="Children"/> set: opens the ring.</summary>
    public Action? Run { get; init; }

    /// <summary>The sub-ring (3 to 9 items), built when it opens so it can follow the context.</summary>
    public Func<IReadOnlyList<FnsRadialItem>>? Children { get; init; }

    /// <summary>Toggle state: true = green bar, false = dark bar, null (or no function) = none.</summary>
    public Func<bool?>? IsOn { get; init; }

    /// <summary>Why the item cannot be used right now, or null when it can.</summary>
    public Func<string?>? Disabled { get; init; }

    /// <summary>True when it is disabled because it is not unlocked yet (an upgrade): the wedge says LOCKED.</summary>
    public Func<bool>? Locked { get; init; }

    /// <summary>This item with <paramref name="does"/> as what it does.</summary>
    public FnsRadialItem Describe(string does) => new FnsRadialItem(Label)
    {
        Icon = Icon, Does = does, Run = Run, Children = Children, IsOn = IsOn, Disabled = Disabled, Locked = Locked,
    };

    /// <summary>The items, each that has none given what it does from <paramref name="texts"/> (by label).</summary>
    public static List<FnsRadialItem> Describe(IReadOnlyList<FnsRadialItem> items, IDictionary<string, string> texts)
    {
        var all = new List<FnsRadialItem>(items.Count);
        foreach (FnsRadialItem item in items)
            all.Add(item.Does == null && texts.TryGetValue(item.Label, out string? does) ? item.Describe(does) : item);

        return all;
    }
}

/// <summary>What an app adds to its radial: a title, its own hub drawing and readouts for the card.</summary>
public sealed class FnsRadialOptions
{
    /// <summary>The top ring's title (in capitals unless <see cref="TitleAsWritten"/>); default the mod's name.</summary>
    public string? Title { get; init; }

    /// <summary>Keep <see cref="Title"/> as written instead of in capitals (PiP: "PiP"). The card still shows it in capitals.</summary>
    public bool TitleAsWritten { get; init; }

    /// <summary>The card's text while the pointer is on no item; default "Point at an item to see what it does."</summary>
    public string? Prompt { get; init; }

    /// <summary>Whether the card of a toggle item shows a "State ON / OFF" line (default true; PiP's own cards have none).</summary>
    public bool StateLine { get; init; } = true;

    /// <summary>Draws the top ring's hub (a circle of radius 70 round x, y); default the Circle F. "CLOSE" is drawn under it.</summary>
    public Action<FnsPaint, double, double>? Hub { get; init; }

    /// <summary>Lines of "what: value" the card shows under an item that can be used now (PiP: health, power, task).</summary>
    public Func<IReadOnlyList<(string What, string Value)>>? Now { get; init; }
}

/// <summary>An open FNS radial menu (UI thread).</summary>
public sealed class FnsRadial : IFnsClosable
{
    private const double Wide = 1560, Tall = 700, Cx = Wide / 2, Cy = Tall / 2, Inner = 74, Outer = 250, CardX = Cx + 340, CardW = 430, CardH = 360;

    private readonly FnsUi _ui;
    private readonly FnsRadialOptions _options;
    private readonly Stack<(string Title, IReadOnlyList<FnsRadialItem> Items)> _rings = new Stack<(string, IReadOnlyList<FnsRadialItem>)>();
    private readonly List<(object Edge, object Plate, object? Icon, List<object> Words, object? Locked, string Ink)> _wedges = new List<(object, object, object?, List<object>, object?, string)>();
    private readonly FnsPaint _all = new FnsPaint(Wide, Tall);
    private FnsPaint? _ring;
    private FnsPaint? _card;
    private object? _view;
    private IDisposable? _handle;
    private int _aim = -1;

    private FnsRadial(FnsUi ui, FnsRadialOptions options)
    {
        _ui = ui;
        _options = options;
    }

    /// <summary>True until closed.</summary>
    public bool IsOpen => _handle != null;

    /// <summary>The ring shown and the item under the pointer (for tests).</summary>
    public string State => !IsOpen ? "closed" : _rings.Peek().Title + ": " + string.Join(", ", Labels()) + " | on " + (_aim < 0 ? "-" : Items[_aim].Label);

    private IReadOnlyList<FnsRadialItem> Items => _rings.Peek().Items;

    /// <summary>Opens the radial with <paramref name="top"/> as its top ring (6 to 9 sectors).</summary>
    public static FnsRadial? Open(FnsUi ui, IReadOnlyList<FnsRadialItem> top) => Open(ui, top, new FnsRadialOptions());

    /// <summary>
    /// Opens the radial on <paramref name="top"/>. A ring opened by itself (a toolbar button for one ring) has no way back: its
    /// hub closes. Give it its own <see cref="FnsRadialOptions.Title"/>.
    /// </summary>
    public static FnsRadial? Open(FnsUi ui, IReadOnlyList<FnsRadialItem> top, FnsRadialOptions options)
    {
        (object View, IDisposable Handle)? opened = FnsScreenHost.Session.Open(ui);
        if (opened == null)
            return null;

        var radial = new FnsRadial(ui, options) { _handle = opened.Value.Handle, _view = opened.Value.View };
        object root = FnsAvalonia.Control("Controls.Grid");
        FnsReflect.Set(root, "Background", FnsAvalonia.Brush("#94000000"));
        FnsReflect.On(root, "PointerMoved", (_, e) => radial.Moved(e));
        FnsReflect.On(root, "PointerPressed", (_, e) => radial.Pressed(e));
        FnsAvalonia.Align(radial._all.Canvas, "Center", "Center");
        FnsAvalonia.Add(root, radial._all.Canvas);
        radial._ring = radial._all.Layer(Wide, Tall);
        radial._card = radial._all.Layer(Wide, Tall);
        string title = options.Title ?? ui.App?.Name ?? "FNS";
        radial._rings.Push((options.TitleAsWritten ? title : title.ToUpperInvariant(), top));
        radial.Draw();
        FnsReflect.Set(opened.Value.View, "Content", root);
        ui.Opened(radial);
        return radial;
    }

    /// <inheritdoc/>
    public void Close()
    {
        IDisposable? handle = _handle;
        _handle = null;
        _ui.Closed(this);
        if (handle != null)
            _ui.Release(handle, _view);
    }

    /// <summary>Points at an item and picks it, as the mouse does (for tests). -2 is the hub, -1 outside.</summary>
    public void Test(int item, bool pick)
    {
        Aim(item);
        if (pick)
            Pick(item);
    }

    private List<string> Labels()
    {
        var all = new List<string>();
        foreach (FnsRadialItem item in Items)
            all.Add(item.Label + (Safe(item.Disabled) is { } why ? " (" + why + ")" : string.Empty));

        return all;
    }

    private void Draw()
    {
        FnsPaint p = _ring!;
        p.Clear();
        _wedges.Clear();
        _aim = -1;
        IReadOnlyList<FnsRadialItem> items = Items;
        int n = Math.Max(items.Count, 3);
        double half = 180.0 / n;

        p.Shape(FnsPaint.Ring(Cx, Cy, Outer + 16), null, FnsPaint.Orange, 3);
        var seams = new StringBuilder();
        for (int i = 0; i < n; i++)
        {
            double a = -90 + ((i + 0.5) * 360 / n);
            (double x0, double y0) = FnsPaint.At(Cx, Cy, Outer + 8, a);
            (double x1, double y1) = FnsPaint.At(Cx, Cy, Outer + 24, a);
            (double ox, double oy) = FnsPaint.At(0, 0, 2.5, a + 90);
            seams.Append(FnsPaint.Poly((x0 - ox, y0 - oy), (x1 - ox, y1 - oy), (x1 + ox, y1 + oy), (x0 + ox, y0 + oy)));
        }

        p.Shape(seams.ToString(), FnsPaint.Orange);
        var deeper = new StringBuilder();
        for (int i = 0; i < items.Count; i++)
        {
            FnsRadialItem item = items[i];
            string? why = Safe(item.Disabled);
            string ink = why == null ? FnsPaint.White : FnsPaint.Dim;
            double a = -90 + (i * 360.0 / n);
            object edge = p.Shape(Wedge(Inner, Outer, a, half, 2.5), FnsPaint.Line);
            object plate = p.Shape(Wedge(Inner + 3, Outer - 4, a, half, 4.5), FnsPaint.Plate);
            (double x, double y) = FnsPaint.At(Cx, Cy, 166, a);
            double size = items.Count > 8 ? 22 : 25, room = items.Count > 8 ? 92 : items.Count > 7 ? 112 : items.Count > 6 ? 124 : 140;
            List<string> lines = FnsPaint.Width(item.Label, size) <= room ? new List<string> { item.Label } : FnsPaint.Lines(item.Label, size, room * 1.3);
            while (lines.Count > 2)
            {
                lines[lines.Count - 2] += " " + lines[lines.Count - 1];   // two lines at most; Text shrinks a long one
                lines.RemoveAt(lines.Count - 1);
            }

            if (lines.Count > 1)
                y -= 10;                                                   // a long name takes two lines

            object? icon = null;
            double words0 = y;
            if (item.Icon != null)
            {
                icon = p.Icon(item.Icon, x, y - 15, items.Count > 8 ? 44 : 50, ink);
                words0 = y + 27;
            }
            else
            {
                words0 = y - ((lines.Count - 1) * (size - 2) / 2);
            }

            var words = new List<object>();
            for (int l = 0; l < lines.Count; l++)
                words.Add(p.Text(lines[l], x, words0 + (l * (size - 2)), size, ink, 0, room));

            double below = words0 + ((lines.Count - 1) * (size - 2)) + 21;
            bool locked = why != null && Safe(item.Locked);
            _wedges.Add((edge, plate, icon, words, locked ? p.Text("LOCKED", x, below, 15, FnsPaint.Yellow, 0) : null, ink));
            if (locked)
                continue;

            if (item.Children != null && item.Run == null)
                deeper.Append(FnsPaint.Poly((x - 7, below - 3), (x + 7, below - 3), (x, below + 4)));
            else if (Safe(item.IsOn) is { } on)
                p.Shape(FnsPaint.Box(x - 13, below - 3, 26, 5), on ? FnsPaint.Green : FnsPaint.Line);
        }

        if (deeper.Length > 0)
            p.Shape(deeper.ToString(), FnsPaint.Orange);

        Hub(p);
        string title = string.Join("  /  ", Titles());
        double w = Math.Min(FnsPaint.Width(title, 32), 900) + 56, top = Cy - Outer - 74;
        p.Shape(FnsPaint.Poly((Cx - (w / 2) - 14, top), (Cx + (w / 2) + 14, top), (Cx + (w / 2) - 8, top + 40), (Cx - (w / 2) + 8, top + 40)), FnsPaint.White);
        p.Text(title, Cx, top + 20, 32, FnsPaint.Ink, 0, w - 40);
        double foot = Cy + Outer + 32;
        p.Shape(FnsPaint.Poly((Cx - 110, foot), (Cx + 110, foot), (Cx + 98, foot + 22), (Cx - 98, foot + 22)), FnsPaint.Orange);
        p.Text("FARVANE NAVAL SYSTEMS", Cx, foot + 11, 17, FnsPaint.Ink, 0);
        Card();
    }

    private List<string> Titles()
    {
        var all = new List<string>();
        foreach ((string title, _) in _rings)
            all.Insert(0, title);

        return all;
    }

    // The app's hub (or the Circle F) on the top ring; in a deeper ring the way back.
    private void Hub(FnsPaint p)
    {
        p.Shape(FnsPaint.Ring(Cx, Cy, 70), FnsPaint.Ground, FnsPaint.Line, 2);
        if (_rings.Count > 1)
        {
            p.Shape("M" + (Cx + 12) + " " + (Cy - 30) + "L" + (Cx - 14) + " " + (Cy - 8) + "L" + (Cx + 12) + " " + (Cy + 14), null, FnsPaint.White, 6);
            p.Text("BACK", Cx, Cy + 36, 22, FnsPaint.White, 0);
            return;
        }

        try
        {
            if (_options.Hub != null)
                _options.Hub(p, Cx, Cy);
            else
                FnsCircleF.Draw(p, Cx - 42, Cy - 44, 84, 66);
        }
        catch (Exception error)
        {
            _ui.LogOnce("radial-hub:" + error.GetType().Name, "radial hub fault " + error.GetType().Name + ": " + error.Message);
        }

        p.Text("CLOSE", Cx, Cy + 47, 15, FnsPaint.Muted, 0);
    }

    private void Card()
    {
        FnsPaint p = _card!;
        p.Clear();
        FnsRadialItem? item = _aim >= 0 ? Items[_aim] : null;
        double y = Cy - (CardH / 2);
        List<string> titles = Titles();
        p.Frame(CardX, y, CardW, CardH, (item == null ? titles[titles.Count - 1] : item.Label).ToUpperInvariant());
        string does = item == null ? _options.Prompt ?? "Point at an item to see what it does." : item.Does ?? (item.Children != null && item.Run == null ? "Opens the " + item.Label + " ring." : item.Label + ".");
        double next = p.Wrap(does, CardX + 24, y + 96, 23, 382, FnsPaint.White, 4);
        string? why = item == null ? null : Safe(item.Disabled);
        p.Label(why == null ? "NOW" : "NOT NOW", CardX + 24, next + 16, 382, 19, why == null ? FnsPaint.Orange : FnsPaint.Yellow);
        if (why != null)
        {
            p.Wrap(why.Length == 0 ? "Not now." : char.ToUpperInvariant(why[0]) + why.Substring(1) + (why.EndsWith(".", StringComparison.Ordinal) ? string.Empty : "."), CardX + 24, next + 46, 22, 382, FnsPaint.Yellow, 3);
        }
        else
        {
            double at = next + 46;
            if (_options.StateLine && item != null && Safe(item.IsOn) is { } on)
            {
                p.Text("State", CardX + 24, at, 22, FnsPaint.Muted);
                p.Text(on ? "ON" : "OFF", CardX + 406, at, 22, on ? FnsPaint.Green : FnsPaint.White, 1);
                at += 30;
            }

            IReadOnlyList<(string What, string Value)>? now = Safe(_options.Now);
            if (now != null)
            {
                foreach ((string what, string value) in now)
                {
                    if (at > y + CardH - 60)
                        break;

                    p.Text(what, CardX + 24, at, 22, FnsPaint.Muted);
                    p.Text(value, CardX + 406, at, 22, FnsPaint.White, 1, 270);
                    at += 30;
                }
            }
        }

        p.Text(_rings.Count > 1 ? "CLICK  PICK     RIGHT CLICK  BACK     ESC  CLOSE" : "CLICK  PICK     ESC  CLOSE", CardX + 24, y + 324, 17, FnsPaint.Muted);
    }

    private void Moved(EventArgs e) => Aim(Target(e));

    private void Aim(int item)
    {
        item = Math.Max(-1, item);
        if (item == _aim || item >= _wedges.Count)
            return;

        if (_aim >= 0)
            Mark(_aim, false);

        _aim = item;
        if (item >= 0)
            Mark(item, true);

        Card();
    }

    private void Mark(int item, bool aimed)
    {
        (object edge, object plate, object? icon, List<object> words, object? locked, string ink) = _wedges[item];
        FnsPaint.Fill(edge, aimed ? FnsPaint.Orange : FnsPaint.Line);
        FnsPaint.Fill(plate, aimed ? FnsPaint.White : FnsPaint.Plate);
        if (icon != null)
            FnsPaint.Stroke(icon, aimed ? FnsPaint.Ink : ink);

        foreach (object line in words)
            FnsPaint.Fill(line, aimed ? FnsPaint.Ink : ink);

        if (locked != null)
            FnsPaint.Fill(locked, aimed ? "#8A5A00" : FnsPaint.Yellow);
    }

    private void Pressed(EventArgs e)
    {
        FnsReflect.Set(e, "Handled", true);
        object pointer = FnsReflect.Call(e, "GetCurrentPoint", _all.Canvas)!;
        if (FnsReflect.Get(FnsReflect.Get(pointer, "Properties")!, "IsRightButtonPressed") is true)
            Back();
        else
            Pick(Target(e));
    }

    private void Back()
    {
        if (_rings.Count < 2)
        {
            Close();
            return;
        }

        _rings.Pop();
        Draw();
    }

    private void Pick(int target)
    {
        if (target == -2)
        {
            Back();
            return;
        }

        if (target < 0)
        {
            Close();
            return;
        }

        FnsRadialItem item = Items[target];
        if (Safe(item.Disabled) != null)
            return;                                                        // the card says why

        if (item.Children != null && item.Run == null)
        {
            IReadOnlyList<FnsRadialItem> deeper = Safe(item.Children) ?? new List<FnsRadialItem>();
            if (deeper.Count == 0)
                return;

            _rings.Push((item.Label.ToUpperInvariant(), deeper));
            Draw();
            return;
        }

        Close();
        try
        {
            item.Run?.Invoke();
        }
        catch (Exception error)
        {
            _ui.Log("menu action '" + item.Label + "' failed " + error.GetType().Name + ": " + error.Message);
            _ui.Toast("That didn't work. The game log has the details.");
        }
    }

    // -2 the hub, -1 outside, else the item under the pointer.
    private int Target(EventArgs e)
    {
        object point = FnsReflect.Call(e, "GetPosition", _all.Canvas)!;
        double x = (double)FnsReflect.Get(point, "X")! - Cx, y = (double)FnsReflect.Get(point, "Y")! - Cy, r = Math.Sqrt((x * x) + (y * y));
        if (r < Inner - 4)
            return -2;

        if (r > Outer + 6)
            return -1;

        int n = Math.Max(Items.Count, 3);
        double angle = ((Math.Atan2(x, -y) * 180 / Math.PI) + 360) % 360;
        int item = (int)Math.Floor((angle + (180.0 / n)) / (360.0 / n)) % n;
        return item < Items.Count ? item : -1;
    }

    // A wedge with cut outer corners: the Fabricator's plate bent into a ring.
    private static string Wedge(double r0, double r1, double a, double half, double gap)
    {
        double g0 = gap / r0 * 180 / Math.PI, g1 = gap / r1 * 180 / Math.PI, cut = half > 22.5 ? 5 * 22.5 / half : 5;
        var points = new List<(double, double)>();
        for (int i = 0; i <= 10; i++)
            points.Add(FnsPaint.At(Cx, Cy, r0, a - half + g0 + (2 * (half - g0) * i / 10)));

        points.Add(FnsPaint.At(Cx, Cy, r1 - 16, a + half - g1));
        for (int i = 0; i <= 10; i++)
            points.Add(FnsPaint.At(Cx, Cy, r1, a + half - g1 - cut - (2 * (half - g1 - cut) * i / 10)));

        points.Add(FnsPaint.At(Cx, Cy, r1 - 16, a - half + g1));
        return FnsPaint.Poly(points.ToArray());
    }

    private T? Safe<T>(Func<T>? f)
    {
        if (f == null)
            return default;

        try
        {
            return f();
        }
        catch (Exception error)
        {
            _ui.LogOnce("menu-state:" + error.GetType().Name, "menu state fault " + error.GetType().Name + ": " + error.Message);
            return default;
        }
    }
}
