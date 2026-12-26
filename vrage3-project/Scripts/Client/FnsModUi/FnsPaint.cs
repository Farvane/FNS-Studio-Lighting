// FNS mod UI kit: the FNS screen look (owner, 2026-12-20: the PiP Fabricator screens' look is the FNS standard for screen GUIs;
// docs/UI_STANDARDS.md). Everything is a vector shape on an Avalonia canvas, so it is sharp at any size. Words are the outlines of
// FnsLetters (D-DIN Condensed Bold), one shape a line of text: the game's UI renderer takes a limited number of curves a frame,
// and shapes cost more than curves. The limit is the engine's (4.1.1.97, UITexturePageWriter): shapes drawn one after another
// are one batch, a batch must fit in what is free of a 32-row page, and only one free row is promised. A larger batch crashes the
// game on the render thread, now and then, with nothing in the log (FNS PiP's upgrade tree took 7 to 14 rows a redraw; player
// reports 2026-12-25). So shapes go into parts of at most one row, each with a clip of its own: a clip ends the batch. A colour is "#rrggbb"; y of a text is the middle of its line. From FNS PiP's PipPaint.
#nullable enable
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace Fns.ModUi;

/// <summary>A canvas and the calls that draw on it (UI thread).</summary>
public sealed class FnsPaint
{
    /// <summary>The FNS screen palette (docs/UI_STANDARDS.md): ground, grid lines, white, ink on white, orange (the machine's
    /// work, highlights), blue (information), green (on, ok), yellow (caution, not now), red (failed), muted and quiet text,
    /// line (dark edges, unlit gauge segments) and plate (the fill of what can be pressed).</summary>
    public const string Ground = "#15181C", Grid = "#33241C", White = "#ECEFF1", Ink = "#15181C", Orange = "#FF8200", Blue = "#5AB4F0";

    /// <inheritdoc cref="Ground"/>
    public const string Green = "#42B77B", Yellow = "#E9BE42", Red = "#D84B42", Muted = "#8B949C", Line = "#3C444C", Plate = "#1A1E23", Quiet = "#7D868E";

    /// <summary>Text and icons of what cannot be used now.</summary>
    public const string Dim = "#59626A";

    // One row of the engine's curve page, in texels: the most a part may take.
    private const int Row = 4096;

    // A clip larger than any screen: it cuts nothing.
    private const double Far = 8000;

    private static readonly Dictionary<char, (float Step, string Path)> Letters = Read();

    // The part being filled and what it holds, in texels (at most).
    private object? _part;
    private int _load;

    /// <summary>A canvas <paramref name="width"/> by <paramref name="height"/>.</summary>
    public FnsPaint(double width, double height)
    {
        Canvas = FnsAvalonia.Control("Controls.Canvas");
        FnsReflect.Set(Canvas, "Width", width);
        FnsReflect.Set(Canvas, "Height", height);
    }

    /// <summary>The Avalonia canvas.</summary>
    public object Canvas { get; }

    /// <summary>Another layer on the same place, to be cleared and drawn anew without the rest.</summary>
    public FnsPaint Layer(double width, double height)
    {
        var layer = new FnsPaint(width, height);
        FnsReflect.Set(layer.Canvas, "IsHitTestVisible", false);
        Add(layer.Canvas);
        return layer;
    }

    /// <summary>Puts another control on top of what is drawn; later shapes go above it.</summary>
    public void Add(object control)
    {
        FnsAvalonia.Add(Canvas, control);
        _part = null;
    }

    /// <summary>Removes everything drawn.</summary>
    public void Clear()
    {
        FnsAvalonia.Clear(Canvas);
        _part = null;
    }

    /// <summary>A shape from path data in canvas units.</summary>
    public object Shape(string data, string? fill, string? stroke = null, double width = 0, bool round = false)
    {
        object path = FnsAvalonia.Control("Controls.Shapes.Path");
        FnsReflect.Set(path, "Data", FnsReflect.CallStatic(FnsReflect.Avalonia("Avalonia.Media.Geometry"), "Parse", data));
        if (fill != null)
            FnsReflect.Set(path, "Fill", FnsAvalonia.Brush(fill));

        if (stroke != null)
        {
            FnsReflect.Set(path, "Stroke", FnsAvalonia.Brush(stroke));
            FnsReflect.Set(path, "StrokeThickness", width);
        }

        if (round)
        {
            FnsReflect.Set(path, "StrokeLineCap", FnsAvalonia.Enum("Media.PenLineCap", "Round"));
            FnsReflect.Set(path, "StrokeJoin", FnsAvalonia.Enum("Media.PenLineJoin", "Round"));
        }

        FnsReflect.Set(path, "IsHitTestVisible", false);
        FnsAvalonia.Add(Part(Load(data, fill != null, stroke != null)), path);
        return path;
    }

    /// <summary>Fills a shape anew (a long text with all its pieces).</summary>
    public static void Fill(object shape, string colour)
    {
        FnsReflect.Set(shape, "Fill", FnsAvalonia.Brush(colour));
        if (FnsReflect.Get(shape, "Tag") is List<object> before)
            foreach (object piece in before)
                FnsReflect.Set(piece, "Fill", FnsAvalonia.Brush(colour));
    }

    /// <summary>Strokes a shape anew.</summary>
    public static void Stroke(object shape, string colour) => FnsReflect.Set(shape, "Stroke", FnsAvalonia.Brush(colour));

    /// <summary>One line of text. <paramref name="side"/>: -1 starts at x, 0 is centred on it, 1 ends there; it shrinks to fit <paramref name="room"/>.</summary>
    public object Text(string text, double x, double y, double size, string colour, int side = -1, double room = 0)
    {
        text = Plain(text);
        double wide = Width(text, size);
        if (room > 0 && wide > room)
        {
            size *= room / wide;
            wide = room;
        }

        double k = size * 1.18 / FnsLetters.Em;                        // the mock-ups' measure of a size
        double at = x - (side < 0 ? 0 : side == 0 ? wide / 2 : wide), down = y + ((FnsLetters.Up - FnsLetters.Down) / 2 * k);
        var data = new StringBuilder("F1 ");                                // holes by direction, as fonts have them
        List<object>? before = null;
        int load = 40;
        foreach (char c in text)
        {
            (float step, string path) = Letter(c);
            int more = Load(path, true, false) - 40;
            if (load > 40 && load + more > Row)
            {
                (before ??= new List<object>()).Add(Shape(data.ToString(), colour));
                data.Clear().Append("F1 ");
                load = 40;
            }

            Place(data, path, k, at, down);
            at += step * k;
            load += more;
        }

        object last = Shape(data.Length > 3 ? data.ToString() : "M0 0", colour);
        if (before != null)
            FnsReflect.Set(last, "Tag", before);

        return last;
    }

    /// <summary>The width of one line of text at <paramref name="size"/>.</summary>
    public static double Width(string text, double size)
    {
        double sum = 0;
        foreach (char c in Plain(text))
            sum += Letter(c).Step;

        return sum * size * 1.18 / FnsLetters.Em;
    }

    /// <summary>Text in lines no wider than <paramref name="room"/>; returns the y after the last one.</summary>
    public double Wrap(string text, double x, double y, double size, double room, string colour, int most = 9)
    {
        foreach (string line in Lines(text, size, room))
        {
            if (most-- <= 0)
                break;

            Text(line, x, y, size, colour);
            y += size * 1.25;
        }

        return y;
    }

    /// <summary>Text broken into lines no wider than <paramref name="room"/>.</summary>
    public static List<string> Lines(string text, double size, double room)
    {
        var lines = new List<string>();
        string line = string.Empty;
        foreach (string word in text.Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            string longer = line.Length == 0 ? word : line + " " + word;
            if (line.Length > 0 && Width(longer, size) > room)
            {
                lines.Add(line);
                longer = word;
            }

            line = longer;
        }

        if (line.Length > 0)
            lines.Add(line);

        return lines;
    }

    /// <summary>A stroked 24 x 24 icon (the radial items' paths), <paramref name="size"/> big, centred on x, y.</summary>
    public object Icon(string icon, double x, double y, double size, string colour)
    {
        var data = new StringBuilder();
        Place(data, icon, size / 24, x - (size / 2), y - (size / 2));
        return Shape(data.ToString(), null, colour, size * 0.075, true);
    }

    /// <summary>A plain box.</summary>
    public static string Box(double x, double y, double w, double h) => Poly((x, y), (x + w, y), (x + w, y + h), (x, y + h));

    /// <summary>A box with two cut corners: the shape of everything that can be pressed.</summary>
    public static string Cut(double x, double y, double w, double h, double cut = 12) =>
        Poly((x + cut, y), (x + w, y), (x + w, y + h - cut), (x + w - cut, y + h), (x, y + h), (x, y + cut));

    /// <summary>A closed polygon.</summary>
    public static string Poly(params (double X, double Y)[] points)
    {
        var data = new StringBuilder();
        for (int i = 0; i < points.Length; i++)
            Put(data, i == 0 ? 'M' : 'L', points[i].X, points[i].Y);

        return data.Append('Z').ToString();
    }

    /// <summary>A circle (as curves).</summary>
    public static string Ring(double x, double y, double r)
    {
        var data = new StringBuilder();
        Put(data, 'M', x - r, y);
        Bend(data, x - r, y, r, false, true, x + r, y);
        Bend(data, x + r, y, r, false, true, x - r, y);
        return data.Append('Z').ToString();
    }

    /// <summary>A heading: the word, then a tag that runs out into a line.</summary>
    public void Label(string text, double x, double y, double w, double size, string colour = Orange)
    {
        Text(text, x, y, size, White);
        double a = x + Width(text, size) + 10;
        Shape(Poly((a, y - 6), (a + 26, y - 6), (a + 34, y), (a + 34, y + 4), (a + 6, y + 4), (a, y - 1))
            + Box(a + 30, y + 1, Math.Max(1, x + w - a - 30), 3), colour);
    }

    /// <summary>The frame every panel has: white title tab, orange rule, the Circle F's corner, grid and footer. The footer's
    /// orange tag carries <paramref name="tag"/>, by default the mod's name.</summary>
    public void Frame(double x, double y, double w, double h, string title, string note = "", double bar = 44, string ground = Ground, string? tag = null)
    {
        tag ??= FnsUi.Session.App?.Name ?? "FNS";
        double tagW = Math.Min(w * 0.45, Math.Max(60, Width(tag, 14) + 36));   // at least the 60 of PiP's approved frames
        Shape(Box(x, y, w, h), ground);
        var grid = new StringBuilder();
        for (double gx = 24; gx < w; gx += 48)
            grid.Append(Box(x + gx, y, 1, h));

        for (double gy = 24; gy < h; gy += 48)
            grid.Append(Box(x, y + gy, w, 1));

        Shape(grid.ToString(), Grid);
        double size = bar * 0.72, logo = bar * 2.15, a = x + w - logo, b = bar * 1.42;
        double wide = Math.Min(w - logo - 24, Width(title, size) + (bar * 1.5));
        Shape(Box(x, y + bar, w - logo, 3) + Poly((a - 14, y), (x + w, y), (x + w, y + b), (a + 18, y + b), (a - 14, y + b - 32))
            + Poly((x, y + h - 18), (x + tagW, y + h - 18), (x + tagW + 14, y + h), (x, y + h)), Orange);
        Shape(Poly((a - 9, y), (x + w, y), (x + w, y + b - 5), (a + 20, y + b - 5), (a - 9, y + b - 34)), Ink);
        Shape(Poly((x, y), (x + wide, y), (x + wide - (bar * 0.7), y + bar), (x, y + bar))
            + Poly((x + w - 190, y + h - 18), (x + w, y + h - 18), (x + w, y + h), (x + w - 204, y + h)), White);
        Text(title, x + 16, y + (bar / 2), size, Ink, -1, wide - (bar * 0.9));
        if (note.Length > 0)
            Text(note, a - (bar * 0.5), y + (bar / 2), size * 0.62, Muted, 1);

        FnsCircleF.Draw(this, a + 2, y + 3, logo, b - 12);
        Text(tag, x + 12, y + h - 8.5, 14, Ink, -1, tagW - 16);
        Text("FARVANE NAVAL SYSTEMS", x + w - 10, y + h - 8.5, 14, Ink, 1);
    }

    /// <summary>A segmented gauge bent round a centre, from one angle to another (degrees, clockwise from the right).</summary>
    public void Gauge(double x, double y, double r, double from, double to, double share, int n, string colour)
    {
        var lit = new StringBuilder();
        var dark = new StringBuilder();
        for (int i = 0; i < n; i++)
        {
            double s = from + ((to - from) * i / n), e = from + ((to - from) * (i + 0.72) / n);
            StringBuilder data = i < Math.Round(share * n) ? lit : dark;
            data.Append(Poly(At(x, y, r - 3.5, s), At(x, y, r + 3.5, s), At(x, y, r + 3.5, e), At(x, y, r - 3.5, e)));
        }

        if (dark.Length > 0)
            Shape(dark.ToString(), Line);

        if (lit.Length > 0)
            Shape(lit.ToString(), colour);
    }

    /// <summary>The point <paramref name="r"/> from x, y at <paramref name="degrees"/> (clockwise from the right).</summary>
    public static (double X, double Y) At(double x, double y, double r, double degrees) =>
        (x + (r * Math.Cos(degrees * Math.PI / 180)), y + (r * Math.Sin(degrees * Math.PI / 180)));

    /// <summary>A rounded box centred on x, y: half-width, half-height and corner radius.</summary>
    public static string Pill(double x, double y, double w, double h, double r)
    {
        r = Math.Min(r, Math.Min(w, h));
        var data = new StringBuilder();
        Put(data, 'M', x - w + r, y - h);
        Put(data, 'L', x + w - r, y - h);
        Bend(data, x + w - r, y - h, r, false, true, x + w, y - h + r);
        Put(data, 'L', x + w, y + h - r);
        Bend(data, x + w, y + h - r, r, false, true, x + w - r, y + h);
        Put(data, 'L', x - w + r, y + h);
        Bend(data, x - w + r, y + h, r, false, true, x - w, y + h - r);
        Put(data, 'L', x - w, y - h + r);
        Bend(data, x - w, y - h + r, r, false, true, x - w + r, y - h);
        return data.Append('Z').ToString();
    }

    /// <summary>The text with signs the letters lack spelled out: "→" as "->", "½" as "1/2", "…" as "...".</summary>
    public static string Plain(string text)
    {
        if (text.IndexOf('\u2192') < 0 && text.IndexOf('\u00BD') < 0 && text.IndexOf('\u2026') < 0 && text.IndexOf('\u00BC') < 0)
            return text;

        return text.Replace("\u2192", "->").Replace("\u00BD", "1/2").Replace("\u00BC", "1/4").Replace("\u2026", "...");
    }

    // A character the font lacks: a space for any space (block names use a thin one before "m"), a near one for a few, else "?".
    private static (float Step, string Path) Letter(char c)
    {
        if (Letters.TryGetValue(c, out (float, string) known))
            return known;

        char near = char.IsWhiteSpace(c) ? ' ' : c switch
        {
            '\u00B2' => '2', '\u00B3' => '3', '\u00D7' => 'x', '\u2013' or '\u2014' or '\u2212' => '-', '\u2018' or '\u2019' => '\'', '\u201C' or '\u201D' => '"',
            '\u2026' => '.', '\u00B0' => 'o', _ => '?',
        };
        return Letters.TryGetValue(near, out known) ? known : Letters['?'];
    }

    private static Dictionary<char, (float, string)> Read()
    {
        var all = new Dictionary<char, (float, string)>();
        foreach (string row in FnsLetters.Data.Split('|'))
        {
            string[] part = row.Split(':');
            if (part.Length == 3)
                all[(char)int.Parse(part[0], CultureInfo.InvariantCulture)] = (int.Parse(part[1], CultureInfo.InvariantCulture), part[2]);
        }

        return all;
    }

    // The most texels a shape can take of a page row, from its curves: 6 for each when filled, 8 when stroked, and 40 for the shape.
    // Measured with the game's own Slug library (4.1.1.97) over the letters, icons, grids and frames: 5.8 and 7.2.
    private static int Load(string data, bool fill, bool stroke)
    {
        int curves = 0;
        char op = 'M';
        bool number = false;
        int values = 0;
        foreach (char c in data)
        {
            if (char.IsLetter(c))
            {
                curves += Curves(op, values) + (c == 'Z' ? 1 : 0);
                op = c;
                values = 0;
                number = false;
                continue;
            }

            bool digit = char.IsDigit(c) || c == '.' || c == '-';
            values += c == '-' || (digit && !number) ? 1 : 0;
            number = digit;
        }

        curves += Curves(op, values);
        return (fill ? (6 * curves) + 40 : 0) + (stroke ? (8 * curves) + 40 : 0);
    }

    // The curves of one letter of path data with this many numbers: the game makes two of a C, and Bend up to twelve of an A.
    private static int Curves(char op, int values) => op switch
    {
        'H' or 'V' => values,
        'M' => Math.Max(0, (values / 2) - 1),
        'L' => values / 2,
        'Q' => values / 4,
        'C' => values / 6 * 2,
        'A' => values / 7 * 12,
        _ => 0,
    };

    // The part with room for a shape of this load, or a new one.
    private object Part(int load)
    {
        if (_part == null || _load + load > Row)
        {
            _part = FnsAvalonia.Control("Controls.Canvas");
            _load = 0;
            FnsReflect.Set(_part, "IsHitTestVisible", false);
            object area = FnsReflect.New(FnsReflect.Avalonia("Avalonia.Rect"), -Far, -Far, 2 * Far, 2 * Far);
            FnsReflect.Set(_part, "Clip", FnsReflect.New(FnsReflect.Avalonia("Avalonia.Media.RectangleGeometry"), area));
            FnsAvalonia.Add(Canvas, _part);
        }

        _load += load;
        return _part;
    }

    // Path data (M L H V Q C A Z, absolute) scaled and moved.
    private static void Place(StringBuilder to, string path, double k, double dx, double dy)
    {
        int i = 0;
        char op = 'M';
        double px = 0, py = 0;                                              // the pen, in the path's own units
        double sx = 0, sy = 0;                                              // where the subpath started (the pen after Z)
        var v = new double[7];
        while (i < path.Length)
        {
            char c = path[i];
            if (c == ' ' || c == ',')
            {
                i++;
                continue;
            }

            if (char.IsLetter(c))
            {
                op = c;
                i++;
                if (op == 'Z')
                {
                    to.Append('Z');
                    (px, py) = (sx, sy);
                }

                continue;
            }

            int n = op switch { 'H' or 'V' => 1, 'Q' => 4, 'C' => 6, 'A' => 7, _ => 2 };
            for (int j = 0; j < n; j++)
                v[j] = Number(path, ref i);

            (double fromX, double fromY) = (px, py);
            px = op == 'V' ? px : op == 'H' ? v[0] : v[n - 2];
            py = op == 'H' ? py : v[n - 1];
            if (op == 'A')
            {
                Bend(to, (fromX * k) + dx, (fromY * k) + dy, v[0] * k, v[3] != 0, v[4] != 0, (px * k) + dx, (py * k) + dy, v[0] > 0 ? v[1] / v[0] : 1);
                continue;
            }

            if (n < 4)
            {
                Put(to, op == 'M' ? 'M' : 'L', (px * k) + dx, (py * k) + dy);
            }
            else
            {
                to.Append(op);
                for (int j = 0; j < n; j++)
                    to.Append(j == 0 ? string.Empty : " ").Append(Say((v[j] * k) + (j % 2 == 0 ? dx : dy)));
            }

            if (op == 'M')
            {
                (sx, sy) = (px, py);
                op = 'L';
            }
        }
    }

    // A round arc as curves of at most 30 degrees: the game's UI renderer draws the arcs of path data wrongly. An elliptical
    // arc (unrotated, radii r and r * squash) is a round one in space squashed along y: worked there, its points squashed back.
    private static void Bend(StringBuilder to, double x0, double y0, double r, bool large, bool clockwise, double x1, double y1, double squash = 1)
    {
        if (squash <= 0)
            squash = 1;

        double ys = squash;
        y0 /= ys;
        y1 /= ys;
        double mx = (x1 - x0) / 2, my = (y1 - y0) / 2, half = Math.Sqrt((mx * mx) + (my * my));
        if (half < 1e-9)
            return;

        double off = Math.Sqrt(Math.Max(0, (r * r) - (half * half))) * (large == clockwise ? 1 : -1);
        r = Math.Max(r, half);
        double cx = x0 + mx + (my / half * off), cy = y0 + my - (mx / half * off);
        double a = Math.Atan2(y0 - cy, x0 - cx), sweep = Math.Atan2(y1 - cy, x1 - cx) - a;
        if (clockwise && sweep < 0)
            sweep += 2 * Math.PI;
        else if (!clockwise && sweep > 0)
            sweep -= 2 * Math.PI;

        int n = (int)Math.Ceiling(Math.Abs(sweep) / (Math.PI / 6));
        double step = sweep / n, far = r / Math.Cos(step / 2);
        for (int i = 0; i < n; i++)
        {
            double m = a + (step * (i + 0.5)), e = a + (step * (i + 1));
            to.Append('Q').Append(Say(cx + (far * Math.Cos(m)))).Append(' ').Append(Say((cy + (far * Math.Sin(m))) * ys)).Append(' ')
                .Append(Say(cx + (r * Math.Cos(e)))).Append(' ').Append(Say((cy + (r * Math.Sin(e))) * ys));
        }
    }

    private static double Number(string path, ref int i)
    {
        while (path[i] == ' ' || path[i] == ',')
            i++;

        int from = i++;
        while (i < path.Length && (char.IsDigit(path[i]) || path[i] == '.'))
            i++;

        return double.Parse(path.Substring(from, i - from), NumberStyles.Float, CultureInfo.InvariantCulture);
    }

    private static void Put(StringBuilder data, char op, double x, double y) =>
        data.Append(op).Append(Say(x)).Append(' ').Append(Say(y));

    private static string Say(double value) => value.ToString("0.###", CultureInfo.InvariantCulture);
}

/// <summary>The Circle F in frame corners: the mod's import of kits/mod-ui/assets/FNSCircleF.png.</summary>
public static class FnsCircleF
{
    private const double Aspect = 272.0 / 244.0;                            // the picture's width over its height
    private static object? _picture;
    private static bool _tried;

    /// <summary>The AssetID of the mod's FNSCircleF.png. Set it in the app's Start; null leaves the corner empty.</summary>
    public static string? Asset { get; set; }

    /// <summary>Why it is missing, or null (for tests).</summary>
    public static string? Fault { get; private set; }

    /// <summary>In a corner <paramref name="wide"/> broad, as high as <paramref name="tall"/>.</summary>
    public static void Draw(FnsPaint on, double x, double y, double wide, double tall)
    {
        if (Picture() is not { } picture)
            return;

        double w = tall * Aspect;
        object image = FnsAvalonia.Control("Controls.Image");
        FnsReflect.Set(image, "Source", picture);
        FnsReflect.Set(image, "Width", w);
        FnsReflect.Set(image, "Height", tall);
        FnsReflect.Set(image, "IsHitTestVisible", false);
        FnsReflect.CallStatic(on.Canvas.GetType(), "SetLeft", image, x + ((wide - w) / 2));
        FnsReflect.CallStatic(on.Canvas.GetType(), "SetTop", image, y);
        on.Add(image);
    }

    // The game's own converter from a UI picture's handle (the one its screens use).
    private static object? Picture()
    {
        if (_tried)
            return _picture;

        if (Asset == null)
        {
            Fault = "no FnsCircleF.Asset";                                  // not latched: the app may set it later
            return null;
        }

        _tried = true;

        try
        {
            object converter = Activator.CreateInstance(FnsReflect.Type("Keen.VRage.UI.AvaloniaInterface.Bitmaps.MarkupImageInputHandler", "VRage.UI"))!;
            foreach (System.Reflection.MethodInfo m in converter.GetType().GetMethods())
                if (m.Name == "Convert" && m.GetParameters().Length == 4)
                    _picture = m.Invoke(converter, new object?[] { FnsToolbar.Picture(Guid.Parse(Asset)), FnsReflect.Avalonia("Avalonia.Media.IImage"), null, CultureInfo.InvariantCulture });

            if (_picture == null)
                throw new MissingMemberException("MarkupImageInputHandler", "Convert");
        }
        catch (Exception error)
        {
            Fault = (error.InnerException ?? error).Message;                // the corner stays empty
        }

        return _picture;
    }
}
