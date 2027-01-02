using System;
using System.Diagnostics;
using System.Linq;
using BepInEx;
using HarmonyLib;
using UnityEngine;
using Object = UnityEngine.Object;

/// <summary>Closes the game and starts it again, because mods only change with a new start.</summary>
public static class Restarter
{
    private static bool wanted, mods;

    /// <summary>In a place, the game keeps nothing until the player is back on the map.</summary>
    public static bool LosesProgress { get { return Find("MotherBrain_Ground"); } }

    /// <param name="withMods">Without them, it is the way out after a crash, and then nothing is saved either.</param>
    public static void Restart(bool withMods = true)
    {
        mods = withMods;
        // In a place, the inventory is a second map without a player on it. There is nothing to save there.
        var map = withMods && !LosesProgress ? Find("MotherBrain_Map") : null;
        // The same as the game's own way from the map back to the characters.
        if (map)
        {
            var brain = Traverse.Create(map);
            var place = brain.Field("playerTransform").GetValue<Transform>().position;
            var database = brain.Field("DB");
            database.Field("returnLocation").SetValue(new Vector2(place.x, place.z));
            database.Method("requestSave").GetValue();
        }
        PlayerPrefs.Save();
        wanted = true;
        Application.Quit();
    }

    /// <summary>Starts the next game when this one ends, so that there are never two to play in.</summary>
    public static void WhenQuitting()
    {
        if (!wanted) return;
        var start = new ProcessStartInfo(Paths.ExecutablePath, Join(Environment.GetCommandLineArgs().Skip(1).ToArray())) { UseShellExecute = false, WorkingDirectory = Paths.GameRootPath };
        // BepInEx's loader leaves notes for itself here. With them, the next game would start without mods.
        if (mods) foreach (var name in start.EnvironmentVariables.Keys.Cast<string>().Where(k => k.StartsWith("DOORSTOP_", StringComparison.OrdinalIgnoreCase)).ToArray())
            start.EnvironmentVariables.Remove(name);
        Process.Start(start);
    }

    /// <summary>Puts start options back into one line, those with spaces in quotation marks.</summary>
    public static string Join(string[] options)
    {
        return string.Join(" ", options.Select(o => o == "" || o.Contains(" ") ? "\"" + o + "\"" : o).ToArray());
    }

    private static Object Find(string type)
    {
        return Object.FindObjectOfType(AccessTools.TypeByName(type));
    }
}
