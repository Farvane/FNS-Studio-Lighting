# Vanilla mod: parity with the plugin, and how it was tested

Written for: FNS developers maintaining the scripted vanilla version of Studio Lighting (`vrage3-project/`).

## Parity

| Plugin (Pulsar, Harmony) | Mod (`-loadScripts`, no Harmony) | Status |
|---|---|---|
| Postfix on `EnvironmentResourcesConfigurationPostProcessor.Publish`: apply when a world's environment publishes | Every frame, read `RenderSettingsManipulator._activeFrameConfig`; a configuration that is not ours is the world's baseline and gets the studio profile on top | Same result; tested |
| Postfix on `FrameSettingsPostProcessor.Publish`: pause if another frame configuration replaces ours | Same frame check: a replacement becomes the new baseline; 4 replacements within 20 s pause studio lighting (a fight) | Tested (apply, live edit, restore) |
| Prefix on `GameAppComponent.Disconnect` / `ExitGame`: give the world its lighting back | None: mod scripts stop with the world. Ownership is kept in `AppDomain` data, so the next session recognises its own profile, edits or restores it | **Different**: the lighting stays on in the next world of the same game session (verified: the engine kept our profile across a world reload) |
| Prefix on `SunRenderSessionComponent.UpdateSun`: hold the key direction | `ISunDebug.Override(azimuth, elevation)` (the component's own sticky debug override), set again every 30 frames and on a new session | Tested |
| Fill and rim point lights (`RenderContracts`) on a DispatcherTimer | Same calls by reflection, from the frame tick | Tested |
| Turntable (camera override, `TakeScreenshotAsync`) on a DispatcherTimer | Same calls by reflection, a frame-driven state machine | Tested (4 frames) |
| Settings screen (Avalonia, Pulsar config dialog) | FNS radial (Ctrl+Alt+F6) + Adjust, Presets and Settings screens (FNS mod UI kit) | Opened and closed by the self-test; **owner look pending** |
| `StudioLightingBridge` for Build Tools | `Farvane.StudioLighting.Mod.StudioLightingBridge`, same members plus `Running` | Tested from the Build Tools mod |
| Pulsar config folder | `%AppData%\SpaceEngineers2\FNS\StudioLighting\settings.json`, same layout | Tested |

## Self-test

`settings.json` `"SelfTest": true` (and `"IgnorePlugin": true` when the Pulsar plugin is loaded) runs `SelfTest.cs`
once after a world loads and logs `[FNS Studio Lighting] SELFTEST PASS|FAIL|SKIP <step>` lines; it puts the settings
back afterwards. Never ship it on.

Results, SE2 4.1.1.97, Pulsar launch with `-loadScripts` (plugin controller switched off in memory), fresh empty world:
10 pass, 1 skip (world-info needs a saved world; an unsaved world has no persistent id), 0 fail: enable (frame
readback), Shadow check preset (key 40, shadows, key direction held), live edit (key 77, black backdrop), fill/rim
lights, A/B compare, bridge by name, radial, screens, turntable (4 PNGs), disable restores the world frame, lights and
sun.

Further checks the same night (2026-12-14):

- **World preset on a saved world:** in "Quick Start Survival 1" (a planet world), World preset set to Catalogue; in a
  new game session, loading that save applied Catalogue on its own about 60 s after the load (the save info arrives
  late) and turned studio lighting on. Loaded with autosave off; the save folder is unchanged.
- **Second world in one session:** after unloading a fresh world and loading another, the renderer still held the
  mod's profile (key light 40, ownership recognised).
- **Vanilla launch** (no Pulsar) with `-loadScripts`: both mods compile and the game reaches the main menu.

**Owner playtest (2026-12-14): full pass.** Vanilla launch (no Pulsar) with `-loadScripts`, both FNS mods mounted,
new empty Creative world: every step of the checklist below passed, including the chord, radial and screens. The game
log stayed clean.

## Not tested

Multiplayer, Linux, UI scaling, gamepad.

## Owner playtest checklist (mod v1.0.0)

Start SE2 with `-loadScripts` and without the Studio Lighting Pulsar plugin (or the mod stays idle). For a local test
the MCP can mount the project: `game_launch_test(projects=["FNS Studio Lighting"], load_scripts=True, launcher="vanilla")`.

1. Load a world, press **Ctrl+Alt+F6**: the FNS radial opens (Studio, Presets, Adjust, Compare, World, Turntable, Settings). Does the chord clash with anything?
2. **Studio** on/off: studio lighting on, then the world's own lighting back.
3. **Adjust**: drag each slider and tick each box; the view follows live. Do the game's slider and check box styles look right on the FNS panel? Is the screen too tall at your resolution?
4. **Presets**: load Shadow check and Catalogue; save one under a name, rename it, delete it.
5. **Compare**: Set A, load another preset, Set B, Toggle A/B a few times.
6. **World** in a saved world: Use here, reload the world: the preset comes back on its own.
7. **Turntable** 12 frames: the camera orbits, the HUD and your character are hidden, PNGs land in `Pictures\FNS Turntable`.
8. Load a second world in the same session: studio lighting is still on (expected); turn it off and on.
9. With FNS Build Tools (mod) also loaded: its radial has a Lighting sector that switches this mod.
