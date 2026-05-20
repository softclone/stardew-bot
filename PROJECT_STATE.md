# FarmBot Project State

## Current Status
- **Version**: v0.0.9
- **Last Update**: 2026-05-19
- **Build**: ✅ `dotnet build` produces 0 errors, 0 warnings
- **Deploy**: Needs to be copied to `C:\Program Files (x86)\Steam\steamapps\common\Stardew Valley\Mods\FarmBot\`

## What Works
- FarmBot.dll builds cleanly
- F5 toggle on/off
- F6 status dump
- Console commands: `farmbot reload`, `farmbot status`
- State machine: Idle → Traveling → Working
- Pathfinding to tiles
- Watering can refill logic

## What's Being Worked On
### v0.0.9: Full Map Scan
- Rewrote `ScanLocation()` to iterate entire map bounds using `Game1.farm.GetHoeDirtAtTile(tile)` for Farm locations
- `GetHoeDirtAt()` updated: Farm delegates to `GetHoeDirtAtTile()`, non-Farm falls back to `terrainFeatures.TryGetValue()`
- Fixed typo in `MoveToward()`: `task.Y` → `playerTile.Y` in dy direction comparison

### In Progress: GameCapture Mod (tile property inspection)
- Goal: Dump xTile Buildable layer tile properties to find which tiles are tillable
- Status: **BLOCKED** — compilation errors from PowerShell regex edits
  - `GetTileLayer()` doesn't exist on `Layer`
  - `IsBuildable()`/`IsDiggable()` don't exist on `Layer`
  - `TileProperties` doesn't exist on `Tile`
- Need to fix: correct xTile API for accessing tile buildable/diggable flags
- File: `C:\Users\user\.openclaw\workspace\stardew-bot\my-bot\GameCapture\GameCaptureMod.cs`

## Key Findings
- Farm class has **NO `tilledDirt` field** in SV 1.6
- `GetHoeDirtAtTile(Vector2)` is the correct API for Farm locations
- For non-Farm locations, `terrainFeatures.TryGetValue()` works
- Map dimensions: `Map.Layers[0].LayerWidth` / `LayerHeight`
- xTile tile properties need correct API — `layer.Tiles[x,y].TileProperties` was wrong, need to check xTile docs

## Next Steps
1. Fix GameCapture xTile API calls (or use reflection to find correct method)
2. Dump tillable tile map to `game_state.json`
3. Update FarmBot to use the tillable tile data
4. Test in-game
5. Expand bot: hoe → plant → water → harvest loop

## Project Paths
- Code: `C:\Users\user\.openclaw\workspace\stardew-bot\my-bot\FarmBot\`
- GameCapture: `C:\Users\user\.openclaw\workspace\stardew-bot\my-bot\GameCapture\`
- Deploy: `C:\Program Files (x86)\Steam\steamapps\common\Stardew Valley\Mods\FarmBot\`
- Game DLL: `C:\Program Files (x86)\Steam\steamapps\common\Stardew Valley\Stardew Valley.dll`

## Lessons
- Never use PowerShell regex to patch C# code — it breaks variable scope
- Always verify xTile API against actual SMAPI/SV DLLs, not guesses
- SMAPI path may not be at default location — search for it
- Build after every GameCapture change to catch errors early
