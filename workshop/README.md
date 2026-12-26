# Workshop: FNS Studio Lighting (vanilla mod)

Upload with FNS Dev MCP `workshop_publish` only (never Mod Hub: its uploads leave `Scripts/` out). The Mod Hub
project has no Mod Hub metadata, so pass these every time:

- project: `FNS Studio Lighting`
- title: `FNS Studio Lighting`
- summary: the text of `description.txt` (about 1.6 kB; the metadata record is about 3.1 kB of SE2's 5,000)
- tags: `["ModTagOther"]` (Mod Hub has no script tag)
- preview: `workshop/thumbnail.jpg` (1920 x 1080, A2 layout: a Command Bay station with an OPC Orange seat (Paint Gun Color Picker's paint) between two glowing softboxes,
  badge "REQUIRES -LOADSCRIPTS";
  `thumbnail-recipe.json` re-renders it with `workshop_thumbnail`)
- version: `1.1.0`; change note: "Leaving a world gives it its own lighting back. Adjust keeps your values when you close it, keeps the preset in use when you open it, and greys out controls that do nothing. Choose any two presets for A/B. The lighting windows sit beside the view and no longer darken it. Saving over or deleting a preset asks first. Set the hotkey by pressing it. An unreadable settings file is backed up instead of blocking saves."
- v1.0.0 (2026-12-14): first release. A first v1.1.0 build was uploaded and withdrawn 2026-12-15; the final v1.1.0, tested without Pulsar, was uploaded later that day (item is Public).
- v1.1.1 (2026-12-17): mod UI kit 0.4.0, switching to a world with a different mod list no longer needs a game restart. Uploaded with workshop_publish; the item stays Public.
- v1.2.0 (2026-12-20): FNS screen look (card beside the menu, framed windows), toolbar buttons and Hide HUD, mod UI kit 0.5.1. Owner playtest passed and code review done before the upload. Uploaded with workshop_publish; the item stays Public.
- v1.2.1 (2026-12-20): mod UI kit 0.5.2 (the kit FNS PiP uses; only the windows' footer tag is wider). Smoke-tested in vanilla SE2 with all three FNS scripted mods. Uploaded with workshop_publish; the item stays Public.
- v1.2.2 (2026-12-25): mod UI kit 0.5.4 (FNS-Dev-MCP d8c3c0e): large menu drawings are split so they cannot crash the game's UI drawing (found in FNS PiP; never seen in this mod). Tested in vanilla SE2 4.1.1.97 with all five menu mods loaded. Uploaded with workshop_publish 2026-12-25; the item stays Public.

State (2026-12-14): uploaded as Workshop item 3856152031, Private then, Public by 2026-12-15 (https://steamcommunity.com/sharedfiles/filedetails/?id=3856152031), with the function thumbnail.
Later uploads update this item (workshop_publish reads FNSWorkshop.ledger.json) and keep the visibility set on Steam.
