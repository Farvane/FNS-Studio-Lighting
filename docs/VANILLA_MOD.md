# Vanilla mod: parity with the plugin, and how it was tested

Written for: FNS developers maintaining the scripted vanilla version of Studio Lighting (`vrage3-project/`).

## Parity

| Plugin (Pulsar, Harmony) | Mod (`-loadScripts`, no Harmony) | Status |
|---|---|---|
| Postfix on `EnvironmentResourcesConfigurationPostProcessor.Publish`: apply when a world's environment publishes | Every frame, read `RenderSettingsManipulator._activeFrameConfig`; a configuration that is not ours is the world's baseline and gets the studio profile on top | Same result; tested |
| Postfix on `FrameSettingsPostProcessor.Publish`: pause if another frame configuration replaces ours | Same frame check: a replacement becomes the new baseline; 4 replacements within 20 s pause studio lighting (a fight) | Tested (apply, live edit, restore) |
| Prefix on `GameAppComponent.Disconnect` / `ExitGame`: give the world its lighting back | Every frame, read `GameAppComponent._isTransitioning`. The game sets it, waits for saving and runs about 15 more frames before it drops the world; a session that already ran without the flag is being left, so those frames restore the frame settings, the sun and the lights. The setting stays on, and the next world is lit on its own baseline. Ownership in `AppDomain` data stays as a fallback. `ExitGame` needs nothing: the settings live in memory only | Same result since v1.1.0; tested |
| Prefix on `SunRenderSessionComponent.UpdateSun`: hold the key direction | `ISunDebug.Override(azimuth, elevation)` (the component's own sticky debug override), set again every 30 frames and on a new session | Tested |
| Fill and rim point lights (`RenderContracts`) on a DispatcherTimer | Same calls by reflection, from the frame tick | Tested |
| Turntable (camera override, `TakeScreenshotAsync`) on a DispatcherTimer | Same calls by reflection, a frame-driven state machine | Tested (4 frames) |
| Settings screen (Avalonia, Pulsar config dialog) | FNS radial (Ctrl+Alt+F6) + Adjust, Presets, Compare and Settings screens (FNS mod UI kit) | Same functions since v1.1.0 (below); self-test and screenshots |
| Slider values kept when the screen closes; load-time slider events are not edits; inactive controls disabled | Same. A slider that was not moved keeps its exact loaded value, so a preset between two slider steps (Catalogue's ambient 0.847) stays that preset | Since v1.1.0; tested |
| A/B pair from two preset lists | Compare > Choose A and B… (two lists); Set A / Set B in the radial still take the preset in use | Since v1.1.0; tested |
| Unreadable `settings.json` kept as `settings.invalid.json`, then defaults | Same; only a file that cannot be copied either is left alone and not saved over | Since v1.1.0; tested |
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

**v1.1.0 (2026-12-15), SE2 4.1.1.97, Pulsar launch with `-loadScripts`:** self-test 15 pass, 1 skip (world-info), 0
fail, with five new steps: opening Adjust keeps the preset, disabled controls follow their switches, Adjust saves on
close, the Compare screen, an invalid settings file.

Leaving a world, with Catalogue and the fill and rim lights on (renderer read back from outside the mod):

- **To the main menu** (`Disconnect`): key light 5 -> 150, bloom and sun disc back, within 40 ms of the transition
  starting; after loading a world again, studio lighting came on by itself.
- **Straight into another world** (load from inside a world): restored first, then applied on the new world's baseline.
- **Exit to desktop** with studio lighting on: the game closes normally.

Test trap: call `IGameApp.Disconnect()` on the main thread. Posted through Avalonia's dispatcher, Keen's
`SynchronizationContext` is null and `GameAppComponent.NextFrame()` crashes the game.

**Vanilla SE2 without Pulsar (2026-12-15, live access through the private se-mcp build):** v1.1.0 passed before and
after the window rework below; the final run was 16 pass, 1 skip (world-info), 0 fail, plus leaving to the menu, loading
from inside a world, and the hotkey setting with simulated keys.

**Windows reworked after a usability review (kit 0.3.0):** Adjust, Presets and Compare sit at the left edge without the
usual dimming, so the light can be judged while it changes (a deliberate exception to the kit's centred, dimmed window).
Disabled sliders fade (the game's theme makes them brighter). Presets follows Load (it kept the old name), asks before
replacing or deleting, and needs a name before Save or Rename. Compare saves the pair as it is chosen and has Show A and
Show B. The hotkey is set by pressing it. World and Turntable entries say why they cannot be used.

**v1.2.2, kit 0.5.4 (2026-12-25):** Mod UI kit 0.5.4 (FNS-Dev-MCP d8c3c0e): large menu drawings are split so they cannot crash the game's UI drawing (found in FNS PiP; never seen in this mod). Tested in vanilla SE2 4.1.1.97 with all five menu mods loaded.

**v1.2.1, kit 0.5.2 (2026-12-20):** Mod UI kit 0.5.2 (FNS-Dev-MCP ddffa45), the kit FNS PiP moved onto. For this mod: the footer tag of its windows is at least 60 wide; nothing else changes (the new radial options and the block-screen fix are not used here).

**v1.2.0, FNS screen look and toolbar buttons, kit 0.5.1 (2026-12-20):** the radial and the windows wear the FNS
screen look (cut plates, a card that says what each item does, framed windows with the Circle F). Hide HUD, for clean
screenshots, on the radial and the toolbar. Six toolbar buttons (G-screen: FNS Tools > Studio Lighting): the menu,
Studio on/off, Toggle A/B, Adjust, Hide HUD and the Turntable ring; their ids are saved in worlds, never rename them.
Owner playtest passed 2026-12-20 in vanilla SE2 4.1.1.97 with `-loadScripts`, all three FNS scripted mods together; checked by script before and after a code review (kit 0.5.1).

**v1.1.1, kit 0.4.0 (2026-12-17): SE2 4.1.1.97 never clears compiled mod scripts, so on kit 0.3.0 a second world with a different mod list in the same game session failed ("World could not be loaded"; log "same key ... Key: Client"). The kit now releases the mod's scripts when the game unloads it. Tested in vanilla SE2 4.1.1.97 with `-loadScripts`, four worlds in one session from world mod lists (Studio Lighting, Studio Lighting + another FNS mod, none, Studio Lighting): "scripts released for reloading" at each change, the kit started again on each load, the hotkey opened the radial from the new copy only, nothing answered in the world without the mod, no load errors. A launch without the live test tool reached the main menu with the mod mounted and logged only the usual mount warning (contentcache.vrb not in the project root); no world was loaded there, so the scripts were not run without the live tool. Version check (2026-12-17): the v1.1.1 build logs "mod v1.1.1 loaded" in a world with all three FNS scripted mods, its hotkey opens the menu, and the scripts are released and loaded again after a world without mods.**

## Not tested

Multiplayer, Linux, UI scaling, gamepad.

## Owner playtest checklist (mod v1.1.0)

Start SE2 with `-loadScripts` and without the Studio Lighting Pulsar plugin (or the mod stays idle). For a local test
the MCP can mount the project: `game_launch_test(projects=["FNS Studio Lighting"], load_scripts=True, launcher="vanilla")`.

1. Load a world, press **Ctrl+Alt+F6**: the FNS radial opens (Studio, Presets, Adjust, Compare, World, Turntable, Settings). In Settings, press the hotkey button and then new keys; Default brings it back.
2. **Studio** on/off: studio lighting on, then the world's own lighting back.
3. **Adjust**: drag each slider and tick each box; the view follows live. Close it, restart the game: the values are still there. Exposure greys out with eye adaptation on, the key angles without a fixed key direction. Does the window leave enough of the view free at your resolution?
4. **Presets**: load Shadow check and Catalogue; save one under a name, save again under the same name (it asks), rename it, delete it (it asks).
5. **Compare**: choose two presets, Show A and Show B; then Toggle A/B from the radial.
6. **World** in a saved world: Use here, reload the world: the preset comes back on its own.
7. **Turntable** 12 frames: the camera orbits, the HUD and your character are hidden, PNGs land in `Pictures\FNS Turntable`.
8. With studio lighting on, exit to the main menu and load a world **without** the mod: its own lighting is back. Load a world with the mod: studio lighting comes on again.
9. With FNS Build Tools (mod) also loaded: its radial has a Lighting sector that switches this mod.
