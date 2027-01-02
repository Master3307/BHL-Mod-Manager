using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using BepInEx;
using BepInEx.Configuration;
using BepInEx.Logging;
using HarmonyLib;

/// <summary>What BepInEx, the mods and the game report, kept for the "Log" tab, and the switch for BepInEx's console.</summary>
public class LogBook : ILogListener
{
    public class Line
    {
        /// <summary>Empty for what was written before the manager started.</summary>
        public string Time = "";
        public string Source, Text;
        public LogLevel Level;

        /// <summary>How often it came in a row.</summary>
        public int Times = 1;

        public bool Problem { get { return (Level & (LogLevel.Fatal | LogLevel.Error | LogLevel.Warning)) != 0; } }

        public override string ToString()
        {
            return (Time == "" ? "" : Time + " ") + "[" + Level + "] " + Source + ": " + Text + (Times > 1 ? " (" + Times + " times)" : "");
        }
    }

    private const int Most = 2000;

    // Mods may write from other threads.
    private readonly List<Line> lines = new List<Line>();

    /// <summary>Goes up with every change.</summary>
    public int Version { get; private set; }

    /// <summary>Starts to listen, and fetches from the log file what was written before.</summary>
    public void Start()
    {
        var disk = Disk;
        if (disk != null)
        {
            disk.LogWriter.Flush();
            try
            {
                using (var file = new StreamReader(new FileStream(Path.Combine(Paths.BepInExRootPath, "LogOutput.log"), FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete)))
                    lines.AddRange(Read(file.ReadToEnd()));
            }
            catch (IOException)
            {
                // Then the list begins now.
            }
        }
        Logger.Listeners.Add(this);
    }

    private static DiskLogListener Disk { get { return Logger.Listeners.OfType<DiskLogListener>().FirstOrDefault(); } }

    /// <summary>Takes a log file apart. A line without a mark belongs to the one before, such as the places of an error.</summary>
    public static List<Line> Read(string text)
    {
        var all = new List<Line>();
        foreach (var row in text.Replace("\r", "").Split('\n'))
        {
            var parts = Regex.Match(row, @"^\[(Fatal|Error|Warning|Message|Info|Debug)\s*:\s*(.*?)\] (.*)$");
            if (parts.Success) all.Add(new Line { Level = (LogLevel)Enum.Parse(typeof(LogLevel), parts.Groups[1].Value), Source = parts.Groups[2].Value, Text = parts.Groups[3].Value });
            else if (all.Count > 0 && row.Trim() != "") all[all.Count - 1].Text += "\n" + row;
        }
        return all;
    }

    /// <summary>
    /// The first line of the error that ended a mod's start, or null. The places below an error name the class of the mod,
    /// either as "at Mod.Awake ()" or without the "at".
    /// </summary>
    public static string Failure(string text, string type)
    {
        var rows = text.Replace("\r", "").Split('\n');
        var place = new Regex(@"^\s*(at )?" + Regex.Escape(type) + @"(\.(Awake|OnEnable|Start) ?\(|\+<Start>)");
        for (var i = 0; i < rows.Length; i++)
        {
            if (!place.IsMatch(rows[i])) continue;
            while (--i >= 0 && rows[i].Trim() != "")
            {
                var error = Regex.Match(rows[i], @"^(\[.*?\] )?([\w.]*Exception\b.*)$");
                if (error.Success) return error.Groups[2].Value;
            }
            return "";
        }
        return null;
    }

    /// <summary>
    /// What the game and the mods reported so far. BepInEx keeps errors of the game to itself until the manager runs, and
    /// errors in the start of a mod count as such. The game's own file has them.
    /// </summary>
    public string Beginning()
    {
        var text = "";
        try
        {
            using (var file = new StreamReader(new FileStream(Path.Combine(UnityEngine.Application.persistentDataPath, "output_log.txt"), FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete)))
                text = file.ReadToEnd();
        }
        catch (IOException)
        {
            // Then only what came after the manager's own start is known.
        }
        return text + "\n\n" + Text(true);
    }

    public void LogEvent(object sender, LogEventArgs e)
    {
        var line = new Line { Time = DateTime.Now.ToString("HH:mm:ss"), Level = e.Level, Source = e.Source.SourceName, Text = (e.Data ?? "").ToString().Trim() };
        var game = e.Source is UnityLogSource;
        if (game) line.Source = "Game";
        // The game talks to itself a lot. Only its problems matter, because errors in mods end up there too.
        if (game && !line.Problem) return;
        lock (lines)
        {
            Version++;
            var last = lines.LastOrDefault();
            if (last != null && last.Level == line.Level && last.Source == line.Source && last.Text == line.Text)
            {
                last.Times++;
                last.Time = line.Time;
                return;
            }
            lines.Add(line);
            Crash.Note(line.ToString());
            if (lines.Count > Most) lines.RemoveAt(0);
        }
        // BepInEx leaves these out of its file unless told otherwise, and then nobody could see why a mod failed.
        var disk = game && (e.Level & (LogLevel.Fatal | LogLevel.Error)) != 0 ? Disk : null;
        if (disk != null && !disk.WriteFromUnityLog) disk.LogWriter.WriteLine(e.ToString());
    }

    public Line[] Lines(bool problems)
    {
        lock (lines) return lines.Where(l => !problems || l.Problem).ToArray();
    }

    public void Dispose()
    {
    }

    // BepInEx keeps its console to itself, so it is only reachable by name.
    private static Traverse Window { get { return Traverse.Create(AccessTools.TypeByName("BepInEx.ConsoleManager")); } }

    /// <summary>Whether BepInEx's console window is open.</summary>
    public static bool Console { get { return Window.Property("ConsoleActive").GetValue<bool>(); } }

    /// <summary>Opens or closes the console now, and at every start from now on.</summary>
    public void ShowConsole(bool on)
    {
        // Closing that window by its cross would end the game without saving.
        Window.Field("ConfigPreventClose").GetValue<ConfigEntry<bool>>().Value = true;
        Window.Field("ConfigConsoleEnabled").GetValue<ConfigEntry<bool>>().Value = on;
        if (Opening || on == Console) return;
        if (!on)
        {
            foreach (var old in Logger.Listeners.OfType<ConsoleLogListener>().ToArray()) Logger.Listeners.Remove(old);
            try
            {
                Window.Method("DetachConsole").GetValue();
            }
            catch (TargetInvocationException)
            {
                // BepInEx closes the window and stumbles over its own stream after that, so the rest of its work is done here.
                var driver = Window.Property("Driver");
                driver.Property("ConsoleOut").SetValue(null);
                driver.Property("ConsoleActive").SetValue(false);
            }
            return;
        }
        Opening = UnityEngine.Application.runInBackground = true;
        // Starting the window takes a moment, so it happens beside the game.
        new Thread(() =>
        {
            try
            {
                Window.Method("CreateConsole").GetValue();
            }
            finally
            {
                opened = true;
            }
        }) { IsBackground = true }.Start();
    }

    /// <summary>Whether the console is on its way.</summary>
    public bool Opening { get; private set; }

    private volatile bool opened;

    /// <summary>Sends everything to the console as soon as it is there. Runs in every frame.</summary>
    public void Update()
    {
        // The game stands still while another window has the keyboard. With the console open both can be watched.
        var beside = Opening || Console;
        if (beside != UnityEngine.Application.runInBackground) UnityEngine.Application.runInBackground = beside;
        if (!opened) return;
        opened = Opening = false;
        if (!Console)
        {
            ManagerPlugin.Me.Say("The console could not be opened");
            return;
        }
        if (!Logger.Listeners.OfType<ConsoleLogListener>().Any()) Logger.Listeners.Add(new ConsoleLogListener());
        var stream = Window.Property("ConsoleStream").GetValue<TextWriter>();
        if (stream != null) stream.WriteLine(Text(false));
    }

    /// <summary>All lines as one text, to send to someone.</summary>
    public string Text(bool problems)
    {
        var text = new StringBuilder();
        foreach (var line in Lines(problems)) text.Append(line).Append("\r\n");
        return text.ToString();
    }
}
