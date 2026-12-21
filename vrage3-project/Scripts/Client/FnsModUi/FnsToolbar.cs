// FNS mod UI kit: a mod's own buttons on the engineer's toolbar and in the G-screen (proven in FNS PiP, 2026-12-20).
// A button is the game's own action tile (ToolbarActionTile): its key fires at once and the tool in the engineer's hand
// stays (the game's "light selection", what a ship's action buttons do). The tile holds nothing but the game's types:
// which button it is stands in two texts of its DetailModelButtonToolbarAction (DetailModelType = the mod's key, MethodName
// = the button's id), so it is saved with the world and can be dragged like any tile. A world without the mod loads, and
// the game removes the tiles itself ("toolbar tiles with unknown data were removed"). NEVER rename a key or an id once
// published: players' saved toolbars hold them.
// The G-screen offers them on a page made at run time (a subclass of its abstract TileModel; no items, no definitions):
// added to the mod's own build-menu category when it has one (PiP: "FNS PiP" > Orders), else in a category of its own.
// What a button shows (name, enabled and why not, on) comes from an FnsRadialItem the app gives for it, so the toolbar
// and the app's radial never differ. Icons are mod pictures (AssetIDs from the Mod Editor import); the Builder leaves a
// picture nothing refers to out of the published mod, so a definition must refer to each (see the kit README).
#nullable enable
using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using Keen.VRage.Library.Localization;
using Keen.VRage.Library.Utils;

namespace Fns.ModUi;

/// <summary>One toolbar button: its id in saves (never change it), its G-screen name and text, and its icon.</summary>
public sealed class FnsToolbarButton
{
    /// <summary>A button; <paramref name="icon"/> is the AssetID of its picture in the mod.</summary>
    public FnsToolbarButton(string id, string title, string does, string icon)
    {
        Id = id;
        Title = title;
        Does = does;
        Icon = Guid.Parse(icon);
    }

    /// <summary>Saved with the world in every toolbar that holds it: never rename.</summary>
    public string Id { get; }

    /// <summary>Its name in the G-screen and the tooltip when the app gives no item.</summary>
    public string Title { get; }

    /// <summary>What it does: the G-screen's description.</summary>
    public string Does { get; }

    /// <summary>The AssetID of its picture.</summary>
    public Guid Icon { get; }

    /// <summary>Anything of the app's (for PiP: the radial items it stands for).</summary>
    public object? Tag { get; init; }
}

/// <summary>A mod's toolbar buttons (main thread). Call <see cref="Step"/> every frame.</summary>
public sealed class FnsToolbar
{
    private const string Client = "Game2.Client", Sim = "Game2.Simulation";
    private const string Toolbars = "Keen.Game2.Simulation.GameSystems.Toolbars.", Screen = "Keen.Game2.Client.UI.TerminalScreen.GScreen.";

    private static readonly Dictionary<Guid, object> Pictures = new Dictionary<Guid, object>();
    private static Type? _entryType;
    private static object? _unlit;

    private readonly string _key;
    private readonly List<FnsToolbarButton> _buttons;
    private readonly Func<FnsToolbarButton, FnsRadialItem?> _item;
    private readonly Action<string> _refused;
    private object? _lit;
    private object? _bar;
    private Delegate? _onKey;
    private object? _page;
    private object? _category;
    private DateTime _next, _nextMenu;
    private int _tell;                          // looks for which both bars are told to show their icons anew

    /// <summary>
    /// The buttons of one mod. <paramref name="key"/> is saved in every tile ("FNS.PiP"): never change it.
    /// <paramref name="item"/> gives the button's item now (label, Disabled reason, IsOn, Run), or null for "not now";
    /// <paramref name="refused"/> tells the player why a press did nothing.
    /// </summary>
    public FnsToolbar(string key, List<FnsToolbarButton> buttons, Func<FnsToolbarButton, FnsRadialItem?> item, Action<string> refused)
    {
        _key = key;
        _buttons = buttons;
        _item = item;
        _refused = refused;
    }

    /// <summary>Before a tile's name: "PiP" gives "PiP: Weld this".</summary>
    public string Prefix { get; init; } = "FNS";

    /// <summary>The G-screen category: the mod's own build-menu category if there is one, else one made with this name.</summary>
    public string Category { get; init; } = "FNS";

    /// <summary>The page's name in the category.</summary>
    public string Page { get; init; } = "Orders";

    /// <summary>The page's hint.</summary>
    public string PageHint { get; init; } = "Drag a button to your toolbar. Using it won't put away your tool.";

    /// <summary>AssetID of the overlay a button wears while its item is on (PiP: a green bar along the top), or null.</summary>
    public string? OnOverlay { get; init; }

    /// <summary>Why the buttons do not work (the game lacks something they need), or null. Until <see cref="Forget"/>
    /// (a new world), <see cref="Step"/> then does nothing. An app callback that throws does not set it: that is logged.</summary>
    public string? Fault { get; private set; }

    /// <summary>The id of the last button pressed (for tests).</summary>
    public string? Pressed { get; private set; }

    /// <summary>The buttons, in the G-screen's order.</summary>
    public IReadOnlyList<FnsToolbarButton> Buttons => _buttons;

    /// <summary>One frame.</summary>
    public void Step(FnsUi ui)
    {
        if (Fault != null)
            return;

        try
        {
            Listen(ui.Character());
        }
        catch (Exception error) when (!(error is MissingMemberException || error is TypeLoadException))
        {
            Deaf();                                                        // a removed character: try again next frame
            ui.LogOnce("toolbar-listen:" + error.GetType().Name, "toolbar: character not read: " + error.Message);
        }

        try
        {
            DateTime now = DateTime.UtcNow;
            if (now < _next)
                return;

            _next = now.AddSeconds(0.15);
            _tell = Math.Max(0, _tell - 1);
            object? game = ui.InGameUi();
            Dress(FnsReflect.TryGet(game, "_toolbarVm"));
            object? menu = FnsReflect.TryGet(game, "_cachedGScreenVm");
            if (menu == null)
                return;

            Dress(FnsReflect.TryGet(menu, "Toolbar"));
            if (now < _nextMenu)
                return;

            _nextMenu = now.AddSeconds(1);
            Offer(menu);
        }
        catch (Exception error)
        {
            Exception inner = error.InnerException ?? error;
            if (inner is MissingMemberException || inner is TypeLoadException || inner is MissingMethodException)
            {
                Fault = inner.Message;
                ui.Log("toolbar buttons off until the next world: " + Fault);
            }
            else
            {
                ui.LogOnce("toolbar-step:" + inner.GetType().Name, "toolbar fault " + inner.GetType().Name + ": " + inner.Message);
            }
        }
    }

    /// <summary>Another world: its toolbar and G-screen are new ones.</summary>
    public void Forget()
    {
        Deaf();
        _page = null;
        _category = null;
        _nextMenu = default;
        Fault = null;
    }

    /// <summary>A new tile for this button (what dragging it out of the G-screen puts on the toolbar).</summary>
    public object Tile(FnsToolbarButton button)
    {
        object action = Activator.CreateInstance(FnsReflect.Type(Toolbars + "Actions.DetailModelButtonToolbarAction", Sim))!;
        FnsReflect.SetAny(action, "DetailModelType", _key);
        FnsReflect.SetAny(action, "MethodName", button.Id);

        // An action tile needs a target; a block that is not there is the plainest (a group gets a "+" in its corner).
        object target = Activator.CreateInstance(FnsReflect.Type(Toolbars + "Targets.ToolbarActionBlock", Sim))!;
        FnsReflect.SetAny(target, "Label", new LocalizableText(Prefix + ": " + button.Title));
        return Activator.CreateInstance(FnsReflect.Type(Toolbars + "Actions.ToolbarActionTile", Sim), target, action)!;
    }

    /// <summary>A mod picture as the game's handle of a UI picture.</summary>
    public static object Picture(Guid id)
    {
        if (Pictures.TryGetValue(id, out object? known))
            return known;

        Type picture = typeof(ResourceHandle<>).MakeGenericType(FnsReflect.Type("Keen.VRage.Core.Render.GUIAsset", "VRage.Core"));
        object handle = new ResourceHandle(id);
        foreach (MethodInfo m in picture.GetMethods(BindingFlags.Public | BindingFlags.Static))
            if ((m.Name == "op_Explicit" || m.Name == "op_Implicit") && m.ReturnType == picture
                && m.GetParameters()[0].ParameterType.Name.StartsWith("ResourceHandle", StringComparison.Ordinal))
                return Pictures[id] = m.Invoke(null, new[] { handle })!;

        throw new MissingMemberException("ResourceHandle<GUIAsset>", "from ResourceHandle");
    }

    // ---- Keys ----

    // The character's toolbar says when a key fires a tile.
    private void Listen(object? character)
    {
        object? bar = character == null ? null : Component(character, "PlayerToolbarComponent");
        if (ReferenceEquals(bar, _bar))
            return;

        Deaf();
        if (bar == null)
            return;

        EventInfo key = bar.GetType().GetEvent("OnLightSelectionChanged") ?? throw new MissingMemberException("PlayerToolbarComponent", "OnLightSelectionChanged");
        _onKey = Delegate.CreateDelegate(key.EventHandlerType!, this, typeof(FnsToolbar).GetMethod(nameof(Key), FnsReflect.Any)!);
        key.AddEventHandler(bar, _onKey);
        _bar = bar;
    }

    private void Deaf()
    {
        if (_bar != null && _onKey != null)
            _bar.GetType().GetEvent("OnLightSelectionChanged")?.RemoveEventHandler(_bar, _onKey);

        _bar = null;
        _onKey = null;
    }

    private void Key(object tile)
    {
        try
        {
            // With a game window open a double click in the G-screen "selects" the tile it just added: that is no order.
            object? game = FnsUi.Session.InGameUi();
            if (Button(tile) is not { } button || FnsReflect.TryGet(FnsReflect.TryGet(game, "_toolbarVm"), "Visible") is false
                || FnsReflect.TryGet(game, "_terminalScreen") != null)
                return;

            Pressed = button.Id;
            if (_item(button) is not { } item)
                _refused("Not now.");
            else if (item.Disabled?.Invoke() is { } why)
                _refused(item.Label + ": " + why + ".");
            else
                item.Run?.Invoke();
        }
        catch (Exception ex)
        {
            FnsUi.Session.LogOnce("toolbar-key:" + ex.GetType().Name, "toolbar key fault " + ex.GetType().Name + ": " + ex.Message);
        }
    }

    /// <summary>Which of these buttons this tile is, or null.</summary>
    private FnsToolbarButton? Button(object? tile)
    {
        if (tile == null || tile.GetType().Name != "ToolbarActionTile" || FnsReflect.TryGet(tile, "Action") is not { } action
            || FnsReflect.TryGet(action, "DetailModelType") as string != _key || FnsReflect.TryGet(action, "MethodName") is not string id)
            return null;

        foreach (FnsToolbarButton button in _buttons)
            if (button.Id == id)
                return button;

        return null;
    }

    // ---- Look ----

    // What the buttons on this bar look like now. The game sets its own look whenever it builds the bar, so it is set again and again.
    private void Dress(object? bar)
    {
        if (FnsReflect.TryGet(bar, "ToolbarTileViewModels") is not IEnumerable tiles)
            return;

        var mine = new List<(object View, FnsToolbarButton Button)>();
        foreach (object? view in tiles)
            if (view != null && Button(FnsReflect.TryGet(view, "Tile")) is { } button)
                mine.Add((view, button));

        foreach ((object view, FnsToolbarButton button) in mine)
        {
            FnsRadialItem? item;
            string? why;
            bool on;
            try
            {
                item = _item(button);
                why = item == null ? "not now" : item.Disabled?.Invoke();
                on = item?.IsOn?.Invoke() == true;
            }
            catch (Exception error)
            {
                // The app's state is not readable right now (a removed entity, a world going away): show it as not usable.
                FnsUi.Session.LogOnce("toolbar-item:" + button.Id + error.GetType().Name, "toolbar: " + button.Id + " state fault " + error.GetType().Name + ": " + error.Message);
                item = null;
                why = "not now";
                on = false;
            }

            string name = Prefix + ": " + (item?.Label ?? button.Title);
            Put(view, "Enabled", why == null);
            Put(view, "Name", name);
            Put(view, "ToolTip", name + (why == null ? string.Empty : " (" + why + ")"));
            object icon = Picture(button.Icon), over = on && Lit() is { } lit ? lit : Unlit(view);
            if (!Equals(FnsReflect.TryGet(view, "Icon"), icon) || !Equals(FnsReflect.TryGet(view, "Overlays"), over))
            {
                FnsReflect.SetAny(view, "Icon", icon);
                FnsReflect.SetAny(view, "Overlays", over);
                FnsReflect.Call(view, "OnIconChanged");
                _tell = 7;
            }

            // The icon is the tile's, shared by the HUD's bar and the G-screen's: a change one of them made is not told to the other.
            if (_tell > 0)
                Tell(view, "Icon");
        }
    }

    private static void Tell(object view, string property)
    {
        foreach (MethodInfo m in view.GetType().GetMethods(FnsReflect.Any))
            if (m.Name == "OnPropertyChanged" && m.GetParameters() is { Length: 1 } ps && ps[0].ParameterType == typeof(string))
            {
                m.Invoke(view, new object[] { property });
                return;
            }
    }

    private static void Put(object view, string name, object? value)
    {
        if (!Equals(FnsReflect.TryGet(view, name), value))
            FnsReflect.SetAny(view, name, value);
    }

    // Over a button that is on: the overlay picture (the same array each time, so that it is told from the game's).
    private object? Lit()
    {
        if (_lit != null || OnOverlay == null)
            return _lit;

        object bar = Picture(Guid.Parse(OnOverlay));
        Array one = Array.CreateInstance(bar.GetType(), 1);
        one.SetValue(bar, 0);
        return _lit = Immutable(bar.GetType(), one);
    }

    private static object Unlit(object view) =>
        _unlit ??= view.GetType().GetProperty("Overlays")!.PropertyType.GetField("Empty")!.GetValue(null)!;

    // ---- G-screen ----

    // The page among the G-screen's categories; the game makes its categories anew now and then.
    private void Offer(object menu)
    {
        if (FnsReflect.TryGet(menu, "CategoriesPanel") is not { } panel || FnsReflect.TryGet(panel, "Categories") is not IEnumerable categories)
            return;

        _page ??= MakePage();
        foreach (object? category in categories)
        {
            if (category == null || FnsReflect.TryGet(category, "Name")?.ToString() != Category
                || FnsReflect.TryGet(category, "Subcategories") is not IEnumerable pages)
                continue;

            var all = new List<object>();
            foreach (object? page in pages)
                if (page != null)
                    all.Add(page);

            if (all.Contains(_page))
                return;

            all.Add(_page);
            Array now = Array.CreateInstance(_page.GetType(), all.Count);
            for (int i = 0; i < all.Count; i++)
                now.SetValue(all[i], i);

            Fill(category, "Subcategories", Immutable(_page.GetType(), now));
            return;
        }

        // No such category: one of the mod's own, last in the list.
        if (categories is IList list)
        {
            _category ??= MakeCategory(_page);
            if (!list.Contains(_category))
                list.Add(_category);
        }
    }

    private object MakePage()
    {
        Type entry = FnsReflect.Type(Screen + "TileModel", Client);
        Array tiles = Array.CreateInstance(entry, _buttons.Count);
        object kind = Enum.ToObject(FnsReflect.Type("Keen.Game2.Simulation.StreamedUI.Categories.TileContentType", Sim), 0);
        for (int i = 0; i < _buttons.Count; i++)
        {
            FnsToolbarButton button = _buttons[i];
            object one = Activator.CreateInstance(EntryType(entry))!;
            FnsReflect.SetAny(one, "Name", new LocalizableText(Prefix + ": " + button.Title));
            FnsReflect.SetAny(one, "Description", new LocalizableText(button.Does));
            FnsReflect.SetAny(one, "SearchNames", Prefix + " " + button.Title);
            FnsReflect.SetAny(one, "Icon", Picture(button.Icon));
            FnsReflect.SetAny(one, "ContentType", kind);
            one.GetType().GetField("Make")!.SetValue(one, (Func<object>)(() => Tile(button)));
            tiles.SetValue(one, i);
        }

        return Activator.CreateInstance(FnsReflect.Type(Screen + "CentralPanel.SubcategoryModel", Client), LocKey.FromString(Page),
            LocKey.FromString(PageHint), Immutable(entry, tiles))!;
    }

    private object MakeCategory(object page)
    {
        Type kind = FnsReflect.Type(Screen + "LeftPanel.CategoryModel", Client);
        object category = Activator.CreateInstance(kind, LocKey.FromString(Category), LocKey.FromString(PageHint), Array.CreateInstance(kind, 0))!;
        Array pages = Array.CreateInstance(page.GetType(), 1);
        pages.SetValue(page, 0);
        Fill(category, "Subcategories", Immutable(page.GetType(), pages));
        Fill(category, "CreativeOnly", false);
        return category;
    }

    // ---- Helpers ----

    private static object? Component(object entity, string typeName)
    {
        if (FnsReflect.TryGet(entity, "Components") is not IEnumerable components)
            return null;

        foreach (object? c in components)
            for (Type? t = c?.GetType(); t != null; t = t.BaseType)
                if (t.Name == typeName)
                    return c;

        return null;
    }

    private static object Immutable(Type of, Array items)
    {
        foreach (MethodInfo m in FnsReflect.Type("System.Collections.Immutable.ImmutableArray", "System.Collections.Immutable").GetMethods(BindingFlags.Public | BindingFlags.Static))
            if (m.Name == "Create" && m.IsGenericMethodDefinition && m.GetParameters() is { Length: 1 } ps && ps[0].ParameterType.IsArray)
                return m.MakeGenericMethod(of).Invoke(null, new object[] { items })!;

        throw new MissingMemberException("ImmutableArray", "Create<T>(T[])");
    }

    // A property with a getter only: the field behind it.
    private static void Fill(object target, string property, object value) =>
        (target.GetType().GetField("<" + property + ">k__BackingField", FnsReflect.Any) ?? throw new MissingMemberException(target.GetType().Name, property)).SetValue(target, value);

    // TileModel is abstract: a subclass made once per mod, whose "make a toolbar tile" calls the function in its field.
    private static Type EntryType(Type entry)
    {
        if (_entryType != null)
            return _entryType;

        string name = (typeof(FnsToolbar).Assembly.GetName().Name + ".FnsToolbarDynamic").Replace(' ', '_');
        TypeBuilder type = AssemblyBuilder.DefineDynamicAssembly(new AssemblyName(name), AssemblyBuilderAccess.Run)
            .DefineDynamicModule("FnsToolbarDynamic").DefineType("FnsTileModel", TypeAttributes.Public | TypeAttributes.Class, entry);
        type.DefineDefaultConstructor(MethodAttributes.Public);
        FieldBuilder make = type.DefineField("Make", typeof(Func<object>), FieldAttributes.Public);
        MethodInfo create = entry.GetMethod("TryCreateToolbarTile") ?? throw new MissingMemberException("TileModel", "TryCreateToolbarTile");
        MethodBuilder body = type.DefineMethod(create.Name, MethodAttributes.Public | MethodAttributes.Virtual | MethodAttributes.HideBySig, create.ReturnType, Type.EmptyTypes);
        ILGenerator il = body.GetILGenerator();
        il.Emit(OpCodes.Ldarg_0);
        il.Emit(OpCodes.Ldfld, make);
        il.Emit(OpCodes.Callvirt, typeof(Func<object>).GetMethod("Invoke")!);
        il.Emit(OpCodes.Castclass, create.ReturnType);
        il.Emit(OpCodes.Ret);
        type.DefineMethodOverride(body, create);
        return _entryType = type.CreateType()!;
    }
}
