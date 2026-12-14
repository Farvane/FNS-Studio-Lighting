# Workshop: FNS Studio Lighting (vanilla mod)

Upload with FNS Dev MCP `workshop_publish` only (never Mod Hub: its uploads leave `Scripts/` out). The Mod Hub
project has no Mod Hub metadata, so pass these every time:

- project: `FNS Studio Lighting`
- title: `FNS Studio Lighting`
- summary: the text of `description.txt` (about 1.6 kB; the metadata record is about 3.1 kB of SE2's 5,000)
- tags: `["ModTagOther"]` (Mod Hub has no script tag)
- preview: `workshop/thumbnail.jpg` (1920 x 1080, A2 layout, FNS white with OPC Orange, badge "REQUIRES -LOADSCRIPTS";
  `thumbnail-recipe.json` re-renders it with `workshop_thumbnail`)
- version: `1.0.0`; change note: "First release: scripted vanilla version of the Studio Lighting plugin."

State (2026-12-14): not uploaded. Dry run passed (script check game + Builder, Builder publish, metadata ~3.1 kB).
The first upload creates a new Private item; later uploads update it and keep the visibility set on Steam.
