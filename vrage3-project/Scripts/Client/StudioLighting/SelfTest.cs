// FNS Studio Lighting (vanilla mod): in-game self-test for automated checks (settings.json "SelfTest": true; off by
// default and never shipped on). After a world loads it exercises every feature once, logs one
// "SELFTEST PASS|FAIL|SKIP <step>: <detail>" line per step and "SELFTEST DONE pass=N fail=N skip=N", then puts the
// player's settings back exactly as they were. Runs only from the frame tick (UI thread), one step at a time.
#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using Fns.ModUi;

namespace Farvane.StudioLighting.Mod;

/// <summary>A frame-driven list of steps, each with a timeout.</summary>
internal sealed class SelfTest
{
    private readonly StudioApp _app;
    private readonly List<Step> _steps = new List<Step>();
    private LightingSettings? _saved;
    private int _index = -1;
    private DateTime _stepStarted;
    private DateTime _startAt;
    private int _pass, _fail, _skip;
    private bool _done;

    public SelfTest(StudioApp app)
    {
        _app = app;
        _startAt = DateTime.MaxValue;
        Build();
    }

    public void Tick(FnsUi ui)
    {
        if (_done)
            return;

        if (ui.GameSession == null)
            return;

        if (_startAt == DateTime.MaxValue)
        {
            _startAt = DateTime.UtcNow + TimeSpan.FromSeconds(8);
            Log("SELFTEST START mod v" + StudioApp.Version + " (" + _steps.Count + " steps)");
            return;
        }

        if (DateTime.UtcNow < _startAt)
            return;

        if (_index < 0)
        {
            _saved = _app.Settings.Clone();
            Next();
        }

        if (_index >= _steps.Count)
        {
            Finish();
            return;
        }

        Step step = _steps[_index];
        try
        {
            if (!step.Started)
            {
                step.Started = true;
                step.Begin?.Invoke();
                _stepStarted = DateTime.UtcNow;
                return;
            }

            if (DateTime.UtcNow - _stepStarted < step.MinWait)
                return;

            string? result = step.Check();
            if (result == null)
            {
                if (DateTime.UtcNow - _stepStarted > step.Timeout)
                    Record(step, "FAIL", "timed out after " + step.Timeout.TotalSeconds + " s" + (step.Waiting != null ? " (" + step.Waiting() + ")" : string.Empty));
                else
                    return;
            }
            else if (result.StartsWith("SKIP ", StringComparison.Ordinal))
            {
                Record(step, "SKIP", result.Substring(5));
            }
            else if (result.StartsWith("FAIL ", StringComparison.Ordinal))
            {
                Record(step, "FAIL", result.Substring(5));
            }
            else
            {
                Record(step, "PASS", result);
            }
        }
        catch (Exception error)
        {
            Record(step, "FAIL", error.GetType().Name + ": " + error.Message);
        }

        Next();
    }

    private void Build()
    {
        Add("enable", () =>
        {
            _app.LoadPreset(BuiltInPresets.Studio);
            _app.Apply(true);
        }, () => _app.Controller!.Applied && Near(_app.Controller.ActiveValue("Light", "DirLightIntensity"), 10f)
            ? "applied; Light.DirLightIntensity=10; " + _app.Status
            : null, TimeSpan.FromSeconds(10), () => _app.Status);

        Add("preset-shadow-check", () => _app.ApplyPreset("Shadow check"), () =>
        {
            object? key = _app.Controller!.ActiveValue("Light", "DirLightIntensity");
            object? shadows = _app.Controller.ActiveValue("Shadow", "EnableDirectionalLightShadows");
            if (!Near(key, 40f) || shadows is not true)
                return null;

            return _app.Controller.KeyDirectionHeld ? "key=40, shadows on, key direction held" : null;
        }, TimeSpan.FromSeconds(5), () => "key=" + _app.Controller!.ActiveValue("Light", "DirLightIntensity") + " heldSun=" + _app.Controller.KeyDirectionHeld);

        Add("live-edit", () =>
        {
            LightingValues v = _app.Current;
            v.KeyIntensity = 77f;
            v.Exposure = 1f;
            v.BlackBackdrop = true;
            _app.Preview(v);
        }, () => Near(_app.Controller!.ActiveValue("Light", "DirLightIntensity"), 77f) && _app.Controller.ActiveValue("Environment", "HideSkybox") is true
            ? "key=77, backdrop black (" + _app.Controller.Unavailable.Count + " settings unavailable)"
            : null, TimeSpan.FromSeconds(5));

        Add("fill-rim-lights", () =>
        {
            LightingValues v = _app.Current;
            v.FillLight = 3f;
            v.RimLight = 3f;
            _app.Preview(v);
        }, () => _app.LightsProblem != null ? "FAIL " + _app.LightsProblem : _app.LightsActive ? "point lights created" : null, TimeSpan.FromSeconds(5));

        Add("compare", null, () =>
        {
            _app.SetCompare(BuiltInPresets.Studio, "Catalogue");
            string first = _app.ToggleCompare();
            string second = _app.ToggleCompare();
            return first != second ? "A/B toggled: " + first + " -> " + second : "FAIL toggle did not change preset (" + first + ")";
        }, TimeSpan.FromSeconds(2));

        Add("bridge", null, () =>
        {
            Type? bridge = null;
            foreach (Assembly assembly in AppDomain.CurrentDomain.GetAssemblies())
                bridge ??= assembly.GetType("Farvane.StudioLighting.Mod.StudioLightingBridge", false);

            if (bridge == null)
                return "FAIL bridge type not found by name";

            object? names = bridge.GetProperty("PresetNames")?.GetValue(null);
            object? enabled = bridge.GetProperty("Enabled")?.GetValue(null);
            return names is string[] list && list.Length >= 3 && enabled is true ? "found by name; " + list.Length + " presets, enabled" : "FAIL bridge values wrong";
        }, TimeSpan.FromSeconds(2));

        Add("ui-open-close", () =>
        {
            _app.OpenRadial(FnsUi.Session);
        }, () =>
        {
            if (!FnsUi.Session.AnyOpen)
                return "FAIL radial did not open";

            CloseAll();
            return "radial opened and closed";
        }, TimeSpan.FromSeconds(3));

        Add("screens", () => OpenScreens(), () =>
        {
            bool open = FnsUi.Session.AnyOpen;
            CloseAll();
            return open ? "Adjust, Presets and Settings opened and closed" : "FAIL no screen open";
        }, TimeSpan.FromSeconds(3), minWait: TimeSpan.FromSeconds(1));

        Add("adjust-keeps-preset", () =>
        {
            _app.ApplyPreset("Catalogue");
            _app.Screens!.OpenAdjust();
        }, () =>
        {
            bool kept = _app.ActivePreset == "Catalogue" && _app.Current.SameAs(BuiltInPresets.Create("Catalogue")!);
            return kept ? "opening Adjust left Catalogue in use" : "FAIL in use: " + (_app.ActivePreset ?? "custom values");
        }, TimeSpan.FromSeconds(4), minWait: TimeSpan.FromSeconds(2));

        Add("adjust-disabled-controls", null, () =>
        {
            LightingScreens screens = _app.Screens!;
            bool before = On(screens, "Exposure (EV)") && On(screens, "Key azimuth (°)");
            FnsReflect.Set(screens.AdjustControl("EyeAdaptation")!, "IsChecked", (bool?)true);
            FnsReflect.Set(screens.AdjustControl("FixedKeyDirection")!, "IsChecked", (bool?)false);
            bool after = !On(screens, "Exposure (EV)") && !On(screens, "Key azimuth (°)") && !On(screens, "Key elevation (°)");
            return before && after ? "exposure and key angles follow their switches" : "FAIL before=" + before + " after=" + after;
        }, TimeSpan.FromSeconds(2));

        Add("adjust-saves-on-close", () =>
        {
            FnsReflect.Set(_app.Screens!.AdjustControl("Key light")!, "Value", 63.0);
            CloseAll();
        }, () =>
        {
            LightingValues saved = LightingSettings.Load(_app.SettingsFile, null).Current;
            if (!Near(saved.KeyIntensity, 63f))
                return null;

            return Near(saved.Ambient, 0xD8 / 255f) && saved.EyeAdaptation && !saved.FixedKeyDirection
                ? "key=63 and both switches on disk; untouched ambient exact"
                : "FAIL ambient=" + saved.Ambient + " eye=" + saved.EyeAdaptation;
        }, TimeSpan.FromSeconds(4));

        Add("compare-screen", () => _app.Screens!.OpenCompare(), () =>
        {
            bool open = FnsUi.Session.AnyOpen;
            object list = LightingScreens.List(_app.Settings.PresetNames(), "Catalogue");
            CloseAll();
            return open && LightingScreens.Selected(list) == "Catalogue" ? "opened; preset list selects" : "FAIL open=" + open + " selected=" + LightingScreens.Selected(list);
        }, TimeSpan.FromSeconds(3), minWait: TimeSpan.FromSeconds(1));

        Add("invalid-settings", null, () =>
        {
            string folder = Path.Combine(Path.GetTempPath(), "fns-studio-selftest-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(folder);
            try
            {
                string file = Path.Combine(folder, "settings.json");
                File.WriteAllText(file, "{ broken");
                var warnings = new List<string>();
                LightingSettings fresh = LightingSettings.LoadOrReset(file, warnings, out bool readOnly);
                fresh.Save(file);
                bool kept = File.ReadAllText(Path.Combine(folder, "settings.invalid.json")) == "{ broken";
                LightingSettings.Load(file, null);
                return kept && !readOnly && warnings.Count == 1 ? "kept as settings.invalid.json; new file saved" : "FAIL kept=" + kept + " readOnly=" + readOnly;
            }
            finally
            {
                Directory.Delete(folder, true);
            }
        }, TimeSpan.FromSeconds(2));

        Add("presets-show-in-use", () =>
        {
            _app.ApplyPreset(BuiltInPresets.Studio);
            _app.Screens!.OpenPresets();
        }, () =>
        {
            bool before = Shows("In use: FNS Studio");
            Press("Load", 2);
            bool after = Shows("In use: Catalogue");
            CloseAll();
            return before && after ? "the line follows Load" : "FAIL before=" + before + " after=" + after;
        }, TimeSpan.FromSeconds(3), minWait: TimeSpan.FromSeconds(1));

        // An unsaved world (a new world before its first save) has no persistent id: per-world presets need a saved world.
        Add("world-info", null, () =>
        {
            if (StudioScene.World() is { } w)
                return "world " + w.Name + " id " + w.Id;

            return DateTime.UtcNow - _stepStarted > TimeSpan.FromSeconds(20) ? "SKIP unsaved world (no persistent id yet)" : null;
        }, TimeSpan.FromSeconds(60));

        Add("turntable", () =>
        {
            if (StudioScene.LookedAtGrid() != null)
                _app.StartTurntable(4);
        }, () =>
        {
            Turntable t = _app.TurntableTool!;
            if (t.LastFolder == null && !t.Running)
                return "SKIP no grid in view";

            if (t.Running)
                return null;

            int files = Directory.Exists(t.LastFolder) ? Directory.GetFiles(t.LastFolder!, "*.png").Length : 0;
            return files == 4 ? "4 frames in " + t.LastFolder : "FAIL " + files + " frames in " + t.LastFolder;
        }, TimeSpan.FromSeconds(40));

        Add("disable-restores", () => _app.Apply(false), () =>
            _app.Controller!.WorldFrameActive() && !_app.LightsActive && !_app.Controller.KeyDirectionHeld
                ? "world frame settings back, lights removed, sun released"
                : null, TimeSpan.FromSeconds(5));
    }

    private static object TopBody()
    {
        var open = (List<IFnsClosable>)typeof(FnsUi).GetField("_open", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(FnsUi.Session)!;
        return FnsReflect.Get(open[open.Count - 1], "Body")!;
    }

    /// <summary>Every control under <paramref name="root"/> (panels and scroll viewers).</summary>
    private static void Collect(object root, List<object> found)
    {
        found.Add(root);
        if (root.GetType().GetProperty("Children")?.GetValue(root) is System.Collections.IEnumerable children)
        {
            foreach (object? child in children)
                if (child != null)
                    Collect(child, found);
        }
        else if (root.GetType().Name == "ScrollViewer" && FnsReflect.Get(root, "Content") is { } content)
        {
            Collect(content, found);
        }
    }

    private static List<object> Controls()
    {
        var found = new List<object>();
        Collect(TopBody(), found);
        return found;
    }

    private static bool Shows(string text)
    {
        foreach (object control in Controls())
            if (control.GetType().Name == "TextBlock" && FnsAvalonia.TextOf(control) == text)
                return true;

        return false;
    }

    /// <summary>Clicks the button labelled <paramref name="label"/> (0 = the first one).</summary>
    private static void Press(string label, int index)
    {
        foreach (object control in Controls())
        {
            if (control.GetType().Name != "Button" || !Equals(FnsReflect.Get(control, "Content"), label) || index-- > 0)
                continue;

            object click = FnsReflect.Avalonia("Avalonia.Controls.Button").GetField("ClickEvent")!.GetValue(null)!;
            object args = Activator.CreateInstance(FnsReflect.Avalonia("Avalonia.Interactivity.RoutedEventArgs"), click)!;
            FnsReflect.Call(control, "RaiseEvent", args);
            return;
        }

        throw new InvalidOperationException("no button " + label);
    }

    private static bool On(LightingScreens screens, string key) =>
        FnsReflect.Get(screens.AdjustControl(key) ?? throw new InvalidOperationException("no control " + key), "IsEnabled") is true;

    private void OpenScreens()
    {
        LightingScreens screens = _app.Screens ?? throw new InvalidOperationException("screens not started");
        screens.OpenAdjust();
        screens.OpenPresets();
        screens.OpenSettings();
    }

    private static void CloseAll()
    {
        object? open = typeof(FnsUi).GetField("_open", BindingFlags.Instance | BindingFlags.NonPublic)?.GetValue(FnsUi.Session);
        if (open is List<IFnsClosable> list)
            foreach (IFnsClosable c in new List<IFnsClosable>(list))
                c.Close();
    }

    private void Add(string name, Action? begin, Func<string?> check, TimeSpan timeout, Func<string>? waiting = null, TimeSpan? minWait = null) =>
        _steps.Add(new Step(name, begin, check, timeout, waiting, minWait ?? TimeSpan.FromMilliseconds(300)));

    private void Next()
    {
        _index++;
        _stepStarted = DateTime.UtcNow;
    }

    private void Record(Step step, string outcome, string detail)
    {
        if (outcome == "PASS")
            _pass++;
        else if (outcome == "FAIL")
            _fail++;
        else
            _skip++;

        Log("SELFTEST " + outcome + " " + step.Name + ": " + detail);
    }

    private void Finish()
    {
        _done = true;
        try
        {
            if (_saved != null)
                _app.RestoreSettings(_saved);
        }
        catch (Exception error)
        {
            Log("SELFTEST settings restore failed: " + error.Message);
        }

        Log("SELFTEST DONE pass=" + _pass + " fail=" + _fail + " skip=" + _skip);
    }

    private static bool Near(object? value, float expected) => value is float f && Math.Abs(f - expected) < 0.01f;

    private static void Log(string line) => StudioLog.Info(line);

    private sealed class Step
    {
        public Step(string name, Action? begin, Func<string?> check, TimeSpan timeout, Func<string>? waiting, TimeSpan minWait)
        {
            Name = name;
            Begin = begin;
            Check = check;
            Timeout = timeout;
            Waiting = waiting;
            MinWait = minWait;
        }

        public string Name { get; }

        public Action? Begin { get; }

        public Func<string?> Check { get; }

        public TimeSpan Timeout { get; }

        public Func<string>? Waiting { get; }

        public TimeSpan MinWait { get; }

        public bool Started { get; set; }
    }
}
