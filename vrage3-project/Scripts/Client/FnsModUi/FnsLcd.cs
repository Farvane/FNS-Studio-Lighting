// FNS mod UI kit: block (LCD) screens in the FNS screen look (owner, 2026-12-20: the PiP Fabricator screens' look is the FNS
// standard for screen GUIs). From FNS PiP's PipStationPicture and PipStationScreens. A picture is drawn into an off-screen target
// that a runtime LCD material shows on one model piece. Everything is cut from one picture of letters and shapes (FnsScreenArt):
// span-based draw calls cannot go through reflection, and the game draws lines brighter than images of the same colour. Text in
// an alphabet that picture does not have falls back to the game's own LCD font. The art is streamed: a picture drawn before it
// has arrived in full is blurred, so draw a new picture again a few times in the first seconds (PiP: 0.5, 2.5, 6, 15 and 30 s).
// The game keeps a UI picture at full size only in a frame it is drawn in; in other frames the player's texture quality
// applies (Medium = half, Low = a quarter: unreadable letters, FNS PiP player report 2026-12-21). So call Hold() every frame
// while the screens exist: it draws the art into a tiny hidden target, which keeps it sharp.
#nullable enable
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Reflection;
using Keen.VRage.Core.Game.Systems;
using Keen.VRage.Library.Definitions;
using Keen.VRage.Library.Mathematics;
using Keen.VRage.Library.Utils;

namespace Fns.ModUi;

/// <summary>Where a text stands from its x.</summary>
public enum FnsLcdSide
{
    /// <summary>Starts at x.</summary>
    Left,

    /// <summary>Centred on x.</summary>
    Middle,

    /// <summary>Ends at x.</summary>
    Right,
}

/// <summary>The FNS screen palette for block screens: darker than the overlay values, because the game's display material
/// brightens them (FNS PiP, seen in game 2026-12-20); these come out as the approved drawing.</summary>
public static class FnsLcdColors
{
    /// <summary>Screen ground.</summary>
    public static readonly ColorSRGB Ground = new ColorSRGB(9, 10, 13, 255);

    /// <summary>Faint grid lines.</summary>
    public static readonly ColorSRGB Grid = new ColorSRGB(40, 20, 10, 255);

    /// <summary>Title tab, text.</summary>
    public static readonly ColorSRGB White = new ColorSRGB(205, 209, 213, 255);

    /// <summary>The machine's work, rules, tags.</summary>
    public static readonly ColorSRGB Orange = new ColorSRGB(240, 80, 0, 255);

    /// <summary>Information.</summary>
    public static readonly ColorSRGB Blue = new ColorSRGB(56, 132, 208, 255);

    /// <summary>On, normal.</summary>
    public static readonly ColorSRGB Green = new ColorSRGB(34, 144, 84, 255);

    /// <summary>Caution.</summary>
    public static readonly ColorSRGB Yellow = new ColorSRGB(228, 152, 28, 255);

    /// <summary>Failed.</summary>
    public static readonly ColorSRGB Red = new ColorSRGB(205, 48, 40, 255);

    /// <summary>Secondary text.</summary>
    public static readonly ColorSRGB Muted = new ColorSRGB(104, 112, 120, 255);

    /// <summary>Off, unlit.</summary>
    public static readonly ColorSRGB Off = new ColorSRGB(80, 86, 92, 255);

    /// <summary>Dark edges.</summary>
    public static readonly ColorSRGB Edge = new ColorSRGB(44, 50, 56, 255);

    /// <summary>A screen without power.</summary>
    public static readonly ColorSRGB Black = new ColorSRGB(0, 0, 0, 255);
}

/// <summary>One letter: where it is in the art, its size there, its step and its left margin.</summary>
internal readonly struct FnsLcdLetter
{
    public FnsLcdLetter(BoundingBox2I cut, float wide, float tall, float step, float left)
    {
        Cut = cut;
        Wide = wide;
        Tall = tall;
        Step = step;
        Left = left;
    }

    public BoundingBox2I Cut { get; }

    public float Wide { get; }

    public float Tall { get; }

    public float Step { get; }

    public float Left { get; }
}

/// <summary>The letters of <see cref="FnsScreenArt"/>, in three sizes.</summary>
internal sealed class FnsLcdLetters
{
    private static FnsLcdLetters? _shared;

    private readonly SortedDictionary<int, Dictionary<char, FnsLcdLetter>> _sets = new SortedDictionary<int, Dictionary<char, FnsLcdLetter>>();

    private FnsLcdLetters()
    {
        foreach (string row in FnsScreenArt.Letters.Split(';'))
        {
            string[] t = row.Split(',');
            var n = new int[t.Length];
            for (int i = 0; i < n.Length; i++)
                n[i] = int.Parse(t[i], CultureInfo.InvariantCulture);

            if (!_sets.TryGetValue(n[0], out Dictionary<char, FnsLcdLetter>? set))
                _sets[n[0]] = set = new Dictionary<char, FnsLcdLetter>();

            set[(char)n[1]] = new FnsLcdLetter(new BoundingBox2I(new Vector2I(n[2], n[3]), new Vector2I(n[2] + n[4], n[3] + n[5])), n[4], n[5], n[6] / 100f, n[7]);
        }
    }

    public static FnsLcdLetters Shared => _shared ??= new FnsLcdLetters();

    public bool Knows(string text) => Holds(_sets[36], text);

    // The smallest set that is not enlarged at this size (the largest set has the basic letters only).
    public (int Size, Dictionary<char, FnsLcdLetter> Set) For(float size, string text)
    {
        (int, Dictionary<char, FnsLcdLetter>) best = (36, _sets[36]);
        foreach (KeyValuePair<int, Dictionary<char, FnsLcdLetter>> set in _sets)
        {
            if (!Holds(set.Value, text))
                break;

            best = (set.Key, set.Value);
            if (set.Key >= size)
                break;
        }

        return best;
    }

    public float Width(string text)
    {
        float w = 0f;
        foreach (char c in text)
            w += _sets[64].TryGetValue(c, out FnsLcdLetter l) ? l.Step : 30f;

        return w / 64f;
    }

    private static bool Holds(Dictionary<char, FnsLcdLetter> set, string text)
    {
        foreach (char c in text)
            if (!set.ContainsKey(c))
                return false;

        return true;
    }
}

/// <summary>One picture on one screen piece of a block's render model (main thread). Places and sizes are in the screen's own
/// units, about a millimetre each.</summary>
public sealed class FnsLcdPicture : IDisposable
{
    private const string StockLcdMaterial = "8a35c12c-0fb9-45fa-be7b-6d97cb624c75";

    // The font the game's own LCD blocks use by default (LcdMultiPanelDefinition).
    private const string StockLcdFont = "984b5200-190a-456a-bcf0-5c1c7afe0028";

    // Picture points for one unit, so that it stays sharp close up.
    private const float Fine = 2f;

    // The letters' em for a size of one.
    private const float Em = 1.18f;

    private readonly object _ui;
    private readonly object _target;
    private readonly object _hold;
    private readonly IDisposable _material;
    private readonly object _font;
    private readonly float _fontEm;
    private readonly MethodInfo _image;
    private readonly MethodInfo _string;
    private readonly MethodInfo _batchFor;
    private readonly object _art;
    private readonly Dictionary<string, object> _others = new Dictionary<string, object>(StringComparer.Ordinal);
    private object? _batch;
    private Measurer? _measure;
    private bool _disposed;

    /// <summary>
    /// A picture <paramref name="width"/> x <paramref name="height"/> units on the piece <paramref name="part"/> (default the stock
    /// "LCDScreen_Off") of <paramref name="model"/>, a block's render model; <paramref name="contracts"/> is the client's render
    /// contracts. Needs <see cref="FnsScreenArt.Asset"/>.
    /// </summary>
    public FnsLcdPicture(Session session, object contracts, object model, string name, int width, int height, string part = "LCDScreen_Off")
    {
        Width = width;
        Height = height;
        string asset = FnsScreenArt.Asset ?? throw new InvalidOperationException("FnsScreenArt.Asset is not set");
        _ui = FnsReflect.Call(contracts, "GetUISystem") ?? throw new MissingMemberException("contracts", "GetUISystem");
        object lcd = FnsReflect.CallGeneric(session.SessionComponents, "TryGet",
                FnsReflect.Type("Keen.Game2.Client.WorldObjects.CubeBlocks.Render.Lcd.LcdContentRendererSessionComponent", "Game2.Client"))
            ?? throw new InvalidOperationException("no LCD renderer");
        if (!Singleton<DefinitionManager>.Instance.TryGetDefinition(Guid.Parse(StockLcdMaterial), out Definition? stock))
            throw new InvalidOperationException("the stock LCD material is missing");

        var art = new ResourceHandle(Guid.Parse(asset));
        _art = art;
        Call(Method(_ui, "PreloadTexture", 1), _ui, art);
        MethodInfo create = lcd.GetType().GetMethod("CreateRuntimeLcdMaterial", FnsReflect.Any) ?? throw new MissingMemberException("LcdContentRendererSessionComponent", "CreateRuntimeLcdMaterial");
        MethodInfo getFont = _ui.GetType().GetMethod("GetFont") ?? throw new MissingMemberException("UISystem", "GetFont");
        _font = getFont.Invoke(_ui, new[] { Activator.CreateInstance(getFont.GetParameters()[0].ParameterType, Guid.Parse(StockLcdFont)) })!;
        _fontEm = Convert.ToSingle(FnsReflect.Get(_font, "EmSizePx"), CultureInfo.InvariantCulture);
        Type batch = FnsReflect.Type("Keen.VRage.Render.Contracts.IDrawBatch", "VRage.Render");
        _image = batch.GetMethod("DrawImage") ?? throw new MissingMemberException("IDrawBatch", "DrawImage");
        _string = batch.GetMethod("DrawString") ?? throw new MissingMemberException("IDrawBatch", "DrawString");
        _batchFor = Method(_ui, "CreateImmediateBatchFor", 2);

        // Last, so nothing above can fail and leave a target behind.
        MethodInfo offscreen = Method(contracts, "CreateOffscreenTarget", 2);
        _target = Call(offscreen, contracts, "FNS " + name, new Vector2I((int)(width * Fine), (int)(height * Fine)))!;
        try
        {
            _hold = Call(offscreen, contracts, "FNS " + name + " hold", new Vector2I(4, 4))!;
            _material = (IDisposable)create.Invoke(lcd, new[] { stock, (float)width / height, Enum.ToObject(create.GetParameters()[2].ParameterType, 0), FnsReflect.Get(_target, "TextureHandle") })!;
            Call(Method(model, "SetMaterial", 2), model, StringId.Get(part), FnsReflect.Get(_material, "Material"));
        }
        catch (Exception)
        {
            _material?.Dispose();
            (_hold as IDisposable)?.Dispose();
            (_target as IDisposable)?.Dispose();
            throw;
        }
    }

    private delegate Vector2 Measurer(ReadOnlySpan<char> text);

    /// <summary>Width in units.</summary>
    public int Width { get; }

    /// <summary>Height in units.</summary>
    public int Height { get; }

    /// <summary>How wide a text is at a size.</summary>
    public static float Measure(string text, float size) => FnsLcdLetters.Shared.Width(text) * size * Em;

    /// <summary>Draws one whole picture on <paramref name="ground"/>.</summary>
    public void Draw(ColorSRGB ground, Action<FnsLcdPicture> paint)
    {
        ParameterInfo[] ps = _batchFor.GetParameters();
        object second = ps[1].ParameterType.IsEnum ? Enum.ToObject(ps[1].ParameterType, 0) : Convert.ChangeType(0, ps[1].ParameterType, CultureInfo.InvariantCulture);
        using var batch = (IDisposable)Call(_batchFor, _ui, _target, second)!;   // 4.1.1.97: (target, layer, string name = ...)
        _batch = batch;
        try
        {
            Box(0f, 0f, Width, Height, ground);
            paint(this);
        }
        finally
        {
            _batch = null;
        }
    }

    /// <summary>
    /// Keeps the art at full size: call it every frame while the screens exist (one picture of a block is enough when it has
    /// loaded every <see cref="Picture"/> the block's screens use). Draws the kit's art and this picture's other pictures, one
    /// point each, into a hidden 4 x 4 target; the screen itself is not touched.
    /// </summary>
    public void Hold()
    {
        if (_disposed)
            return;

        ParameterInfo[] ps = _batchFor.GetParameters();
        object second = ps[1].ParameterType.IsEnum ? Enum.ToObject(ps[1].ParameterType, 0) : Convert.ChangeType(0, ps[1].ParameterType, CultureInfo.InvariantCulture);
        using var batch = (IDisposable)Call(_batchFor, _ui, _hold, second)!;
        var spot = new BoundingBox2(new Vector2(0f, 0f), new Vector2(1f, 1f));
        _image.Invoke(batch, new[] { _art, spot, FnsLcdColors.Black, true, null, FnsScreenArt.Box });
        foreach (object other in _others.Values)
            _image.Invoke(batch, new[] { other, spot, FnsLcdColors.Black, true, null, new BoundingBox2I(new Vector2I(0, 0), new Vector2I(1, 1)) });
    }

    /// <summary>A filled box.</summary>
    public void Box(float x, float y, float w, float h, ColorSRGB ink) => Shape(FnsScreenArt.Box, x, y, w, h, ink);

    /// <summary>A shape of the art, stretched to a box.</summary>
    public void Shape(BoundingBox2I cut, float x, float y, float w, float h, ColorSRGB ink)
    {
        if (w <= 0f || h <= 0f)
            return;

        _image.Invoke(_batch, new[]
        {
            _art, new BoundingBox2(new Vector2(x * Fine, y * Fine), new Vector2((x + w) * Fine, (y + h) * Fine)), ink, true, null, cut,
        });
    }

    /// <summary>Another picture of the mod (its own art, by AssetID), loaded once, for <see cref="Shape(object, BoundingBox2I, float, float, float, float, ColorSRGB)"/>.</summary>
    public object Picture(string asset)
    {
        if (_others.TryGetValue(asset, out object? known))
            return known;

        object handle = new ResourceHandle(Guid.Parse(asset));
        Call(Method(_ui, "PreloadTexture", 1), _ui, handle);
        _others[asset] = handle;
        return handle;
    }

    /// <summary>A shape of another picture of the mod (from <see cref="Picture"/>), stretched to a box.</summary>
    public void Shape(object picture, BoundingBox2I cut, float x, float y, float w, float h, ColorSRGB ink)
    {
        if (w <= 0f || h <= 0f)
            return;

        _image.Invoke(_batch, new[]
        {
            picture, new BoundingBox2(new Vector2(x * Fine, y * Fine), new Vector2((x + w) * Fine, (y + h) * Fine)), ink, true, null, cut,
        });
    }

    /// <summary>A box without its upper left and lower right corner: what can be pressed has this shape.</summary>
    public void Plate(float x, float y, float w, float h, ColorSRGB ink, float cut = 12f)
    {
        Shape(FnsScreenArt.BottomRight, x, y, cut, cut, ink);
        Box(x + cut, y, w - cut, cut, ink);
        Box(x, y + cut, w, h - (2f * cut), ink);
        Box(x, y + h - cut, w - cut, cut, ink);
        Shape(FnsScreenArt.TopLeft, x + w - cut, y + h - cut, cut, cut, ink);
    }

    /// <summary>One line of text, its middle at y; made smaller to fit its room (0 = all it needs).</summary>
    public void Text(string text, float x, float y, float size, ColorSRGB ink, float room = 0f, FnsLcdSide side = FnsLcdSide.Left)
    {
        text = FnsPaint.Plain(text);
        if (text.Length == 0)
            return;

        FnsLcdLetters letters = FnsLcdLetters.Shared;
        if (!letters.Knows(text))
        {
            Foreign(text, x, y, size, ink, room, side);
            return;
        }

        float wide = Measure(text, size);
        if (room > 0f && wide > room)
        {
            size *= room / wide;
            wide = room;
        }

        x -= side == FnsLcdSide.Right ? wide : side == FnsLcdSide.Middle ? wide / 2f : 0f;
        (int from, Dictionary<char, FnsLcdLetter> set) = letters.For(size * Em * Fine, text);
        float s = size * Em / from;
        foreach (char c in text)
        {
            FnsLcdLetter l = set[c];
            if (c != ' ')
                Shape(l.Cut, x - (l.Left * s), y - (l.Tall * s / 2f), l.Wide * s, l.Tall * s, ink);

            x += l.Step * s;
        }
    }

    /// <summary>
    /// Frees the material and the picture. The model piece keeps pointing at that material: dispose only when the block's
    /// model goes away with it (the block removed, the world left), never to blank a screen that stays (draw it black).
    /// </summary>
    public void Dispose()
    {
        if (_disposed)
            return;

        _disposed = true;
        _material.Dispose();
        (_hold as IDisposable)?.Dispose();
        (_target as IDisposable)?.Dispose();
    }

    // The method <paramref name="name"/> taking <paramref name="parameters"/> arguments: one with exactly that many, else one
    // whose further parameters are all optional (CreateImmediateBatchFor gained a "name = ..." parameter; FNS PiP, 2026-12-20).
    // Call it with Call, which fills those in.
    private static MethodInfo Method(object target, string name, int parameters)
    {
        for (int pass = 0; pass < 2; pass++)
        {
            for (Type? t = target.GetType(); t != null; t = t.BaseType)
                foreach (MethodInfo m in t.GetMethods(FnsReflect.Any | BindingFlags.DeclaredOnly))
                    if (m.Name == name && Fits(m, parameters, pass == 1))
                        return m;

            foreach (Type i in target.GetType().GetInterfaces())
                foreach (MethodInfo m in i.GetMethods())
                    if (m.Name == name && Fits(m, parameters, pass == 1))
                        return m;
        }

        throw new MissingMemberException(target.GetType().Name, name);
    }

    private static bool Fits(MethodInfo m, int parameters, bool optionalAfter)
    {
        if (m.IsGenericMethodDefinition)
            return false;

        ParameterInfo[] ps = m.GetParameters();
        if (ps.Length == parameters)
            return true;

        if (!optionalAfter || ps.Length < parameters)
            return false;

        for (int i = parameters; i < ps.Length; i++)
            if (!ps[i].IsOptional)
                return false;

        return true;
    }

    // Invokes m with these arguments and the defaults of any optional parameters after them.
    private static object? Call(MethodInfo m, object target, params object?[] given)
    {
        ParameterInfo[] ps = m.GetParameters();
        if (ps.Length == given.Length)
            return m.Invoke(target, given);

        var all = new object?[ps.Length];
        for (int i = 0; i < ps.Length; i++)
            all[i] = i < given.Length ? given[i] : ps[i].HasDefaultValue ? ps[i].DefaultValue : Type.Missing;

        return m.Invoke(target, all);
    }

    // MeasureString takes a span, which reflection cannot pass: a delegate can.
    private void Foreign(string text, float x, float y, float size, ColorSRGB ink, float room, FnsLcdSide side)
    {
        _measure ??= (Measurer)Delegate.CreateDelegate(typeof(Measurer), _font, _font.GetType().GetMethod("MeasureString", new[] { typeof(ReadOnlySpan<char>) })
            ?? throw new MissingMemberException("Font", "MeasureString"));
        Vector2 full = _measure(text.AsSpan());
        float scale = size * Em * Fine / _fontEm;
        float wide = full.X * scale;
        if (room > 0f && wide > room * Fine)
        {
            scale *= room * Fine / wide;
            wide = room * Fine;
        }

        x = (x * Fine) - (side == FnsLcdSide.Right ? wide : side == FnsLcdSide.Middle ? wide / 2f : 0f);
        _string.Invoke(_batch, new[] { _font, new Vector2(x, (y * Fine) - (full.Y * scale / 2f)), ink, text, scale, true, null, 0f });
    }
}

/// <summary>The parts every FNS block screen shares (from the PiP Fabricator's screens).</summary>
public static class FnsLcdFrame
{
    /// <summary>
    /// The grid, the white title tab, the rule and the Circle F's corner in <paramref name="tone"/>, and with <paramref name="foot"/>
    /// the footer tags (<paramref name="tag"/>, default the mod's name in capitals, and FARVANE NAVAL SYSTEMS) with an optional
    /// <paramref name="hint"/> between them. <paramref name="tagWide"/> fixes the tag's width (PiP: 150); 0 fits it to the tag.
    /// </summary>
    public static void Draw(FnsLcdPicture p, string title, string note, ColorSRGB tone, float bar = 44f, bool foot = true, string hint = "", string? tag = null, float tagWide = 0f)
    {
        float w = p.Width, h = p.Height;
        for (float x = 24; x < w; x += 48)
            p.Box(x, 0, 1, h, FnsLcdColors.Grid);

        for (float y = 24; y < h; y += 48)
            p.Box(0, y, w, 1, FnsLcdColors.Grid);

        float corner = bar * 2.15f, size = bar * 0.72f, slope = bar * 0.7f;
        float wide = MathF.Min(w - corner - 60, FnsLcdPicture.Measure(title, size) + (bar * 1.5f));
        p.Box(0, 0, wide - slope, bar, FnsLcdColors.White);
        p.Shape(FnsScreenArt.TopLeft, wide - slope, 0, slope, bar, FnsLcdColors.White);
        p.Text(title, 16, bar / 2, size, FnsLcdColors.Ground, wide - slope - 18);
        p.Box(0, bar, w - corner, 3, tone);
        if (note.Length > 0)
            p.Text(note, w - corner - (bar * 0.5f), bar / 2, size * 0.62f, FnsLcdColors.Muted, w - corner - wide - (bar * 0.5f), FnsLcdSide.Right);

        float left = w - corner, low = bar * 1.42f;
        Corner(p, left - 14, w, low, 32, tone);
        Corner(p, left - 9, w, low - 5, 29, FnsLcdColors.Ground);
        float tall = low - 12, broad = tall * 136f / 122f;
        p.Shape(FnsScreenArt.CircleF, left + ((corner - broad) / 2) + 2, 3, broad, tall, FnsLcdColors.White);
        if (!foot)
            return;

        tag ??= (FnsUi.Session.App?.Name ?? "FNS").ToUpperInvariant();
        float tagW = tagWide > 0f ? tagWide : MathF.Min(w * 0.45f, FnsLcdPicture.Measure(tag, 14) + 30);
        p.Box(0, h - 18, tagW, 18, tone);
        p.Shape(FnsScreenArt.BottomLeft, tagW, h - 18, 14, 18, tone);
        p.Text(tag, 10, h - 8.5f, 14, FnsLcdColors.Ground, tagW - 14);
        p.Box(w - 190, h - 18, 190, 18, FnsLcdColors.White);
        p.Shape(FnsScreenArt.BottomRight, w - 204, h - 18, 14, 18, FnsLcdColors.White);
        p.Text("FARVANE NAVAL SYSTEMS", w - 10, h - 8.5f, 14, FnsLcdColors.Ground, 0, FnsLcdSide.Right);
        p.Text(hint, w / 2, h - 9.5f, 17, FnsLcdColors.White, 0, FnsLcdSide.Middle);
    }

    /// <summary>A heading: the word, then a tag that runs out into a line.</summary>
    public static void Heading(FnsLcdPicture p, string text, float x, float y, float w, float size, ColorSRGB tone)
    {
        p.Text(text, x, y, size, FnsLcdColors.White);
        float a = x + FnsLcdPicture.Measure(text, size) + 10;
        p.Box(a, y - 6, 26, 6, tone);
        p.Shape(FnsScreenArt.BottomLeft, a + 26, y - 6, 8, 6, tone);
        p.Shape(FnsScreenArt.TopRight, a, y, 6, 4, tone);
        p.Box(a + 6, y, 28, 4, tone);
        p.Box(a + 34, y + 1, x + w - a - 34, 3, tone);
    }

    /// <summary>A bar of <paramref name="n"/> blocks, <paramref name="share"/> of them lit; what is missing is dots.</summary>
    public static void Blocks(FnsLcdPicture p, float x, float y, float w, float h, float share, int n, ColorSRGB ink)
    {
        float step = w / n;
        int full = (int)MathF.Floor((Math.Clamp(share, 0f, 1f) * n) + 0.001f);
        for (int i = 0; i < n; i++)
        {
            if (i < full)
            {
                p.Box(x + (i * step), y, step - 4, h, ink);
                continue;
            }

            p.Box(x + ((i + 0.42f) * step), y + (h * 0.3f) - 2, 4, 4, FnsLcdColors.Off);
            p.Box(x + ((i + 0.42f) * step), y + (h * 0.7f) - 2, 4, 4, FnsLcdColors.Off);
        }

        p.Box(x, y + h + 6, w, 3, ink);
    }

    private static void Corner(FnsLcdPicture p, float x, float right, float low, float cut, ColorSRGB ink)
    {
        p.Box(x, 0, right - x, low - cut, ink);
        p.Shape(FnsScreenArt.TopRight, x, low - cut, cut, cut, ink);
        p.Box(x + cut, low - cut, right - x - cut, cut, ink);
    }
}
