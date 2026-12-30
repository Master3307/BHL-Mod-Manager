using System.Collections.Generic;
using System.Linq;
using BepInEx.Bootstrap;
using BepInEx.Configuration;
using UnityEngine;

/// <summary>The tabs "Keys" and "Log" of the window.</summary>
public partial class ManagerPanel
{
    private class Key
    {
        public string Mod, Guid;
        public ConfigEntryBase Setting;
    }

    // In the keys tab.
    private List<Key> keys;
    private int keyScroll;

    // In the log tab. The last line stays in view until someone scrolls up.
    private const int LogRows = 14;
    private static bool problems;
    private LogBook.Line[] lines;
    private LogBook.Line read;
    private int logScroll, seen = -1;
    private bool follow = true;

    private void DrawKeys()
    {
        if (keys == null)
            keys = Chainloader.PluginInfos.Values.Where(p => p.Instance).OrderBy(p => p.Metadata.Name)
                .SelectMany(p => p.Instance.Config.Keys.Select(k => p.Instance.Config[k]).Where(IsKey).Select(s => new Key { Mod = p.Metadata.Name.StartsWith("BHL ") ? p.Metadata.Name.Substring(4) : p.Metadata.Name, Guid = p.Metadata.GUID, Setting = s })).ToList();
        TakeKeys();
        if (Event.current.type == EventType.Repaint) hovered = null;
        Rows(new Rect(34, 66, Width - 68, 448), keys.Count, 64, ref keyScroll, (i, row) =>
        {
            var key = keys[i];
            var place = new Rect(row.x, row.y + 3, row.width, row.height - 6);
            Fill(place, Over(place) ? new Color(.2f, .17f, .13f) : new Color(.12f, .11f, .1f));
            if (Over(place) && Event.current.type == EventType.Repaint) hovered = key.Setting;
            var name = key.Setting.Definition.Key;
            Write(new Rect(place.x + 14, place.y, place.width * .4f - 14, place.height), name == "Key" ? key.Mod : key.Mod + ": " + name, 25, Color.white, TextAnchor.MiddleLeft);
            Write(new Rect(place.x + place.width * .41f, place.y, place.width * .25f, place.height), Clash(key), 19, Red, TextAnchor.MiddleLeft);
            Control(new Rect(place.x + place.width * .68f, place.y + 6, place.width * .32f - 12, place.height - 12), key.Setting);
        });
        if (keys.Count == 0) Write(new Rect(60, 64, Width - 120, 450), "None of your mods uses a key.", 27, Grey, TextAnchor.MiddleCenter);
        Note(waiting != null ? "Press the new key. Backspace takes the key away, Escape leaves it as it was."
            : note ?? (hovered == null ? "Click a key to change it. It counts at once." : hovered.Description.Description), Width - 390);
        if (!Button(new Rect(Width - 330, 590, 280, 56), sure ? "Really reset all?" : "Reset all keys", sure, 24, keys.Count > 0)) return;
        StopWaiting();
        if (sure)
        {
            foreach (var key in keys) key.Setting.BoxedValue = key.Setting.DefaultValue;
            manager.FindProblems();
        }
        sure = !sure;
        note = sure ? "This gives every mod the key it had at first. Click again if you are sure." : "Every mod has the key it had at first.";
    }

    private static bool IsKey(ConfigEntryBase setting)
    {
        return setting.SettingType == typeof(KeyCode) || setting.SettingType == typeof(KeyboardShortcut);
    }

    /// <summary>Who else uses this key, or an empty text.</summary>
    private string Clash(Key key)
    {
        var mine = Shortcut(key.Setting);
        if (mine.MainKey == KeyCode.None) return "";
        var others = keys.Where(k => k != key && Shortcut(k.Setting).Equals(mine)).Select(k => k.Mod).Distinct().ToArray();
        return others.Length > 0 ? "Also: " + string.Join(", ", others) : !mine.Modifiers.Any() && GameUses(mine.MainKey) ? "Also: the game" : "";
    }

    private static KeyboardShortcut Shortcut(ConfigEntryBase setting)
    {
        return setting.BoxedValue is KeyCode ? new KeyboardShortcut((KeyCode)setting.BoxedValue) : (KeyboardShortcut)setting.BoxedValue;
    }

    /// <summary>Whether the game itself listens to a key: skills, its menus, Escape and Enter.</summary>
    public static bool GameUses(KeyCode key)
    {
        return key >= KeyCode.Alpha1 && key <= KeyCode.Alpha9 || key == KeyCode.Escape || key == KeyCode.Return || "qtiaskcl;".Contains(((char)key).ToString());
    }

    private void DrawLog()
    {
        var log = ManagerPlugin.Log;
        if (seen != log.Version)
        {
            seen = log.Version;
            lines = log.Lines(problems);
        }
        if (follow) logScroll = lines.Length;
        Rows(new Rect(34, 66, Width - 68, LogRows * 32), lines.Length, 32, ref logScroll, (i, row) =>
        {
            var line = lines[i];
            if (line == read || Over(row)) Fill(row, line == read ? new Color(.42f, .26f, .11f) : new Color(.2f, .17f, .13f));
            Write(new Rect(row.x + 6, row.y, 74, row.height), line.Time, 18, Grey, TextAnchor.MiddleLeft);
            Write(new Rect(row.x + 88, row.y, 170, row.height), line.Source, 19, Gold, TextAnchor.MiddleLeft);
            var bad = line.Problem;
            // Only as many letters as fit. The parchment shows the rest.
            var text = line.Text.Split('\n')[0] + (line.Times > 1 ? " (" + line.Times + " times)" : "");
            var fit = (int)((row.width - 280) / 8.5f);
            Write(new Rect(row.x + 270, row.y, row.width - 276, row.height), text.Length > fit ? text.Substring(0, fit - 3) + "..." : text, 19,
                !bad ? Color.white : line.Level == BepInEx.Logging.LogLevel.Warning ? new Color(1, .65f, .25f) : Red, TextAnchor.MiddleLeft);
            if (Pressed(row)) read = read == line ? null : line;
        });
        follow = logScroll >= lines.Length - LogRows;
        if (lines.Length == 0) Write(new Rect(60, 64, Width - 120, 450), problems ? "No problems. All is well." : "Nothing yet.", 27, Grey, TextAnchor.MiddleCenter);

        Write(new Rect(40, 540, Width - 390, 160), read != null ? read.Source + ": " + read.Text : note ?? "What your mods did, the newest at the bottom. Click a line to read all of it.", read != null ? 21 : 26, Ink, TextAnchor.MiddleLeft, true);
        if (Button(new Rect(Width - 330, 532, 280, 48), "Only problems: " + (problems ? "On" : "Off"), problems, 23))
        {
            problems = !problems;
            seen = -1;
            follow = true;
            read = null;
        }
        if (Button(new Rect(Width - 330, 586, 280, 48), "Copy all", false, 23, lines.Length > 0))
        {
            GUIUtility.systemCopyBuffer = log.Text(problems);
            read = null;
            note = "Copied. Paste it wherever someone helps you. It can name folders on your computer.";
        }
        var console = LogBook.Console || log.Opening;
        if (!Button(new Rect(Width - 330, 640, 280, 48), "Console window: " + (console ? "On" : "Off"), console, 23, !log.Opening)) return;
        log.ShowConsole(!console);
        read = null;
        note = console ? "The console stays closed from now on." : "The console is open beside the game, and will be at every start until you turn it off here.";
    }
}
