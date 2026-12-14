// FNS Studio Lighting (vanilla mod): turntable capture. Port of the plugin's ClientPlugin/Turntable.cs, driven by the
// frame tick instead of a DispatcherTimer: orbits the render camera around the looked-at grid (about the world's up there,
// from the current distance and height, horizon level) and saves one screenshot per step without the HUD
// (MainRenderTarget.TakeScreenshotAsync, withoutUi). The character is hidden meanwhile; the camera is always given back.
#nullable enable
using System;
using System.Globalization;
using System.IO;
using System.Reflection;
using Keen.VRage.Core;
using Keen.VRage.Library.Filesystem;
using Keen.VRage.Library.Mathematics;

namespace Farvane.StudioLighting.Mod;

/// <summary>One capture at a time (UI thread).</summary>
internal sealed class Turntable
{
    private static readonly TimeSpan Settle = TimeSpan.FromMilliseconds(350);
    private static readonly TimeSpan FrameTimeout = TimeSpan.FromSeconds(15);

    private object? _camera;
    private GridView? _grid;
    private Vector3D _up;
    private Vector3 _cameraUp;
    private double _height, _radius;
    private Vector3D _axisX, _axisY;
    private int _frames, _frame;
    private string _folder = string.Empty;
    private object? _pending;
    private FileHandleWritable? _handle;
    private DateTime _due, _shotStarted;
    private Action<string>? _report;

    public bool Running { get; private set; }

    /// <summary>The folder of the last capture, or null.</summary>
    public string? LastFolder { get; private set; }

    /// <summary>Starts a capture of <paramref name="frames"/> frames; <paramref name="report"/> gets the result.</summary>
    public string Start(int frames, Action<string> report)
    {
        if (Running)
            throw new InvalidOperationException("A turntable capture is already running");

        if (frames < 4 || frames > 360)
            throw new InvalidOperationException("Choose 4 to 360 frames");

        object camera = StudioScene.Camera() ?? throw new InvalidOperationException("Load a world first");
        WorldTransform start = StudioScene.CameraTransform() ?? throw new InvalidOperationException("The camera is unavailable");
        GridView grid = StudioScene.LookedAtGrid() ?? throw new InvalidOperationException("Look at a grid first");
        string folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyPictures), "FNS Turntable",
            Safe(grid.Name) + " " + DateTime.Now.ToString("yyyy-MM-dd HHmmss", CultureInfo.InvariantCulture));

        Vector3D offset = start.Position - grid.Centre;
        Vector3 cameraUp = StudioScene.UpAt(grid);
        var up = new Vector3D(cameraUp);
        double height = Vector3D.Dot(offset, up);
        Vector3D flat = offset - up * height;
        double radius = flat.Length();
        if (radius < 0.5)
            throw new InvalidOperationException("Step back from the grid's centre line first");

        Directory.CreateDirectory(folder);
        _camera = camera;
        _grid = grid;
        _up = up;
        _cameraUp = cameraUp;
        _height = height;
        _radius = radius;
        _axisX = flat / radius;
        _axisY = Vector3D.Cross(up, _axisX);
        _frames = frames;
        _frame = 0;
        _folder = folder;
        _pending = null;
        _report = report;
        Running = true;
        StudioScene.HideCharacter(true);
        Aim(0);
        _due = DateTime.UtcNow + Settle;
        return "Turntable: capturing " + frames + " frames of " + grid.Name + " (keep the game window focused)…";
    }

    /// <summary>Advances the capture (every frame while running).</summary>
    public void Tick()
    {
        if (!Running || DateTime.UtcNow < _due)
            return;

        try
        {
            if (_pending == null)
            {
                // The camera has settled on this frame's pose: capture it.
                string name = "fns-turntable-" + Guid.NewGuid().ToString("N") + ".png";
                _handle = FileSystem.Temp.GetFileHandleWritable(name);
                object target = Rf.Call(ExtraLights.Contracts(), "GetMainTarget") ?? throw new InvalidOperationException("No main render target");
                MethodInfo shot = target.GetType().GetMethod("TakeScreenshotAsync") ?? throw new MissingMemberException("MainRenderTarget", "TakeScreenshotAsync");
                _pending = ExtraLights.InvokeNamed(shot, target, new object?[] { _handle.Value, null, null, true, true }, string.Empty, null);
                _shotStarted = DateTime.UtcNow;
                _due = DateTime.UtcNow + TimeSpan.FromMilliseconds(50);
                return;
            }

            if (_pending.GetType().GetProperty("IsCompleted")?.GetValue(_pending) is not true)
            {
                if (DateTime.UtcNow - _shotStarted > FrameTimeout)
                    Finish("Turntable stopped: frame " + (_frame + 1) + " was not captured in time. " + _frame + " frames in " + _folder);

                return;
            }

            _pending = null;
            string frameFile = Path.Combine(_folder, "frame_" + _frame.ToString("000", CultureInfo.InvariantCulture) + ".png");
            // GetAbsolutePath throws until the file exists, so resolve it only now.
            string? temp = _handle is { } h && h.Exists() ? h.GetAbsolutePath() : null;
            if (temp != null && File.Exists(temp))
                File.Move(temp, frameFile, true);
            else
                StudioLog.Info("Turntable: frame " + _frame + " produced no file");

            _frame++;
            if (_frame >= _frames)
            {
                Finish("Turntable: " + _frames + " frames of " + _grid!.Name + " saved in " + _folder);
                return;
            }

            Aim(_frame);
            _due = DateTime.UtcNow + Settle;
        }
        catch (Exception error)
        {
            StudioLog.Info("Turntable failed: " + error);
            Finish("Turntable failed (" + error.GetType().Name + ") after " + _frame + " frames; see the SE2 log");
        }
    }

    /// <summary>Stops a running capture (world left, mod standing down).</summary>
    public void Abort(string why)
    {
        if (Running)
            Finish("Turntable stopped: " + why + ". " + _frame + " frames in " + _folder);
    }

    private void Aim(int i)
    {
        double angle = 2 * Math.PI * i / _frames;
        Vector3D at = _grid!.Centre + _up * _height + (_axisX * Math.Cos(angle) + _axisY * Math.Sin(angle)) * _radius;
        Rf.Call(_camera!, "SetNextTransitionNonSmooth");
        Rf.Call(_camera!, "SetTransformOverride", (WorldTransform?)new WorldTransform(at, StudioScene.LookAt(at, _grid.Centre, _cameraUp)));
    }

    private void Finish(string message)
    {
        Running = false;
        LastFolder = _folder;
        try
        {
            if (_camera != null)
            {
                Rf.Call(_camera, "SetNextTransitionNonSmooth");
                Rf.Call(_camera, "SetTransformOverride", new object?[] { null });
            }
        }
        catch (Exception error)
        {
            StudioLog.Info("Turntable: camera release failed: " + error);
        }

        try
        {
            StudioScene.HideCharacter(false);
        }
        catch (Exception)
        {
            // Character gone.
        }

        if (_pending != null)
        {
            // Abandoned while running: a completed Keen task is already back in its pool and must not be touched.
            if (_pending.GetType().GetProperty("IsCompleted")?.GetValue(_pending) is not true)
                SkipWait(_pending);

            _pending = null;
        }

        _camera = null;
        StudioLog.Info(message);
        _report?.Invoke(message);
    }

    // Keen tasks keep a faulted result until read: declare that nobody awaits this one (PLUGIN_API_NOTES, Tasks).
    private static void SkipWait(object task)
    {
        try
        {
            task.GetType().GetMethod("SkipWait", Type.EmptyTypes)?.Invoke(task, null);
        }
        catch (Exception)
        {
            // Best effort.
        }
    }

    private static string Safe(string name)
    {
        char[] invalid = Path.GetInvalidFileNameChars();
        char[] chars = name.ToCharArray();
        for (int i = 0; i < chars.Length; i++)
            if (Array.IndexOf(invalid, chars[i]) >= 0)
                chars[i] = '_';

        string safe = new string(chars).Trim();
        return safe.Length == 0 ? "Grid" : safe.Length > 60 ? safe.Substring(0, 60) : safe;
    }
}
