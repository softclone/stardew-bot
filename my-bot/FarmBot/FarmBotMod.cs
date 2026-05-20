using System.Collections.Generic;
using System.IO;
using Microsoft.Xna.Framework;
using StardewModdingAPI;
using StardewModdingAPI.Events;
using StardewValley;
using StardewValley.TerrainFeatures;
using StardewValley.Tools;
using StardewValley.Pathfinding;
using SVObj = StardewValley.Object;

namespace FarmBot;

public class FarmBotMod : Mod
{
    private StreamWriter? _log;
    private int _ticks;
    private bool _active;
    private List<FarmTask> _tasks;
    private int _taskIndex;
    private string _status;
    private int _hoeCharges;
    private int _hoeMaxCharges;
    private int _seedCount;
    private string _seedItemId = "";
    private int _waterLeft;
    private int _waterMax;
    private DateTime _lastWaterRefill;

    public FarmBotMod()
    {
        _tasks = new List<FarmTask>();
        _status = "idle";
    }

    public override void Entry(IModHelper helper)
    {
        var logDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "SMAPI", "Logs", "FarmBot");
        Directory.CreateDirectory(logDir);
        var logPath = Path.Combine(logDir, "farmbot.log");
        _log = new StreamWriter(logPath, append: true) { AutoFlush = true };
        Log("FarmBot v0.0.9 loaded!");
        helper.Events.GameLoop.UpdateTicked += OnUpdateTicked;
        helper.Events.GameLoop.DayStarted += OnDayStarted;
        helper.Events.Input.ButtonPressed += OnButtonPressed;
        helper.ConsoleCommands.Add("farmbot", "FarmBot commands", OnConsoleCommand);
    }

    private void OnDayStarted(object? sender, DayStartedEventArgs e)
    {
        Log("=== New day ===");
        _active = false; _tasks.Clear(); _taskIndex = 0; _status = "idle";
    }

    private void OnButtonPressed(object? sender, ButtonPressedEventArgs e)
    {
        if (e.Button == SButton.F5) { if (_active) StopBot(); else StartBot(); }
        if (e.Button == SButton.F6) {
            Log($"=== FarmBot Status === Active:{_active} Status:{_status} Tasks:{_tasks.Count - _taskIndex}/{_tasks.Count} Player:({Game1.player.TilePoint.X},{Game1.player.TilePoint.Y}) Location:{Game1.currentLocation?.Name}");
            if (Game1.player.CurrentTool is WateringCan wc) Log($"Water:{wc.WaterLeft}/{wc.waterCanMax}");
            Log($"Stamina:{Game1.player.Stamina:F0}/{Game1.player.maxStamina:F0} Hoe:{_hoeCharges}/{_hoeMaxCharges} Seeds:{_seedCount}x{_seedItemId}");
        }
    }

    private void OnConsoleCommand(string args, object console)
    {
        if (args == "reload") Log("Hot-reload requested!");
        else if (args == "status") Log($"Active:{_active} Status:{_status} Tasks:{_tasks.Count - _taskIndex}/{_tasks.Count}");
        else if (args == "start") StartBot();
        else if (args == "stop") StopBot();
        else Log("Commands: reload, status, start, stop");
    }

    private void OnUpdateTicked(object? sender, UpdateTickedEventArgs e)
    {
        if (!Context.IsWorldReady || !e.IsOneSecond) return;
        _ticks++;
        if (_active) TickBot();
    }

    private void StartBot()
    {
        if (!Context.IsPlayerFree) { Log("Can't start: player busy."); return; }
        Log("Starting FarmBot...");
        _active = true; _tasks.Clear(); _taskIndex = 0; _lastWaterRefill = DateTime.MinValue;
        CheckInventory(); ScanLocation();
        if (_tasks.Count == 0) { _status = "no tasks"; Log("No farming tasks found."); _active = false; return; }
        _status = $"scanning {_tasks.Count} tasks";
        Log($"Found {_tasks.Count} tasks. Starting execution.");
    }

    private void StopBot() { _active = false; Game1.player.Halt(); _status = "stopped"; Log("FarmBot stopped."); }

    private void CheckInventory()
    {
        _hoeCharges = 0; _hoeMaxCharges = 0; Hoe? hoeItem = null;
        if (Game1.player.CurrentTool is Hoe ch) hoeItem = ch;
        else foreach (var item in Game1.player.Items) if (item is Hoe h) { hoeItem = h; break; }
        if (hoeItem != null) { _hoeCharges = 9999; _hoeMaxCharges = 9999; Log($"Hoe found: upgradeTier={hoeItem.UpgradeLevel}"); }
        foreach (var item in Game1.player.Items) if (item is WateringCan wc) { _waterLeft = wc.WaterLeft; _waterMax = wc.waterCanMax; break; }
        _seedCount = 0; _seedItemId = "";
        foreach (var item in Game1.player.Items) if (item is SVObj obj && obj.ParentSheetIndex.ToString().StartsWith("383")) { _seedCount += obj.Stack; _seedItemId = obj.ItemId; }
        Log($"Inventory: hoe={_hoeMaxCharges}, water={_waterLeft}/{_waterMax}, seeds={_seedCount}x{_seedItemId}");
        var items = Game1.player.Items.Select(i => $"{i?.Name}(id={i?.ItemId}, stack={i?.Stack})");
        Log($"Items: {string.Join(", ", items)}");
    }

    private HoeDirt? GetHoeDirtAt(GameLocation location, Vector2 tile)
    {
        if (location is Farm)
        {
            var farmLoc = Game1.currentLocation as Farm; var hd = farmLoc.GetHoeDirtAtTile(tile); if (hd != null) return hd;
        }
        if (location.terrainFeatures.TryGetValue(tile, out var feature) && feature is HoeDirt hd2) return hd2;
        return null;
    }

    private bool IsBuildableTile(GameLocation location, Vector2 tile)
    {
        if (tile.X < 0 || tile.Y < 0 || tile.X >= location.Map.Layers[0].LayerWidth || tile.Y >= location.Map.Layers[0].LayerHeight)
            return false;
        var layers = location.Map.GetLayers();
        foreach (var layer in layers)
        {
            if (layer.LayerName.Equals("Buildable", StringComparison.OrdinalIgnoreCase))
            {
                var tileObj = layer.Tiles[tile.X, tile.Y];
                if (tileObj == null) return false;
                var props = tileObj.Properties;
                if (props != null && props.ContainsKey("buildable"))
                {
                    var val = props["buildable"];
                    if (val != null && val.ToString().Equals("1")) return true;
                }
                return false;
            }
        }
        return false;
    }

    private void ScanLocation()
    {
        var location = Game1.currentLocation;
        if (location == null) return;
        var totalHoeDirt = 0;
        var hoeDirtTiles = new List<(float x, float y, HoeDirt hd)>();

        if (location is Farm farm)
        {
            // Farm: use isTileHoeDirt + CanHoeAt to find ALL tiles
            // isTileHoeDirt = already tilled, CanHoeAt = can be hoed
            var width = location.Map.Layers[0].LayerWidth;
            var height = location.Map.Layers[0].LayerHeight;
            Log($"Scanning Farm {width}x{height} tiles...");
            for (int y = 0; y < height; y++)
            {
                for (int x = 0; x < width; x++)
                {
                    var tile = new Vector2(x, y);
                    if (location.isTileHoeDirt(tile))
                    {
                        // Already tilled — get the HoeDirt object
                        var hd = farm.GetHoeDirtAtTile(tile);
                        if (hd != null)
                        {
                            totalHoeDirt++;
                            hoeDirtTiles.Add((x, y, hd));
                        }
                    }
                    else if (IsBuildableTile(location, tile))
                    {
                        // Not tilled but can be hoed — add as hoe task
                        // We dont have a HoeDirt object yet (it gets created when hoed)
                        _tasks.Add(new FarmTask(FarmTaskState.Hoe, x, y));
                    }
                }
            }
            Log($"Found {totalHoeDirt} existing HoeDirt tiles + {_tasks.Count} unhoed tiles");
        }
        else
        {
            // Non-Farm: terrainFeatures.Pairs (lazy-loaded but thats all we have)
            foreach (var pair in location.terrainFeatures.Pairs)
            {
                var key = pair.Key;
                var feature = pair.Value;
                if (feature is HoeDirt hd) { totalHoeDirt++; hoeDirtTiles.Add((key.X, key.Y, hd)); }
            }
            Log($"Found {totalHoeDirt} HoeDirt tiles (map {location.Map.Layers[0].LayerWidth}x{location.Map.Layers[0].LayerHeight})");
        }

        int hoeCount = 0, plantCount = 0, waterCount = 0, harvestCount = 0;
        foreach (var (x, y, hd) in hoeDirtTiles)
        {
            if (hd.state.Value == 0) { hoeCount++; _tasks.Add(new FarmTask(FarmTaskState.Hoe, (int)x, (int)y)); }
            else if (hd.state.Value == 1 && hd.crop == null) { plantCount++; _tasks.Add(new FarmTask(FarmTaskState.Plant, (int)x, (int)y)); }
            else if (hd.state.Value == 1)
            {
                var crop = hd.crop;
                if (crop != null && !crop.dead.Value && !crop.fullyGrown.Value && !hd.isWatered())
                { waterCount++; _tasks.Add(new FarmTask(FarmTaskState.Water, (int)x, (int)y, crop.indexOfHarvest.Value)); }
                else if (crop != null && !crop.dead.Value && crop.fullyGrown.Value)
                { harvestCount++; _tasks.Add(new FarmTask(FarmTaskState.Harvest, (int)x, (int)y, crop.indexOfHarvest.Value)); }
            }
        }
        Log($"Phase 1 (hoe): {hoeCount} | Phase 2 (plant): {plantCount} | Phase 3 (water): {waterCount} | Phase 4 (harvest): {harvestCount}");
        Log($"Scan done: {_tasks.Count} total tasks");
    }

    private void TickBot()
    {
        if (_taskIndex >= _tasks.Count) { StopBot(); _status = "done"; Log("All tasks complete!"); return; }
        var task = _tasks[_taskIndex];
        if (Game1.player.Stamina <= 2) { StopBot(); _status = "exhausted"; Log("Bot stopped: exhausted."); return; }
        var playerTile = Game1.player.TilePoint;
        var dist = Math.Abs(playerTile.X - task.X) + Math.Abs(playerTile.Y - task.Y);
        if (dist > 1) { MoveToward(task); return; }
        ExecuteTask(task);
    }

    private void MoveToward(FarmTask task)
    {
        var playerTile = Game1.player.TilePoint;
        int dx = 0, dy = 0;
        if (task.X > playerTile.X) dx = 1; else if (task.X < playerTile.X) dx = -1;
        if (task.Y > playerTile.Y) dy = 1; else if (task.Y < playerTile.Y) dy = -1;
        var candidates = new List<Vector2>();
        if (dx != 0 && dy != 0) { candidates.Add(new Vector2(playerTile.X + dx, playerTile.Y)); candidates.Add(new Vector2(playerTile.X, playerTile.Y + dy)); }
        else if (dx != 0) candidates.Add(new Vector2(playerTile.X + dx, playerTile.Y));
        else if (dy != 0) candidates.Add(new Vector2(playerTile.X, playerTile.Y + dy));
        foreach (var candidate in candidates)
        {
            if (candidate.X >= 0 && candidate.Y >= 0 && candidate.X < 16 && candidate.Y < 16)
            {
                if (Game1.currentLocation.isTilePassable(candidate))
                {
                    var standPoint = new Point((int)candidate.X + 1, (int)candidate.Y + 1);
                    Game1.player.controller = new PathFindController(Game1.player, Game1.currentLocation, standPoint, 2, OnArrive);
                    return;
                }
            }
        }
        FaceTarget(task);
    }

    private void OnArrive(Character c, GameLocation location)
    {
        if (_taskIndex < _tasks.Count) { FaceTarget(_tasks[_taskIndex]); ExecuteTask(_tasks[_taskIndex]); }
    }

    private void FaceTarget(FarmTask task)
    {
        var playerTile = Game1.player.TilePoint;
        int dir = 2;
        if (playerTile.Y > task.Y) dir = 0;
        else if (playerTile.Y < task.Y) dir = 2;
        else if (playerTile.X > task.X) dir = 3;
        else if (playerTile.X < task.X) dir = 1;
        Game1.player.Sprite.faceDirection(dir);
    }

    private void ExecuteTask(FarmTask task)
    {
        switch (task.State)
        {
            case FarmTaskState.Hoe: HoeTile(task); break;
            case FarmTaskState.Plant: PlantSeed(task); break;
            case FarmTaskState.Water: WaterTile(task); break;
            case FarmTaskState.Harvest: HarvestCrop(task); break;
        }
    }

    private void HoeTile(FarmTask task)
    {
        var tilePoint = new Vector2(task.X, task.Y);
        var location = Game1.currentLocation;
        if (location == null || !location.isTileHoeDirt(tilePoint)) { _taskIndex++; return; }
        var hoeDirt = GetHoeDirtAt(location, tilePoint);
        if (hoeDirt == null || hoeDirt.state.Value != 0) { _taskIndex++; return; }
        if (_hoeCharges <= 0) { Log("Hoe needs repair!"); StopBot(); return; }
        FaceTarget(task); Game1.player.Halt(); Game1.player.CanMove = false;
        Game1.player.BeginUsingTool(); Game1.player.CanMove = true;
        Log($"Hoe'd ({task.X},{task.Y})"); _taskIndex++; _status = $"hoeing {_taskIndex}/{_tasks.Count}";
    }

    private void PlantSeed(FarmTask task)
    {
        var tilePoint = new Vector2(task.X, task.Y);
        var location = Game1.currentLocation;
        if (location == null || !location.isTileHoeDirt(tilePoint)) { _taskIndex++; return; }
        var targetHoeDirt = GetHoeDirtAt(location, tilePoint);
        if (targetHoeDirt == null || targetHoeDirt.state.Value != 1 || targetHoeDirt.crop != null) { _taskIndex++; return; }
        if (_seedCount <= 0) { Log("No seeds!"); StopBot(); return; }
        FaceTarget(task); Game1.player.Halt(); Game1.player.CanMove = false;
        targetHoeDirt.plant(_seedItemId, Game1.player, false);
        _seedCount--; if (_seedCount <= 0) _seedItemId = "";
        Game1.player.CanMove = true;
        Log($"Planted {_seedItemId} at ({task.X},{task.Y})"); _taskIndex++; _status = $"planting {_taskIndex}/{_tasks.Count}";
    }

    private void WaterTile(FarmTask task)
    {
        var tilePoint = new Vector2(task.X, task.Y);
        var location = Game1.currentLocation;
        bool stillNeedsWater = false;
        if (location != null && location.isTileHoeDirt(tilePoint))
        {
            var hoeDirt = GetHoeDirtAt(location, tilePoint);
            if (hoeDirt != null && hoeDirt.state.Value == 1)
            { var crop = hoeDirt.crop; if (crop != null && !crop.dead.Value && !hoeDirt.isWatered()) stillNeedsWater = true; }
        }
        if (!stillNeedsWater) { _taskIndex++; return; }
        bool hasWC = false; foreach (var item in Game1.player.Items) if (item is WateringCan) { hasWC = true; break; }
        if (!hasWC) { Log("No watering can!"); StopBot(); return; }
        if (_waterLeft <= 0) { RefillWater(); return; }
        FaceTarget(task); Game1.player.Halt(); Game1.player.CanMove = false;
        Game1.player.BeginUsingTool();
        foreach (var item in Game1.player.Items) if (item is WateringCan wc) { _waterLeft = wc.WaterLeft; break; }
        Game1.player.CanMove = true;
        Log($"Watered ({task.X},{task.Y}) — {task.CropItemId}"); _taskIndex++; _status = $"watering {_taskIndex}/{_tasks.Count}";
    }

    private void RefillWater()
    {
        var now = DateTime.Now;
        if (now - _lastWaterRefill < TimeSpan.FromSeconds(3)) return;
        _lastWaterRefill = now;
        var location = Game1.currentLocation;
        if (location == null) return;
        var playerPos = Game1.player.TilePoint;
        Vector2? nearestWater = null; int nearestDist = int.MaxValue;
        var width = location.Map.Layers[0].LayerWidth;
        var height = location.Map.Layers[0].LayerHeight;
        for (int y = 0; y < height; y++)
        {
            for (int x = 0; x < width; x++)
            {
                if (location.CanRefillWateringCanOnTile(x, y))
                {
                    var dist = Math.Abs(x - playerPos.X) + Math.Abs(y - playerPos.Y);
                    if (dist < nearestDist) { nearestDist = dist; nearestWater = new Vector2(x, y); }
                }
            }
        }
        if (nearestWater.HasValue)
        {
            var standPoint = new Point((int)nearestWater.Value.X + 1, (int)nearestWater.Value.Y + 1);
            Game1.player.controller = new PathFindController(Game1.player, Game1.currentLocation, standPoint, 2, OnArriveRefill);
            _status = "refilling water"; Log("Moving to water...");
        }
        else { StopBot(); _status = "no water"; Log("No water source found."); }
    }

    private void OnArriveRefill(Character c, GameLocation location)
    {
        foreach (var item in Game1.player.Items) if (item is WateringCan wc) { wc.WaterLeft = wc.waterCanMax; _waterLeft = wc.waterCanMax; Log("Water refilled."); break; }
        TickBot();
    }

    private void HarvestCrop(FarmTask task)
    {
        var tilePoint = new Vector2(task.X, task.Y);
        var location = Game1.currentLocation;
        HoeDirt? targetHoeDirt = null; bool stillGrown = false;
        if (location != null && location.isTileHoeDirt(tilePoint))
        {
            var hd = GetHoeDirtAt(location, tilePoint);
            if (hd != null && hd.state.Value == 1)
            { var crop = hd.crop; if (crop != null && !crop.dead.Value && crop.fullyGrown.Value) { stillGrown = true; targetHoeDirt = hd; } }
        }
        if (!stillGrown) { _taskIndex++; return; }
        FaceTarget(task); Game1.player.Halt(); Game1.player.CanMove = false;
        Game1.player.BeginUsingTool();
        if (targetHoeDirt?.crop != null && targetHoeDirt.crop.RegrowsAfterHarvest()) { }
        else if (targetHoeDirt?.crop != null) { targetHoeDirt.crop = null; }
        Game1.player.CanMove = true;
        Log($"Harvested {task.CropItemId} at ({task.X},{task.Y})"); _taskIndex++; _status = $"harvesting {_taskIndex}/{_tasks.Count}";
    }

    private void Log(string msg)
    {
        Monitor.Log(msg, LogLevel.Info);
        _log?.WriteLine($"{DateTime.Now:HH:mm:ss} {msg}");
    }

    private enum FarmTaskState { Hoe, Plant, Water, Harvest }

    private class FarmTask
    {
        public FarmTaskState State { get; }
        public int X { get; }
        public int Y { get; }
        public string CropItemId { get; }
        public FarmTask(FarmTaskState state, int x, int y, string cropItemId = "")
        { State = state; X = x; Y = y; CropItemId = cropItemId; }
    }
}





