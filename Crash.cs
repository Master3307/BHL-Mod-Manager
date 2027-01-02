using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using BepInEx;
using BepInEx.Bootstrap;
using HarmonyLib;
using UnityEngine;

/// <summary>
/// Notices when the game can't go on by itself, or closed without saying goodbye. The game runs most of its screens in one
/// long routine each, and an error ends such a routine for good: the picture stays, or stays black, and nothing answers.
/// </summary>
public class Crash : MonoBehaviour
{
    public enum Kind { None, Loading, Playing }

    private const int Most = 4000;
    private const string Brain = @"\bMotherBrain_(Ground|Map|FileIO|Merchants)\b";

    private static readonly string Diary = Path.Combine(Paths.CachePath, "BHL last game.log");
    private static StreamWriter diary;
    private static int written;

    private readonly HashSet<string> seen = new HashSet<string>();
    private string last;
    private bool busy;

    /// <summary>Starts the diary of this game. One that is still there belongs to a game that never came to its end.</summary>
    public static Crash Begin(GameObject place)
    {
        var crash = place.AddComponent<Crash>();
        try
        {
            if (File.Exists(Diary)) crash.last = File.ReadAllText(Diary);
            Directory.CreateDirectory(Paths.CachePath);
            diary = new StreamWriter(Diary, false) { AutoFlush = true };
            Note("Game " + Application.version + ", " + SystemInfo.operatingSystem + ", started " + DateTime.Now.ToString("yyyy-MM-dd HH:mm"));
        }
        catch (Exception e)
        {
            // Such as a second game at the same time, or a folder without permission. Then there is just no diary.
            if (!(e is IOException) && !(e is UnauthorizedAccessException)) throw;
            diary = null;
        }
        Application.logMessageReceived += crash.Heard;
        return crash;
    }

    /// <summary>The game ends as it should, so there is nothing to tell next time.</summary>
    public static void End()
    {
        if (diary == null) return;
        try
        {
            diary.Dispose();
            File.Delete(Diary);
        }
        catch (IOException)
        {
            // The next start then asks for nothing. Better than an error while closing.
        }
        diary = null;
    }

    /// <summary>Writes into the diary at once, because after a crash it is too late.</summary>
    public static void Note(string text)
    {
        if (diary == null || written++ > Most) return;
        try
        {
            lock (Diary) diary.WriteLine(text);
        }
        catch (Exception e)
        {
            if (!(e is IOException) && !(e is ObjectDisposedException)) throw;
            diary = null;
        }
    }

    private static string ModList()
    {
        return "Mods: " + string.Join(", ", Chainloader.PluginInfos.Values.Select(p => p.Metadata.Name + " " + p.Metadata.Version).OrderBy(n => n).ToArray());
    }

    private IEnumerator Start()
    {
        Note(ModList());
        if (last == null) yield break;
        while (!Panel.Free() || Panel.Map) yield return null;
        // Not while the picture is still coming out of the black.
        while (Panel.Light().r < 1) yield return null;
        var lines = last.Replace("\r", "").Split('\n');
        CrashPanel.Show("The game closed unexpectedly last time.",
            "Did you close it by force, or did your computer shut down? Then all is well. Otherwise the report can help to find out why.",
            null, Hide("The game closed unexpectedly.\n" + string.Join("\n", lines.Length < 200 ? lines : lines.Take(4).Concat(new[] { "..." }).Concat(lines.Skip(lines.Length - 190)).ToArray()), Environment.UserName), false);
        last = null;
    }

    private void Heard(string text, string places, LogType type)
    {
        if (type != LogType.Exception) return;
        if (seen.Count < 50 && seen.Add(text + places)) Note(text + "\n" + places);
        var kind = What(places);
        if (kind == Kind.None || busy) return;
        busy = true;
        StartCoroutine(Help(kind, text, places));
    }

    /// <summary>Whether an error ended one of the game's long routines, told from the places it went through.</summary>
    public static Kind What(string places)
    {
        foreach (var row in places.Split('\n'))
        {
            if (!Regex.IsMatch(row, Brain)) continue;
            if (Regex.IsMatch(row, @"\b(Awake|Start)\b(?!\$)")) return Kind.Loading;
            if (row.Contains("MoveNext")) return Kind.Playing;
        }
        return Kind.None;
    }

    private IEnumerator Help(Kind kind, string text, string places)
    {
        var scene = Application.loadedLevelName;
        // Long enough for a screen that fades in although something went wrong.
        yield return new WaitForSecondsRealtime(kind == Kind.Loading ? 3 : .7f);
        var dark = kind == Kind.Loading && Dark();
        var culprit = Culprit(places);
        var report = Hide((dark ? "The game got stuck while loading \"" : "An error stopped part of the game in \"") + scene + "\".\nGame " + Application.version + ", " + SystemInfo.operatingSystem + "\n" + ModList()
            + "\n" + (culprit == null ? "" : "Maybe from: " + culprit + "\n") + "\n" + text + "\n" + places + "\nBefore that:\n"
            + string.Join("\n", ManagerPlugin.Log.Lines(false).Reverse().Take(60).Reverse().Select(l => l.ToString()).ToArray()), Environment.UserName);
        var guess = culprit == null ? " The error doesn't say which mod it comes from, or whether it comes from one." : " It probably comes from " + culprit + ".";
        if (dark && scene != "fileIO")
        {
            Time.timeScale = 1;
            // Without the game's own way out, which would save the character as it is now.
            Application.LoadLevel("fileIO");
            while (!Panel.Free() || Panel.Map) yield return null;
            while (Panel.Light().r < 1) yield return null;
            CrashPanel.Show("The game got stuck while loading.", "That is why you are back with your characters. What happened since the last save is lost." + guess
                + " If it happens every time with this character, start without mods and change the armor, or get an older copy back with the Save Editor.", text, report, false);
        }
        else CrashPanel.Show("An error stopped part of the game.", "If nothing answers any more, go back to your characters. What happened since the last save is then lost. If all still works, just close this window." + guess, text, report, scene != "fileIO");
        busy = false;
    }

    // A screen that never came out of the black.
    private static bool Dark()
    {
        var brain = new[] { "MotherBrain_Ground", "MotherBrain_Map", "MotherBrain_FileIO" }.Select(t => FindObjectOfType(AccessTools.TypeByName(t))).FirstOrDefault(b => b);
        return !brain || Panel.Light(brain).r < .1f;
    }

    // The mod whose code is among the places. Names that several mods have say nothing.
    private static string Culprit(string places)
    {
        var mods = Chainloader.PluginInfos.Values.Where(p => p.Instance).ToArray();
        var found = mods.Where(p => AccessTools.GetTypesFromAssembly(p.Instance.GetType().Assembly).Any(t => !t.IsNested && Names(places, t.FullName)
            && mods.Count(m => m.Instance.GetType().Assembly.GetType(t.FullName) != null) == 1)).Select(p => p.Metadata.Name).ToArray();
        return found.Length == 0 ? null : string.Join(" or ", found);
    }

    private static bool Names(string places, string type)
    {
        return Regex.IsMatch(places, @"(^|[\s(])" + Regex.Escape(type) + @"[.+:]", RegexOptions.Multiline);
    }

    /// <summary>Takes the player's name out of folders and everywhere else, because reports get posted in public.</summary>
    public static string Hide(string text, string user)
    {
        text = Regex.Replace(text, @"([\\/](?:Users|home)[\\/])[^\\/\r\n""]+", "$1...", RegexOptions.IgnoreCase);
        return string.IsNullOrEmpty(user) || user.Length < 3 ? text : Regex.Replace(text, @"(?<!\w)" + Regex.Escape(user) + @"(?!\w)", "...", RegexOptions.IgnoreCase);
    }
}

/// <summary>Tells what happened, gives the report and the ways out.</summary>
public class CrashPanel : Panel
{
    private static string heading, about, error, report;
    private static bool leave;

    private string note = "\"Copy report\" copies what happened, so you can paste it to whoever helps you. Nothing is sent by itself.";
    private bool sure;

    public static void Show(string heading, string about, string error, string report, bool leave)
    {
        CrashPanel.heading = heading;
        CrashPanel.about = about;
        CrashPanel.error = error;
        CrashPanel.report = report;
        CrashPanel.leave = leave;
        if (!FindObjectOfType<CrashPanel>()) Toggle<CrashPanel>();
    }

    private void Awake()
    {
        Title = "Something went wrong";
    }

    protected override void Draw()
    {
        Write(new Rect(40, 76, Width - 80, 40), heading, 32, new Color(1, .82f, .3f), TextAnchor.MiddleLeft);
        Write(new Rect(40, 130, Width - 80, 190), about, 24, Color.white, TextAnchor.UpperLeft, true);
        if (error != null) Write(new Rect(40, 330, Width - 80, 70), error, 20, Grey, TextAnchor.UpperLeft, true);

        var wide = (Width - 80 - 20) / 3;
        if (Button(new Rect(40, 430, wide, 60), "Copy report", false, 24))
        {
            GUIUtility.systemCopyBuffer = report;
            note = "Copied. Paste it into a message. Your computer's user name is left out.";
        }
        if (Button(new Rect(50 + wide, 430, wide, 60), sure ? "Really?" : "Start without mods", sure, 24))
        {
            if (sure) Restarter.Restart(false);
            sure = true;
            note = "This once, the game starts without mods. When it saves, hair colors and items from mods are gone from that character. The next normal start has the mods again.";
        }
        if (leave && Button(new Rect(60 + 2 * wide, 430, wide, 60), "Back to the characters", false, 24))
        {
            Close();
            Time.timeScale = 1;
            Application.LoadLevel("fileIO");
        }
        Write(new Rect(50, 560, Width - 100, 120), note, 25, Ink, TextAnchor.MiddleLeft, true);
    }
}
