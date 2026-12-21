// FNS mod UI kit: screens. The game's ScreenView and InputExclusiveScreenViewModel (VRage.UI) are abstract with no
// abstract members; empty subclasses are emitted at run time (once per mod) and opened with
// SharedUIComponent.CreateScreen<T>(viewModel, showCursor, layer). FnsScreen fills the view with the standard FNS layout
// (docs/UI_STANDARDS.md section 3) in the FNS screen look (FnsPaint.Frame): backdrop, frame with the title in its tab, body,
// feedback line, Close.
#nullable enable
using System;
using System.Reflection;
using System.Reflection.Emit;

namespace Fns.ModUi;

/// <summary>Opens game screens whose content the kit builds.</summary>
public sealed class FnsScreenHost
{
    /// <summary>This mod's screen host.</summary>
    public static readonly FnsScreenHost Session = new FnsScreenHost();

    private Type? _viewType;
    private Type? _modelType;

    private FnsScreenHost()
    {
    }

    /// <summary>
    /// Opens an empty game screen (input exclusive) and returns its view and handle. <paramref name="top"/> opens it on
    /// the game's Top layer, above the stock quick menus (they open there too); default Normal. <paramref name="cursor"/>
    /// false shows no mouse cursor: a view the mouse steers (a camera), which still holds the keyboard and mouse.
    /// </summary>
    public (object View, IDisposable Handle)? Open(FnsUi ui, bool top = false, bool cursor = true)
    {
        object? shared = ui.SharedUi();
        if (shared == null)
        {
            ui.LogOnce("screen-ui", "screen: SharedUIComponent not reachable");
            return null;
        }

        EnsureTypes();
        object model = Activator.CreateInstance(_modelType!)!;
        MethodInfo? generic = null;
        foreach (MethodInfo m in shared.GetType().GetMethods())
            if (m.Name == "CreateScreen" && m.IsGenericMethodDefinition)
                generic = m;

        if (generic == null)
            throw new MissingMemberException("SharedUIComponent", "CreateScreen<T>");

        MethodInfo create = generic.MakeGenericMethod(_viewType!);
        object? handle = top
            ? FnsReflect.Invoke(create, shared, model, cursor, Layer("Top"))
            : FnsReflect.Invoke(create, shared, model, cursor);
        object? view = FindView(handle) ?? FnsReflect.Call(shared, "TryGetTopScreen");
        if (handle is not IDisposable disposable || view == null || view.GetType() != _viewType)
        {
            ui.LogOnce("screen-view", "screen: opened, but its view was not found");
            (handle as IDisposable)?.Dispose();
            return null;
        }

        return (view, disposable);
    }

    private static object Layer(string name) =>
        System.Enum.Parse(FnsReflect.Type("Keen.VRage.UI.Screens.ScreenLayer", "VRage.UI"), name);

    private void EnsureTypes()
    {
        if (_viewType != null)
            return;

        string name = typeof(FnsScreenHost).Assembly.GetName().Name + ".FnsModUiDynamic";
        ModuleBuilder module = AssemblyBuilder.DefineDynamicAssembly(new AssemblyName(name.Replace(' ', '_')), AssemblyBuilderAccess.Run)
            .DefineDynamicModule("FnsModUiDynamic");

        TypeBuilder view = module.DefineType("FnsScreenView", TypeAttributes.Public | TypeAttributes.Class,
            FnsReflect.Type("Keen.VRage.UI.Screens.ScreenView", "VRage.UI"));
        view.DefineDefaultConstructor(MethodAttributes.Public);

        Type modelBase = FnsReflect.Type("Keen.VRage.UI.Screens.InputExclusiveScreenViewModel", "VRage.UI");
        ConstructorInfo? baseCtor = null;
        foreach (ConstructorInfo c in modelBase.GetConstructors(FnsReflect.Any))
            if (baseCtor == null || c.GetParameters().Length < baseCtor.GetParameters().Length)
                baseCtor = c;

        if (baseCtor == null)
            throw new MissingMemberException(modelBase.Name, ".ctor");
        TypeBuilder model = module.DefineType("FnsScreenViewModel", TypeAttributes.Public | TypeAttributes.Class, modelBase);
        ILGenerator il = model.DefineConstructor(MethodAttributes.Public, CallingConventions.Standard, Type.EmptyTypes).GetILGenerator();
        il.Emit(OpCodes.Ldarg_0);
        foreach (ParameterInfo _ in baseCtor.GetParameters())
            il.Emit(OpCodes.Ldnull); // IViewModelFactory? factory = null

        il.Emit(OpCodes.Call, baseCtor);
        il.Emit(OpCodes.Ret);

        _viewType = view.CreateType();
        _modelType = model.CreateType();
    }

    private static object? FindView(object? handle)
    {
        if (handle == null)
            return null;

        Type viewType = FnsReflect.Type("Keen.VRage.UI.Screens.ScreenView", "VRage.UI");
        foreach (PropertyInfo p in handle.GetType().GetProperties(FnsReflect.Any))
            if (viewType.IsAssignableFrom(p.PropertyType) && p.GetIndexParameters().Length == 0 && p.GetValue(handle) is { } v)
                return v;

        foreach (FieldInfo f in handle.GetType().GetFields(FnsReflect.Any))
            if (viewType.IsAssignableFrom(f.FieldType) && f.GetValue(handle) is { } v)
                return v;

        return null;
    }
}

/// <summary>A standard FNS screen: the frame with its title, body, feedback line and Close; Esc closes it.</summary>
public sealed class FnsScreen : IFnsClosable
{
    private const double FrameBar = 44, FrameLogo = FrameBar * 2.15, FrameFoot = 18;

    private readonly FnsUi _ui;
    private readonly object _body;
    private readonly object _feedback;
    private readonly object _view;
    private IDisposable? _handle;

    private FnsScreen(FnsUi ui, object view, object body, object feedback)
    {
        _ui = ui;
        _view = view;
        _body = body;
        _feedback = feedback;
    }

    /// <summary>True until closed.</summary>
    public bool IsOpen => _handle != null;

    /// <summary>The body stack: add controls with FnsAvalonia.Add.</summary>
    public object Body => _body;

    /// <summary>
    /// Opens a screen titled "<c>tool</c> - <paramref name="screen"/>" (or just the tool name). <paramref name="top"/>
    /// puts it on the Top layer, for a screen opened from a stock quick menu that stays open behind it.
    /// </summary>
    public static FnsScreen? Open(FnsUi ui, string? screen, Action<FnsScreen> build, bool top = false)
    {
        (object View, IDisposable Handle)? opened = FnsScreenHost.Session.Open(ui, top);
        if (opened == null)
            return null;

        string title = (ui.App?.Name ?? "FNS") + (string.IsNullOrEmpty(screen) ? string.Empty : " - " + screen);
        object body = FnsAvalonia.Stack();
        object feedback = FnsAvalonia.Hint(string.Empty);
        var result = new FnsScreen(ui, opened.Value.View, body, feedback) { _handle = opened.Value.Handle };

        object close = FnsAvalonia.Button("Close", result.Close, 120);
        object buttons = FnsAvalonia.Row(close);
        FnsAvalonia.Align(buttons, "Right");

        // The FNS screen look (kit 0.5.0): the frame (title tab, orange rule, Circle F, grid, footer) is drawn behind the
        // controls at the panel's size, again whenever that changes; the controls sit inside it.
        object stack = FnsAvalonia.Stack(body, feedback, buttons);
        FnsReflect.Set(stack, "MinWidth", 440.0);
        FnsReflect.Set(stack, "Margin", FnsAvalonia.Thickness(FnsTokens.Padding, FrameBar + 22, FrameLogo - 14, FrameFoot + 18));

        // No size of its own: a canvas without Width and Height measures as nothing, so the frame never holds the panel at an
        // old, larger size; what it draws shows beyond its bounds.
        var frame = new FnsPaint(1, 1);
        FnsReflect.Set(frame.Canvas, "Width", double.NaN);
        FnsReflect.Set(frame.Canvas, "Height", double.NaN);
        FnsAvalonia.Align(frame.Canvas, "Left", "Top");
        object panel = FnsAvalonia.Control("Controls.Grid");
        FnsAvalonia.Align(panel, "Center", "Center");
        FnsAvalonia.Add(panel, frame.Canvas);
        FnsAvalonia.Add(panel, stack);
        double drawnW = 0, drawnH = 0;
        FnsReflect.On(panel, "SizeChanged", (_, _) =>
        {
            object? bounds = FnsReflect.TryGet(panel, "Bounds");
            double w = bounds == null ? 0 : (double)FnsReflect.Get(bounds, "Width")!, h = bounds == null ? 0 : (double)FnsReflect.Get(bounds, "Height")!;
            if (w < 2 || h < 2 || (Math.Abs(w - drawnW) < 0.5 && Math.Abs(h - drawnH) < 0.5))
                return;

            drawnW = w;
            drawnH = h;
            frame.Clear();
            frame.Frame(0, 0, w, h, title.ToUpperInvariant(), bar: FrameBar);
        });

        object backdrop = FnsAvalonia.Control("Controls.Grid");
        FnsReflect.Set(backdrop, "Background", FnsAvalonia.Brush(FnsTokens.Backdrop));
        FnsAvalonia.Add(backdrop, panel);
        FnsReflect.Set(opened.Value.View, "Content", backdrop);

        ui.Opened(result);
        build(result);
        return result;
    }

    /// <summary>Sets the feedback line ("Working…", then the result).</summary>
    public void Feedback(string text, string color = FnsTokens.TextSecondary)
    {
        FnsReflect.Set(_feedback, "Text", text);
        FnsReflect.Set(_feedback, "Foreground", FnsAvalonia.Brush(color));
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
}
