using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using Microsoft.Xna.Framework;
using StardewModdingAPI;
using StardewModdingAPI.Events;
using StardewValley;
using StardewValley.TerrainFeatures;
using StardewValley.Tools;
using SVObj = StardewValley.Object;

namespace GameCapture;

public class GameCaptureMod : Mod
{
    private string _stateFile;
    private DateTime _lastStateDump;

    public override void Entry(IModHelper helper)
    {
        _stateFile = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            "SMAPI", "Logs", "FarmBot", "game_state.json");

        helper.Events.GameLoop.UpdateTicked += OnUpdateTicked;
        helper.Events.Input.ButtonPressed += OnButtonPressed;
        helper.ConsoleCommands.Add("gamecapture", "GameCapture commands", OnConsoleCommand);
        Monitor.Log("GameCapture mod loaded!", LogLevel.Info);
        DumpStateToFile();
    }

    private void OnButtonPressed(object? sender, ButtonPressedEventArgs e)
    {
        if (!Context.IsWorldReady) return;
        if (e.Button == SButton.F12)
        {
            DumpStateToFile();
            Monitor.Log($"State dumped to game_state.json", LogLevel.Info);
        }
    }

    private void OnUpdateTicked(object? sender, UpdateTickedEventArgs e)
    {
        if (!Context.IsWorldReady || !e.IsOneSecond) return;
        if ((DateTime.Now - _lastStateDump).TotalSeconds >= 5)
        {
            DumpStateToFile();
            _lastStateDump = DateTime.Now;
        }
    }

    private void DumpStateToFile()
    {
        if (Game1.currentLocation == null) return;

        try
        {
            var sb = new StringBuilder();
            sb.AppendLine("{");
            sb.AppendLine($"  \"timestamp\": \"{DateTime.Now:HH:mm:ss.fff}\",");
            sb.AppendLine($"  \"player\": {{");
            sb.AppendLine($"    \"tileX\": {Game1.player.TilePoint.X},");
            sb.AppendLine($"    \"tileY\": {Game1.player.TilePoint.Y},");
            sb.AppendLine($"    \"location\": \"{Game1.currentLocation.Name}\",");
            sb.AppendLine($"    \"stamina\": {Game1.player.Stamina},");
            sb.AppendLine($"    \"maxStamina\": {Game1.player.maxStamina},");
            sb.AppendLine($"    \"gold\": {Game1.player.Money},");

            sb.AppendLine($"    \"inventory\": [");
            var items = new List<string>();
            foreach (var item in Game1.player.Items)
            {
                if (item != null)
                {
                    items.Add($"      {{\"name\": \"{item.Name}\", \"id\": \"{item.ItemId}\", \"stack\": {item.Stack}}}");
                }
            }
            sb.AppendLine(string.Join(",\n", items));
            sb.AppendLine("    ]");
            sb.AppendLine("  },");

            sb.AppendLine("  \"hoeDirt\": {");
            if (Game1.currentLocation is Farm farm)
            {
                int totalHoeDirt = 0;
                int unhoed = 0;
                int tilled = 0;
                int withCrop = 0;
                int growing = 0;
                int ready = 0;
                int dead = 0;
                int unwatered = 0;

                var width = Game1.currentLocation.Map.Layers[0].LayerWidth;
                var height = Game1.currentLocation.Map.Layers[0].LayerHeight;

                for (int y = 0; y < height; y++)
                {
                    for (int x = 0; x < width; x++)
                    {
                        var tile = new Vector2(x, y);
                        var hd = farm.GetHoeDirtAtTile(tile);
                        if (hd != null)
                        {
                            totalHoeDirt++;
                            if (hd.state.Value == 0) unhoed++;
                            else if (hd.state.Value == 1)
                            {
                                tilled++;
                                if (hd.crop != null)
                                {
                                    withCrop++;
                                    var crop = hd.crop;
                                    if (crop.dead.Value) dead++;
                                    else if (crop.fullyGrown.Value) ready++;
                                    else growing++;
                                    if (!hd.isWatered()) unwatered++;
                                }
                            }
                        }
                    }
                }

                sb.AppendLine($"    \"total\": {totalHoeDirt},");
                sb.AppendLine($"    \"unhoed\": {unhoed},");
                sb.AppendLine($"    \"tilled\": {tilled},");
                sb.AppendLine($"    \"withCrop\": {withCrop},");
                sb.AppendLine($"    \"growing\": {growing},");
                sb.AppendLine($"    \"ready\": {ready},");
                sb.AppendLine($"    \"dead\": {dead},");
                sb.AppendLine($"    \"unwatered\": {unwatered},");
                sb.AppendLine($"    \"mapSize\": \"{width}x{height}\"");

                sb.AppendLine("  },");
                sb.AppendLine("  \"farmFields\": [");
                var farmType = typeof(Farm);
                var fields = farmType.GetFields(BindingFlags.Public | BindingFlags.Instance | BindingFlags.NonPublic);
                foreach (var field in fields)
                {
                    var val = field.GetValue(farm);
                    string valStr;
                    if (val == null) valStr = "null";
                    else if (val is System.Collections.IDictionary dict) valStr = $"Dict count={dict.Count}";
                    else if (val is System.Collections.ICollection coll) valStr = $"ICollection count={coll.Count}";
                    else valStr = val.ToString();
                    sb.AppendLine($"    {{\"name\": \"{field.Name}\", \"type\": \"{field.FieldType.Name}\", \"value\": \"{valStr}\"}},");
                }
                sb.AppendLine("  ],");

                // Map tile property inspection
                sb.AppendLine("  \"mapTileProps\": [");
                var map = Game1.currentLocation.Map;
                var layers = map.GetLayers();
                foreach (var layer in layers)
                {
                    sb.AppendLine($"      {{\"layerName\": \"{layer.LayerName}\", \"width\": {layer.LayerWidth}, \"height\": {layer.LayerHeight}},");
                    sb.AppendLine($"      \"first10x10\": [");
                    for (int y = 0; y < Math.Min(10, layer.LayerHeight); y++)
                    {
                        for (int x = 0; x < Math.Min(10, layer.LayerWidth); x++)
                        {
                            var tile = layer.Tiles[x, y];
                            sb.AppendLine($"        {{\"x\": {x}, \"y\": {y}, \"tile\": {tile}, \"properties\": \"{tile.Properties}\"}},");
                        }
                    }
                    sb.AppendLine("      ]},");
                }
                sb.AppendLine("  ]");
            }
            else
            {
                sb.AppendLine("    \"total\": 0,");
                sb.AppendLine("    \"note\": \"Non-Farm location\"");
                sb.AppendLine("  }");
            }
            sb.AppendLine("}");

            File.WriteAllText(_stateFile, sb.ToString());
        }
        catch (Exception ex)
        {
            Monitor.Log($"State dump failed: {ex.Message}", LogLevel.Error);
        }
    }

    private void OnConsoleCommand(string args, object console)
    {
        if (args == "state") DumpStateToFile();
        else Monitor.Log("Commands: state", LogLevel.Info);
    }
}

