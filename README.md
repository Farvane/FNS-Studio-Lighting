# \[FNS\] GRIDWORX - Studio Lighting

**v1.2.0**: optional Pulsar Modern client plugin for Space Engineers 2.

Applies neutral studio lighting in any world. The default **FNS Studio** profile
turns the sun disc off and uses a subdued directional key with neutral ambient
fill, directional shadows off, fixed exposure and bloom off.
The settings screen adjusts every part of it live:

| Control | Range | What it changes |
| --- | --- | --- |
| Key light | 0-200 (vanilla 150) | Directional (sun) light intensity |
| Ambient fill | 0-1 | Neutral grey ambient light |
| Indirect fill | 0-5 (vanilla 1) | Image-based diffuse light |
| Skybox brightness | 0-2 | Brightness of the sky |
| Exposure | -5 to +5 EV | Offset from the world's exposure; only while eye adaptation is off |
| Sun disc, sun flares, shadows, bloom, eye adaptation | on/off | The matching renderer feature |
| Fixed key-light direction | azimuth 0-359°, elevation ±90° | Holds the sun at one angle instead of the world's sun |
| Black backdrop | on/off | Hides the skybox; its fill light goes too, so raise Ambient fill |
| Fill light | 0-10 (0 = off) | A plugin point light just above the camera that follows the view |
| Rim light | 0-10 (0 = off) | A plugin point light behind the grid you look at, on the far side from you |

**Default** loads the FNS Studio values. Built-in presets: **FNS Studio**,
**Shadow check** (raking key with shadows to read panel depth) and
**Catalogue** (flat light from a fixed angle for thumbnails). Save your own
setups as named presets; load, rename and delete them from the same screen.

Verified in game (2026-12-05): fill and rim lights (strength 5 at about 20 m is
bright; the scale was halved after the test), A/B from the screen and the Build
Tools radial, the world preset applied on load (the world's save info arrives about 30 s after
the environment, so the plugin retries for a minute), and a 12-frame turntable
with a level orbit. Captures are PNGs at screen resolution, about 7 MB each, in
`Pictures\FNS Turntable` (which OneDrive syncs when it backs up Pictures).

**A/B compare** flips between two chosen presets (from the screen, or from
FNS Build Tools' radial Lighting ring). **This world** remembers a preset for
the loaded world, told apart by its persistent id: each time that world loads,
the preset loads and studio lighting turns on. **Turntable** orbits the camera
around the grid you look at, about the world's up there (against gravity; the
grid's own up in zero-g), from your current distance and height, and saves
12-72 screenshots without the HUD to `Pictures\FNS Turntable`; your character
is hidden meanwhile and the camera is given back at the end.

The plugin changes local rendering only, not gameplay or saved world data.
Planets can blend their own lighting over these values near the surface.

Requires **Pulsar Modern**. It is not tied to one game build: it was validated
on **SE2 4.1.1.84**, and on another build any setting the game no longer has
is skipped on its own (the status line names it) while the rest still apply.
The FNS Design Range skybox is no longer required; it still works as a neutral
backdrop. Windows is the release test platform; multiplayer and Linux are not
validated. Every player who wants these lighting changes needs the plugin.

## Other FNS plugins

`StudioLightingBridge` (public static) exposes `Enabled` and `Toggle()` so
FNS Build Tools' radial menu can switch this plugin on or off, and
`PresetNames`, `ActivePreset` and `ApplyPreset(name)` to switch presets.
Other plugins find it by type name at runtime, with no assembly reference.
Nothing else is exposed.

## Install

1. Install Pulsar from https://github.com/SpaceGT/Pulsar/releases and run Modern.
2. Close SE2/Pulsar. Extract `FNSStudioLighting.dll` and
   `FNSStudioLighting.xml` from the release ZIP into the existing
   `Modern/Local` directory under your Pulsar installation. The XML supplies
   the friendly name and description shown by Pulsar.
3. Disable the old experimental `FNSStudioLightingPOC` plugin if installed.
4. Enable **FNSStudioLighting** in your Pulsar profile and launch SE2.
5. Open the companion's settings from the Pulsar plugin menu and tick **Enable
   studio lighting (any world)**. It starts disabled.
6. Load any world. Settings should report **Applied: studio lighting**.

The direct download does not depend on inclusion in the shared plugin list.
Do not install both a local copy and a later hub copy at the same time.

## Settings and recovery

The settings screen shows disabled, waiting, active, unavailable or conflicting
frame status. Changes take effect immediately in a loaded world, and disabling
restores the world's own lighting while still owned. If the engine or another
plugin replaces that frame, this companion releases ownership and pauses rather
than overwriting it. Toggle off/on to retry.

Settings are stored in `settings.json` inside the plugin configuration directory
provided by Pulsar: on/off, the current values and your saved presets. A
version 1.0 file (on/off only) loads with the FNS Studio values. Missing
settings start disabled. Out-of-range values are clamped, and a preset that
cannot be read is skipped and named on the settings screen. A file that is not
readable at all is kept as `settings.invalid.json` and the plugin starts from
the defaults. If restoration fails, restart SE2 before continuing.

Uninstall with SE2/Pulsar closed: disable the plugin in its profile and remove
`FNSStudioLighting.dll` from `Modern/Local`. The Workshop skybox remains usable
with normal game lighting.

## Vanilla mod (needs -loadScripts)

**FNS Studio Lighting** is the same tool as a scripted Space Engineers 2 mod: no Pulsar needed. It is
**script-only**: SE2 runs mod scripts only when started with the `-loadScripts` launch option (Steam > Space
Engineers 2 > Properties > Launch options). Without it the mod does nothing. Validated on SE2 4.1.1.97 (mod v1.0.0).

### Use

- **Ctrl+Alt+F6** opens the FNS menu: **Studio** (on/off), **Presets** (load a built-in or saved preset; it turns
  studio lighting on), **Adjust** (every value of the table above, live, with sliders and switches), **Compare**
  (set A or B to the preset in use, toggle A/B), **World** (this world loads the preset in use), **Turntable**
  (12, 24, 36 or 72 frames) and **Settings** (status, hotkey, debug logging). Clear the hotkey in Settings to turn it off.
- Presets and settings live in `%AppData%\SpaceEngineers2\FNS\StudioLighting\settings.json`. It has the plugin's
  layout, so a plugin `settings.json` can be copied there (with the game closed) to reuse its presets.
- FNS Build Tools (plugin or mod) shows a Lighting sector for the mod too: the mod exposes the same bridge members as
  `Farvane.StudioLighting.Mod.StudioLightingBridge`.
- If the Pulsar plugin is also loaded, the mod stays idle and the plugin keeps the lighting.

### How it differs from the plugin

No Harmony. The plugin learned of a world's lighting from postfixes on the environment and frame publishers; the mod
looks at the renderer's active frame configuration every frame and puts studio lighting on top of any configuration
that is not its own. The fixed key direction uses the sun component's own sticky debug override instead of a prefix
on its per-frame update. The fill and rim lights and the turntable run from the frame tick instead of timers.

One behaviour is new: the plugin gave the world its lighting back when you left a world (a prefix on Disconnect and
ExitGame); mod scripts stop with the world, so studio lighting **stays on in the next world of the same game
session** (the engine only republishes frame settings when the definitions change). The mod recognises its own
profile there and keeps working; turn studio lighting off before loading a world without the mod, or restart.
Multiplayer has not been validated. See [docs/VANILLA_MOD.md](docs/VANILLA_MOD.md) for the parity table and tests.

### Source

`vrage3-project/` is a `mod_snapshot` of the Mod Hub project (FNS Dev MCP), with the scripts in
`vrage3-project/Scripts/Client/StudioLighting/` and the FNS mod UI kit in `Scripts/Client/FnsModUi/` (synced from FNS
Dev MCP `kits/mod-ui`, never edited here). `LightingValues.cs` and the preset rules in `LightingSettings.cs` are
adapted copies of the plugin's `ClientPlugin` files, which stay the master. The scripts use VRage and CoreLib only, so
Keen's SDK Builder can build the project. The mod is published with FNS Dev MCP `workshop_publish`, never from Mod Hub
(Mod Hub uploads leave `Scripts/` out). `workshop/` holds the Workshop text, preview and its render recipe.

## Development

Requires the installed game assemblies and .NET 10 SDK:

```powershell
.\build.ps1 -Game2Path 'path-to-your-SE2-Game2-directory'
```

Builds a Release DLL, runs the unit tests in `Tests/` (settings, presets and
value ranges; no game assemblies) and writes a documentation package under
`artifacts/`.
No automatic deployment or publishing. Source is MIT licensed; the skybox
artwork retains its separate license. See `THIRD-PARTY-NOTICES.md`.

For repeatable in-game review, place white, black, neutral gray, OPC orange
(`#E96512`), FNS blue (`#3584C4`) and FNS green (`#42B77B`) armor on one test
assembly. Keep the camera, graphics options and exposure conditions fixed;
capture vanilla, then studio-lighting views at 0, 90, 180 and 270 degrees to
the sun. Compare orientation-to-orientation brightness, retained paint
saturation, white clipping, dark-surface detail and whether enough subtle
shading remains to read the geometry. Visual calibration still requires SE2;
the build cannot establish that the profile is perceptually correct.

This is a community plugin, not an official Keen Software House product.
