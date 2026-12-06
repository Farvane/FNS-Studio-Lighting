using System;
using System.Globalization;
using System.IO;
using Avalonia.Threading;
using Keen.VRage.Core;
using Keen.VRage.Library.Diagnostics;
using Keen.VRage.Library.Filesystem;
using Keen.VRage.Library.Mathematics;
using Keen.VRage.Render.EngineComponents;

namespace Farvane.StudioLighting;

/// <summary>
/// Turntable capture: orbits the render camera around the looked-at grid (about your view's up axis, starting from
/// your current view: same distance and height) and saves one screenshot per step without the HUD, as the game's
/// blueprint thumbnails do (MainRenderTarget.TakeScreenshotAsync, withoutUi). Your character is hidden meanwhile.
/// The camera is always given back, also when a frame fails.
/// </summary>
internal sealed class Turntable
{
    private const string Label = "[FNS Studio Lighting] ";
    private static readonly TimeSpan Settle = TimeSpan.FromMilliseconds(350);
    private static readonly TimeSpan FrameTimeout = TimeSpan.FromSeconds(15);

    public bool Running { get; private set; }

    /// <summary>Starts a capture of <paramref name="frames"/> frames; <paramref name="report"/> gets progress and the result.</summary>
    public string Start(int frames, Action<string> report)
    {
        if (Running) throw new InvalidOperationException("A turntable capture is already running");
        if (frames is < 4 or > 360) throw new InvalidOperationException("Choose 4 to 360 frames");
        var camera = StudioScene.Camera() ?? throw new InvalidOperationException("Load a world first");
        var start = StudioScene.CameraTransform() ?? throw new InvalidOperationException("The camera is unavailable");
        var grid = StudioScene.LookedAtGrid() ?? throw new InvalidOperationException("Look at a grid first");
        var folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyPictures), "FNS Turntable",
            Safe(grid.Name) + " " + DateTime.Now.ToString("yyyy-MM-dd HHmmss", CultureInfo.InvariantCulture));
        Directory.CreateDirectory(folder);

        // Orbit about the camera's own up axis through the grid's centre, starting from where the camera is now: the first
        // frame is the current view and the horizon stays level (a grid's own up need not be the world's up).
        var offset = start.Position - grid.Centre;
        var cameraUp = Vector3.Normalize(Vector3.Transform(Vector3.UnitY, start.Orientation));
        var up = new Vector3D(cameraUp);
        var height = Vector3D.Dot(offset, up);
        var flat = offset - up * height;
        var radius = flat.Length();
        if (radius < 0.5) throw new InvalidOperationException("Step back from the grid's centre line first");
        var axisX = flat / radius;
        var axisY = Vector3D.Cross(up, axisX);

        Running = true;
        var frame = 0;
        StudioScene.HideCharacter(true);
        var timer = new DispatcherTimer { Interval = Settle };
        object? pending = null;
        FileHandleWritable? handle = null;
        var shotStarted = DateTime.UtcNow;
        void Finish(string message)
        {
            timer.Stop();
            try
            {
                camera.SetNextTransitionNonSmooth();
                camera.SetTransformOverride(null);
            }
            catch (Exception error)
            {
                Log.Default.WriteLine(Label + "Turntable: camera release failed: " + error);
            }
            try { StudioScene.HideCharacter(false); } catch (Exception) { /* character gone */ }
            Running = false;
            report(message);
        }
        void Aim(int i)
        {
            var angle = 2 * Math.PI * i / frames;
            var at = grid.Centre + up * height + (axisX * Math.Cos(angle) + axisY * Math.Sin(angle)) * radius;
            camera.SetNextTransitionNonSmooth();
            camera.SetTransformOverride(new WorldTransform(at, StudioScene.LookAt(at, grid.Centre, cameraUp)));
        }
        Aim(0);
        timer.Tick += (_, _) =>
        {
            try
            {
                if (pending is null)
                {
                    // The camera has settled on this frame's pose: capture it.
                    var name = "fns-turntable-" + Guid.NewGuid().ToString("N") + ".png";
                    handle = FileSystem.Temp.GetFileHandleWritable(name);
                    pending = RenderEngineComponent.Instance.RenderContracts.GetMainTarget()
                        .TakeScreenshotAsync(handle.Value, null, null, withoutUi: true, awaitWrite: true);
                    shotStarted = DateTime.UtcNow;
                    timer.Interval = TimeSpan.FromMilliseconds(50);
                    return;
                }
                if (!Completed(pending))
                {
                    if (DateTime.UtcNow - shotStarted > FrameTimeout) Finish("Turntable stopped: frame " + (frame + 1) + " was not captured in time. " + frame + " frames in " + folder);
                    return;
                }
                pending = null;
                var target = Path.Combine(folder, "frame_" + frame.ToString("000", CultureInfo.InvariantCulture) + ".png");
                // GetAbsolutePath throws until the file exists, so resolve it only now.
                var temp = handle is { } h && h.Exists() ? h.GetAbsolutePath() : null;
                if (temp is not null && File.Exists(temp)) File.Move(temp, target, overwrite: true);
                else Log.Default.WriteLine(Label + "Turntable: frame " + frame + " produced no file");
                frame++;
                if (frame >= frames)
                {
                    Finish("Turntable: " + frames + " frames of " + grid.Name + " saved in " + folder);
                    return;
                }
                Aim(frame);
                timer.Interval = Settle;
            }
            catch (Exception error)
            {
                Log.Default.WriteLine(Label + "Turntable failed: " + error);
                Finish("Turntable failed (" + error.GetType().Name + ") after " + frame + " frames; see the SE2 log");
            }
        };
        timer.Start();
        return "Turntable: capturing " + frames + " frames of " + grid.Name + " (keep the game window focused)…";
    }

    /// <summary>The engine's own Task type: read IsCompleted by reflection (no await on the UI thread).</summary>
    private static bool Completed(object task) =>
        task.GetType().GetProperty("IsCompleted")?.GetValue(task) is true;

    private static string Safe(string name)
    {
        var invalid = Path.GetInvalidFileNameChars();
        var chars = name.ToCharArray();
        for (var i = 0; i < chars.Length; i++)
            if (Array.IndexOf(invalid, chars[i]) >= 0) chars[i] = '_';
        var safe = new string(chars).Trim();
        return safe.Length == 0 ? "Grid" : safe.Length > 60 ? safe.Substring(0, 60) : safe;
    }
}
