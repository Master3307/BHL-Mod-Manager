using System;
using System.Collections.Generic;
using System.Linq;
using BepInEx;
using BepInEx.Bootstrap;
using BepInEx.Configuration;
using HarmonyLib;
using UnityEngine;

/// <summary>The window: a list of mods on the left, the chosen one on the right.</summary>
public partial class ManagerPanel : Panel
{
    private const float Side = 400;
    private static readonly string[] Tabs = { "My mods", "Get mods", "Keys", "Log", "Menus" };

    private static readonly Color Green = new Color(.55f, .9f, .35f), Gold = new Color(1, .82f, .35f);
    private static Texture2D piece;

    // Kept while the game runs, so the window opens where it was closed.
    private static int tab, chosen, scroll;

    private ManagerPlugin manager;
    private string note;
    private bool sure, busy, others, leave;
    private int othersScroll;

    // The changelog on the right side, while one is open.
    private Changelog changes;
    private List<Shown> changeLines;
    private float changeWidth;
    private int changeScroll;

    private class Shown
    {
        public string Mark = "", Text = "";
        public float Left, MarkWidth, Size = 21;
        public Color Colour = Color.white;
    }

    // The settings page: headings are texts, everything else is a setting.
    private List<object> settings;
    private ConfigFile file;
    private int settingsScroll;
    private ConfigEntryBase hovered, typing, waiting;
    private string typed;
    private readonly List<Behaviour> paused = new List<Behaviour>();
    private int resumeFrame = -1;
    private bool escaped;

    private void Start()
    {
        Title = "Mods";
        manager = ManagerPlugin.Me;
    }

    /// <summary>The button that opens the window.</summary>
    public static void Piece(Rect place)
    {
        if (!piece) piece = Load("button.png");
        GUI.DrawTexture(place, piece);
    }

    /// <summary>One of the pictures inside this mod.</summary>
    public static Texture2D Load(string name)
    {
        var picture = new Texture2D(2, 2, TextureFormat.RGBA32, true) { wrapMode = TextureWrapMode.Clamp };
        using (var stream = typeof(ManagerPanel).Assembly.GetManifestResourceStream(name))
        {
            var data = new byte[stream.Length];
            stream.Read(data, 0, data.Length);
            picture.LoadImage(data);
        }
        return picture;
    }

    protected override void Update()
    {
        if (resumeFrame >= 0 && Time.frameCount > resumeFrame) Resume();
        // The field may have taken Escape already in this frame. Then it isn't there anymore, but the key still is.
        if (escaped)
        {
            escaped = Input.GetKey(KeyCode.Escape);
            return;
        }
        // Escape first leaves a field, then the settings, then the window.
        if (Input.GetKeyDown(KeyCode.Escape) && settings != null)
        {
            if (typing != null) typing = null;
            else if (waiting == null)
            {
                Sound();
                CloseSettings();
            }
            return;
        }
        if (Input.GetKeyDown(KeyCode.Escape) && waiting != null) return;
        if (Input.GetKeyDown(KeyCode.Escape) && (others || changes != null))
        {
            Sound();
            others = false;
            changes = null;
            return;
        }
        base.Update();
    }

    private void OnDisable()
    {
        Resume();
    }

    // While a new key is chosen, no other mod may react to it.
    private void Pause()
    {
        foreach (var plugin in Chainloader.PluginInfos.Values.Select(p => p.Instance).Where(p => p && p.enabled))
        {
            plugin.enabled = false;
            paused.Add(plugin);
        }
    }

    // Without a new key, everything stays as it was.
    private void StopWaiting()
    {
        waiting = null;
        Resume();
    }

    private void Resume()
    {
        foreach (var plugin in paused) plugin.enabled = true;
        paused.Clear();
        resumeFrame = -1;
    }

    protected override void Draw()
    {
        if (settings != null)
        {
            DrawSettings();
            return;
        }
        // The library's menu of menus is a window of its own, which has the manager in it too.
        var menus = manager.Menus;
        for (var i = 0; i < (menus == null ? Tabs.Length - 1 : Tabs.Length); i++)
        {
            if (!Tab(new Rect(170 + i * 124, 4, 120, 36), Tabs[i], i % 3, tab == i) || tab == i) continue;
            StopWaiting();
            if (i == Tabs.Length - 1)
            {
                menus();
                return;
            }
            tab = i;
            read = null;
            follow = true;
            chosen = scroll = 0;
            note = null;
            sure = others = leave = false;
            changes = null;
        }
        if (tab == 0) DrawMine();
        else if (tab == 1) DrawList();
        else if (tab == 2) DrawKeys();
        else DrawLog();
    }

    // The left side. Returns the line under the pointer that was clicked, or -1.
    private void Lines(int count, Action<int, Rect> draw)
    {
        Rows(new Rect(30, 64, Side - 40, 450), count, 75, ref scroll, (i, row) =>
        {
            var place = new Rect(row.x, row.y, row.width, row.height - 7);
            Fill(place, i == chosen ? new Color(.42f, .26f, .11f) : Over(place) ? new Color(.2f, .17f, .13f) : new Color(.12f, .11f, .1f));
            draw(i, place);
            if (!Pressed(place)) return;
            chosen = i;
            sure = others = leave = false;
            changes = null;
            note = null;
        });
        chosen = Mathf.Clamp(chosen, 0, Mathf.Max(0, count - 1));
    }

    private void DrawMine()
    {
        var mods = manager.Mods;
        Lines(mods.Count, (i, row) =>
        {
            Picture(new Rect(row.x + 5, row.y + 5, 58, 58), mods[i].Icon, mods[i].Name);
            Write(new Rect(row.x + 74, row.y + 6, row.width - 82, 32), mods[i].Name, 25, mods[i].IsOn ? Color.white : Grey, TextAnchor.MiddleLeft);
            var state = State(mods[i], manager);
            Write(new Rect(row.x + 74, row.y + 37, row.width - 82, 24), state.Key, 19, state.Value, TextAnchor.MiddleLeft);
        });
        if (mods.Count == 0) return;

        var mod = mods[chosen];
        var about = mod.Details;
        var x = Side + 16;
        var width = Width - x - 34;
        var tested = manager.Untested(mod);
        var problem = manager.Failed.ContainsKey(mod.Guid) && !mod.Changed ? mod.Name + " had an error at the start, so some of it may not work. " + (tested == null ? "The log has the details."
            : "It was tested with game " + tested + ", and you have " + Application.version + ".") : string.Join(" ", manager.Problems.Where(p => p.Key == mod.Guid).Select(p => p.Value).ToArray());
        if (others)
        {
            DrawOthers(mod, x, width);
            return;
        }
        if (changes != null)
        {
            DrawChanges(mod.Name, mod.Version, x, width);
            return;
        }
        Heading(x, width, mod.Icon, mod.Name, "Version " + mod.Version + (string.IsNullOrEmpty(about.author) ? "" : " by " + about.author),
            string.IsNullOrEmpty(about.license) ? "" : "License: " + about.license, mod.Guid,
            Download.Project(about.updates) ?? Download.Project(about.homepage));
        Write(new Rect(x, 200, width, 92), string.IsNullOrEmpty(about.description) ? "This mod doesn't say anything about itself." : about.description, 23, Color.white, TextAnchor.UpperLeft, true);
        Write(new Rect(x, 294, width, 46), Abilities(mod.Findings), 19, mod.Findings.Any(f => f.Danger) ? Red : Grey, TextAnchor.UpperLeft, true);
        var lacks = manager.Lacks(mod);
        var matches = about.worksWith.Length;
        var parts = new[] { mod.Needs.Length > 0 ? (lacks ? "Lacks something it needs" : "Needs " + Count(mod.Needs.Length)) : null, matches > 0 ? "Goes well with " + Count(matches) : null };
        if (parts.Any(p => p != null) && Button(new Rect(x, 344, width, 42), string.Join("  -  ", parts.Where(p => p != null).ToArray()), lacks, 21)) others = true;

        var running = mod.Running;
        var open = running ? running.GetType().GetMethod("OpenMenu", Type.EmptyTypes) : null;
        var third = (width - 20) / 3;
        if (Button(new Rect(x, 392, third, 54), "Settings", false, 23, running && running.Config.Count > 0)) OpenSettings(running.Config);
        if (Button(new Rect(x + third + 10, 392, third, 54), "Open", false, 23, open != null && running != manager))
        {
            Close();
            open.Invoke(running, null);
            return;
        }
        if (Button(new Rect(x + 2 * (third + 10), 392, third, 54), "Website", false, 23, Web(about.homepage))) Application.OpenURL(about.homepage);

        var users = manager.Users(mod);
        var names = string.Join(" and ", users.Select(u => u.Name).ToArray());
        if (Button(new Rect(x, 456, third, 54), mod.IsOn ? "Turn off" : "Turn on", false, 23, running != manager && !busy)) Try(() =>
        {
            if (!mod.IsOn) Run(TurnOn(mod));
            else
            {
                // What can't start without it goes off too, instead of failing at the next start.
                foreach (var one in users) manager.Switch(one);
                manager.Switch(mod);
                note = mod.Name + (!mod.Changed && !users.Any(u => u.Changed) ? " is off, as before." : users.Count > 0 ? " is off from the next start of the game, and so is " + names + ", which needs it." : " is off from the next start of the game.");
            }
        });
        var middle = new Rect(x + third + 10, 456, third, 54);
        if (lacks)
        {
            if (Button(middle, "Get what's missing", true, 23, !busy)) Run(manager.Complete(mod.Guid, say => note = say));
        }
        else if (Button(middle, mod.Update != null ? "Update to " + mod.Update.Version : "No update", mod.Update != null, 23, mod.Update != null && !busy))
            Run(Install(mod.Update.Link, ManagerPlugin.FileName(mod), mod.Update.Fingerprint, mod));
        RemoveButton(new Rect(x + 2 * (third + 10), 456, third, 54), mod);
        var updates = mods.Count(m => m.Update != null);
        var right = new Rect(Width - 330, 588, 280, 60);
        var left = new Rect(Width - 530, 588, 190, 60);
        var again = updates > 0 ? left : right;
        if (manager.Restart) RestartButton(left, updates == 0);
        if (updates > 0 && Button(right, "Update all (" + updates + ")", true, 23, !busy)) Run(manager.UpdateAll(say => note = say));
        if (!(manager.Restart && updates > 0) && Button(again, manager.Looking ? "Looking..." : updates > 0 ? "Look again" : "Look for updates", false, 23, !busy && !manager.Looking)) Run(LookAgain());
        Note(note ?? (problem != "" ? problem : tested != null ? mod.Name + Tested(tested) : manager.Restart ? "Start the game again to see your changes." : "Click a mod to see what it does."), (manager.Restart ? left : again).x - 60);
    }

    private System.Collections.IEnumerator LookAgain()
    {
        note = "Looking for new versions...";
        yield return manager.Ask();
        var found = manager.Mods.Count(m => m.Update != null);
        note = manager.ListNote ?? (found == 0 ? "All your mods are up to date." : found == 1 ? "There is one update." : "There are " + found + " updates.");
    }

    // Asks once more only where something would be lost.
    private void RestartButton(Rect place, bool main)
    {
        if (!Button(place, leave ? "Really restart?" : "Restart", main || leave, 23, !busy)) return;
        if (leave || !Restarter.LosesProgress)
        {
            Restarter.Restart();
            return;
        }
        leave = true;
        note = "What you did in this place is lost, because the game only saves on the map. Click again if you are sure.";
    }

    // Asks once more before it does anything.
    private void RemoveButton(Rect place, Mod mod)
    {
        if (Button(place, sure ? "Really remove?" : "Remove", sure, 23, !busy)) Try(() =>
        {
            if (!sure)
            {
                var users = string.Join(" and ", manager.Users(mod).Select(u => u.Name).ToArray());
                sure = true;
                note = "This removes " + mod.Name + " and its settings." + (users != "" ? " " + users + " can't start without it." : "") + " Click again if you are sure.";
                return;
            }
            sure = false;
            manager.Remove(mod);
            note = mod.Name + (mod.WasOn ? " is gone from the next start of the game." : " is gone.");
        });
    }

    private static string Count(int mods)
    {
        return mods == 1 ? "1 mod" : mods + " mods";
    }

    /// <summary>What a mod needs and what goes well with it. A click leads there.</summary>
    private void DrawOthers(Mod mod, float x, float width)
    {
        Write(new Rect(x, 60, width, 40), mod.Name, 32, Color.white, TextAnchor.MiddleLeft);
        var all = mod.Needs.Concat(mod.Details.worksWith).ToArray();
        Other go = null;
        Rows(new Rect(x, 108, width, 338), all.Length, 84, ref othersScroll, (i, row) =>
        {
            var have = manager.Find(all[i].guid);
            var needed = i < mod.Needs.Length;
            var place = new Rect(row.x, row.y, row.width, row.height - 7);
            Fill(place, Over(place) ? new Color(.2f, .17f, .13f) : new Color(.12f, .11f, .1f));
            Picture(new Rect(place.x + 6, place.y + 6, 64, 64), have == null ? null : have.Icon, have == null ? all[i].name : have.Name);
            Write(new Rect(place.x + 82, place.y + 5, place.width - 90, 32), have == null ? all[i].name : have.Name, 25, Color.white, TextAnchor.MiddleLeft);
            var old = have != null && all[i].Least != null && have.Version < all[i].Least;
            var state = have == null ? (needed ? "Needed, but missing" : "You don't have it") : old ? "Needed in version " + all[i].Least + " or newer" : !have.IsOn ? (needed ? "Needed, but off" : "Off") : needed ? "Needed, and there" : "You have it";
            Write(new Rect(place.x + 82, place.y + 39, place.width - 90, 28), state + (string.IsNullOrEmpty(all[i].about) ? "" : ". " + all[i].about), 19,
                needed && (have == null || old || !have.IsOn) ? Red : have != null && have.IsOn ? Green : Grey, TextAnchor.MiddleLeft);
            if (Pressed(place)) go = all[i];
        });
        if (Button(new Rect(x, 456, 180, 54), "Back", false, 23)) others = false;
        if (manager.Lacks(mod) && Button(new Rect(x + 190, 456, 280, 54), "Get what's missing", true, 23, !busy)) Run(manager.Complete(mod.Guid, say => note = say));
        Note(note ?? "Click a mod to go there.", Width - 80);
        if (go == null) return;

        var here = manager.Mods.FindIndex(m => m.Guid == go.guid);
        var listed = Array.FindIndex(manager.Checked, c => c.guid == go.guid);
        if (here < 0 && listed < 0)
        {
            if (Web(go.link)) Application.OpenURL(go.link);
            return;
        }
        others = false;
        note = null;
        tab = here >= 0 ? 0 : 1;
        chosen = here >= 0 ? here : listed;
        // Six lines fit, so the chosen one is always in view.
        scroll = Mathf.Max(0, chosen - 5);
    }

    /// <summary>What was new in every version, the newest at the top.</summary>
    /// <param name="mine">The version that is installed, or null.</param>
    private void DrawChanges(string name, Version mine, float x, float width)
    {
        Write(new Rect(x, 62, width - 170, 40), name + ": Changelog", 32, Color.white, TextAnchor.MiddleLeft);
        if (changes.Entries == null || changes.Entries.Length == 0) Write(new Rect(x, 114, width, 396), changes.Problem ?? "Loading...", 25, Grey, TextAnchor.MiddleCenter, true);
        else
        {
            // Broken into lines once, not in every frame, and again if the game's window changes its shape.
            if (changeLines == null || changeWidth != width)
            {
                changeWidth = width;
                changeLines = new List<Shown>();
                foreach (var entry in changes.Entries)
                {
                    if (changeLines.Count > 0) changeLines.Add(new Shown());
                    var yours = mine != null && entry.Version == mine.ToString();
                    changeLines.Add(new Shown { Text = "Version " + entry.Version + (entry.Date == "" ? "" : ", " + entry.Date) + (yours ? " (you have this one)" : ""), Colour = Gold });
                    // The bar takes some of the width.
                    foreach (var line in entry.Lines) Break(line, width - 40);
                }
            }
            var place = new Rect(x, 114, width, 396);
            // Lines of text are low, so one step of the wheel is three of them.
            if (Event.current.type == EventType.ScrollWheel && Over(place)) changeScroll += Event.current.delta.y > 0 ? 2 : -2;
            Rows(place, changeLines.Count, 26, ref changeScroll, (i, row) =>
            {
                var line = changeLines[i];
                Write(new Rect(row.x + line.Left - line.MarkWidth, row.y, line.MarkWidth, row.height), line.Mark, line.Size, line.Colour, TextAnchor.MiddleLeft);
                Write(new Rect(row.x + line.Left, row.y, row.width - line.Left, row.height), line.Text, line.Size, line.Colour, TextAnchor.MiddleLeft);
            });
        }
        Note(note ?? "What was new in each version. The newest is at the top.", Width - 80);
        // Up here, a second click too many hits nothing. Further down are "Turn off" and "Remove".
        if (Button(new Rect(x + width - 150, 62, 150, 42), "Back", false, 21)) changes = null;
    }

    // One line of the changelog, as the lines it takes up in the window.
    private void Break(Markdown.Line line, float width)
    {
        var heading = line.Kind == Markdown.Kind.Heading;
        var size = heading ? 24 : line.Kind == Markdown.Kind.Code ? 19 : 21;
        // Somebody may nest a list deeper than there is room.
        var left = Mathf.Min(line.Depth, 8) * 22f;
        // The spaces in front of code mean something, but breaking a text into lines loses them.
        if (line.Kind == Markdown.Kind.Code) left += Mathf.Min(line.Text.Length - line.Text.TrimStart().Length, 24) * 7;
        var mark = Long(line.Mark, size);
        foreach (var text in Lines(line.Text, size, width - left - mark))
        {
            changeLines.Add(new Shown
            {
                Mark = line.Mark, Text = text, Left = left + mark, MarkWidth = mark, Size = size,
                Colour = heading ? new Color(1, .93f, .75f) : line.Kind == Markdown.Kind.Text ? Color.white : line.Kind == Markdown.Kind.Quote ? new Color(.75f, .74f, .7f) : new Color(.72f, .85f, .95f)
            });
            line = new Markdown.Line { Kind = line.Kind };
        }
    }

    private System.Collections.IEnumerator TurnOn(Mod mod)
    {
        Try(() => manager.Switch(mod));
        if (mod.IsOn) yield return manager.Complete(mod.Guid, say => note = say);
    }

    // Installs a mod and then what it needs.
    private System.Collections.IEnumerator Install(string link, string file, string fingerprint, Mod installed)
    {
        var before = manager.Mods.ToDictionary(m => m.Path, m => m.Version);
        yield return manager.Fetch(link, file, fingerprint, installed, say => note = say);
        var fresh = manager.Mods.FirstOrDefault(m => !before.ContainsKey(m.Path) || before[m.Path] != m.Version);
        if (fresh != null) yield return manager.Complete(fresh.Guid, say => note = say);
    }

    private void DrawList()
    {
        var list = manager.Checked;
        Lines(list.Length, (i, row) =>
        {
            var have = manager.Mods.FirstOrDefault(m => m.Guid == list[i].guid);
            Icon(new Rect(row.x + 5, row.y + 5, 58, 58), have, list[i]);
            Write(new Rect(row.x + 74, row.y + 6, row.width - 82, 32), list[i].name, 25, Color.white, TextAnchor.MiddleLeft);
            var untested = have == null && ManagerPlugin.Other(list[i].game) != null;
            Write(new Rect(row.x + 74, row.y + 37, row.width - 82, 24), untested ? "Not tested with game " + Application.version : have == null ? "by " + list[i].author : "You have it", 19, untested ? Gold : have == null ? Grey : Green, TextAnchor.MiddleLeft);
        });
        if (list.Length == 0) Write(new Rect(30, 64, Width - 60, 450), manager.ListNote ?? "No mods yet.", 27, Grey, TextAnchor.MiddleCenter);
        else if (changes != null)
        {
            var have = manager.Mods.FirstOrDefault(m => m.Guid == list[chosen].guid);
            DrawChanges(list[chosen].name, have == null ? null : have.Version, Side + 16, Width - Side - 50);
            return;
        }
        else
        {
            var entry = list[chosen];
            var have = manager.Mods.FirstOrDefault(m => m.Guid == entry.guid);
            var x = Side + 16;
            var width = Width - x - 34;
            Heading(x, width, null, entry.name, "Version " + entry.version + " by " + entry.author, entry.needs.Length == 0 ? "Checked" : "Checked. Needs " + string.Join(", ", entry.needs), entry.guid, Download.Project(entry.link));
            Icon(new Rect(x, 66, 124, 124), have, entry);
            // The picture keeps its place while it loads, so the text never moves.
            var wide = entry.picture == null ? 0 : Mathf.Min(width * .46f, 400);
            Write(new Rect(x, 204, width - wide - (wide > 0 ? 16 : 0), 240), entry.description, 23, Color.white, TextAnchor.UpperLeft, true);
            if (wide > 0)
            {
                var place = new Rect(x + width - wide, 208, wide, wide * 9 / 16);
                Fill(place, new Color(.12f, .11f, .1f));
                FadeIn(place, manager.Picture(entry.picture));
            }
            var half = (width - 10) / 2;
            if (have != null) RemoveButton(new Rect(x, 456, half, 54), have);
            else if (Button(new Rect(x, 456, half, 54), "Install", false, 23, !busy))
                Run(Install(entry.download, entry.download.Substring(entry.download.LastIndexOf('/') + 1), entry.sha256, null));
            if (Button(new Rect(x + half + 10, 456, half, 54), "Website", false, 23, Web(entry.link))) Application.OpenURL(entry.link);
        }

        var link = GUIUtility.systemCopyBuffer;
        var usable = Download.Project(link) != null;
        if (Button(new Rect(Width - 330, 550, 280, 56), manager.Looking ? "Looking..." : "Look for new mods", false, 23, !busy && !manager.Looking)) Run(LookForMods());
        if (Button(new Rect(Width - 330, 616, 280, 56), "Add from copied link", false, 23, usable && !busy)) Run(FromLink(link));
        var tested = list.Length > 0 ? ManagerPlugin.Other(list[chosen].game) : null;
        Note(note ?? (tested != null ? list[chosen].name + Tested(tested) : null) ?? "Other mods: copy the link of their GitHub page, then click the lower button. Only add mods from people you trust. The check finds common tricks, but not everything.", Width - 390);
    }

    private System.Collections.IEnumerator LookForMods()
    {
        note = "Looking for new mods...";
        var before = manager.Checked.Select(c => c.guid).ToArray();
        yield return manager.Ask();
        // New ones come in between, so the chosen mod may have another place now.
        if (chosen < before.Length) chosen = Mathf.Max(0, Array.FindIndex(manager.Checked, c => c.guid == before[chosen]));
        var fresh = manager.Checked.Where(c => !before.Contains(c.guid)).Select(c => c.name).ToArray();
        note = manager.ListNote ?? (fresh.Length == 0 ? "Nothing new on the list. A very new mod can take a few minutes to show up." : "New on the list: " + string.Join(", ", fresh) + ".");
    }

    private System.Collections.IEnumerator FromLink(string link)
    {
        note = "Loading...";
        Release found = null;
        yield return Download.Newest(link, null, (release, wrong) =>
        {
            found = release;
            note = wrong;
        });
        if (found == null) yield break;
        var same = manager.Mods.FirstOrDefault(m => ManagerPlugin.FileName(m) == found.File);
        yield return Install(found.Link, found.File, found.Fingerprint, same);
    }

    // The plugin runs it, so it also ends well if the window is closed meanwhile.
    private void Run(System.Collections.IEnumerator work)
    {
        manager.StartCoroutine(Busy(work));
    }

    private System.Collections.IEnumerator Busy(System.Collections.IEnumerator work)
    {
        busy = true;
        yield return work;
        busy = false;
    }

    private void Try(Action change)
    {
        try
        {
            change();
        }
        catch (Exception e)
        {
            if (!(e is System.IO.IOException) && !(e is UnauthorizedAccessException)) throw;
            note = "The file can't be changed. Is it open somewhere else?";
        }
    }

    private void Heading(float x, float width, Texture2D icon, string name, string second, string third, string guid, string project)
    {
        Picture(new Rect(x, 66, 124, 124), icon, name);
        Write(new Rect(x + 140, 68, width - 140, 46), name, 36, Color.white, TextAnchor.MiddleLeft);
        Write(new Rect(x + 140, 116, width - 140, 30), second, 22, Gold, TextAnchor.MiddleLeft);
        Write(new Rect(x + 140, 145, width - 300, 26), third, 20, Grey, TextAnchor.MiddleLeft);
        // Whoever makes mods needs it, to name this one as a dependency.
        Write(new Rect(x + 140, 169, width - 300, 22), guid, 16, Grey, TextAnchor.MiddleLeft);
        if (project == null || !Button(new Rect(x + width - 150, 146, 150, 44), "Changelog", false, 21)) return;
        changes = manager.Changes(project);
        changeLines = null;
        changeScroll = 0;
        sure = false;
        note = null;
    }

    // The icon of a mod on the list: from the mod itself if it is there, otherwise from beside the list.
    private void Icon(Rect place, Mod have, Listed entry)
    {
        var loaded = entry.icon == null || have != null && have.Icon ? null : manager.Picture(entry.icon);
        if (loaded == null || loaded.Since >= 0 && !loaded.Texture)
        {
            Picture(place, have == null ? null : have.Icon, entry.name);
            return;
        }
        Fill(place, new Color(.12f, .11f, .1f));
        FadeIn(place, loaded);
    }

    private static void FadeIn(Rect place, Loaded picture)
    {
        if (!picture.Texture) return;
        var before = GUI.color;
        GUI.color = new Color(before.r, before.g, before.b, before.a * Mathf.Clamp01((Time.unscaledTime - picture.Since) / .15f));
        GUI.DrawTexture(place, picture.Texture);
        GUI.color = before;
    }

    // Mods without a picture get a slot with their first letter, always in the same colour.
    private static void Picture(Rect place, Texture2D icon, string name)
    {
        if (icon)
        {
            GUI.DrawTexture(place, icon);
            return;
        }
        var title = name.StartsWith("BHL ") && name.Length > 4 ? name.Substring(4) : name;
        Slot(place, null);
        Fill(Inset(place, place.width * .1f), Color.HSVToRGB(title.Sum(c => c) * .137f % 1, .55f, .42f));
        Write(place, title.Substring(0, Mathf.Min(1, title.Length)).ToUpperInvariant(), place.height * .62f, new Color(1, .95f, .82f), TextAnchor.MiddleCenter);
    }

    private static string Tested(string game)
    {
        return " was tested with game " + game + ", and you have " + Application.version + ". It may still work.";
    }

    private static KeyValuePair<string, Color> State(Mod mod, ManagerPlugin manager)
    {
        if (mod.Changed) return new KeyValuePair<string, Color>("Changes after a restart", Gold);
        if (mod.IsOn && manager.Lacks(mod)) return new KeyValuePair<string, Color>("Needs another mod", Red);
        if (mod.IsOn && manager.Problems.Any(p => p.Key == mod.Guid)) return new KeyValuePair<string, Color>("Clashes with something", Red);
        if (mod.IsOn && manager.Failed.ContainsKey(mod.Guid)) return new KeyValuePair<string, Color>(manager.Untested(mod) != null ? "Fails in game " + Application.version : "Had an error at the start", Red);
        if (mod.Update != null) return new KeyValuePair<string, Color>("Update available", Gold);
        if (!mod.IsOn) return new KeyValuePair<string, Color>("Off", Grey);
        if (mod.Running && manager.Untested(mod) != null) return new KeyValuePair<string, Color>("Not tested with game " + Application.version, Gold);
        return mod.Running ? new KeyValuePair<string, Color>("On", Green) : new KeyValuePair<string, Color>("Did not start", Red);
    }

    private static string Abilities(List<Safety.Finding> findings)
    {
        return findings.Count == 0 ? "Only changes the game itself." : "This mod can " + string.Join(", ", findings.Select(f => f.Text).ToArray()) + ".";
    }

    private static bool Web(string link)
    {
        return link != null && link.StartsWith("https://");
    }

    private void Note(string text, float width)
    {
        Write(new Rect(40, 548, width, 140), text, 26, Ink, TextAnchor.MiddleLeft, true);
    }

    private void OpenSettings(ConfigFile config)
    {
        file = config;
        settingsScroll = 0;
        hovered = typing = waiting = null;
        note = null;
        var sections = config.Keys.GroupBy(k => k.Section).ToArray();
        settings = new List<object>();
        foreach (var section in sections)
        {
            if (sections.Length > 1) settings.Add(section.Key);
            foreach (var setting in section) settings.Add(config[setting]);
        }
    }

    // Another key can solve a clash or make a new one.
    private void CloseSettings()
    {
        StopWaiting();
        settings = null;
        note = null;
        manager.FindProblems();
    }

    private void DrawSettings()
    {
        Write(new Rect(170, 4, Width - 260, 36), manager.Mods[chosen].Name, 26, Gold, TextAnchor.MiddleLeft);
        TakeKeys();
        Rows(new Rect(34, 66, Width - 68, 448), settings.Count, 64, ref settingsScroll, (i, row) =>
        {
            var setting = settings[i] as ConfigEntryBase;
            if (setting == null)
            {
                Write(row, (string)settings[i], 25, Gold, TextAnchor.LowerLeft);
                return;
            }
            var place = new Rect(row.x, row.y + 3, row.width, row.height - 6);
            Fill(place, Over(place) ? new Color(.2f, .17f, .13f) : new Color(.12f, .11f, .1f));
            if (Over(place) && Event.current.type == EventType.Repaint) hovered = setting;
            Write(new Rect(place.x + 14, place.y, place.width * .5f - 14, place.height), setting.Definition.Key, 25, Color.white, TextAnchor.MiddleLeft);
            Control(new Rect(place.x + place.width * .52f, place.y + 6, place.width * .48f - 12, place.height - 12), setting);
        });

        Note(note ?? (hovered == null ? "Point at a setting to read what it does." : hovered.Description.Description), Width - 390);
        if (Button(new Rect(Width - 330, 556, 280, 56), "Back", false, 24)) CloseSettings();
        if (!Button(new Rect(Width - 330, 624, 280, 56), sure ? "Really reset all?" : "Reset all", sure, 24)) return;
        if (sure)
            foreach (var setting in file.Keys.ToArray()) file[setting].BoxedValue = file[setting].DefaultValue;
        sure = !sure;
        note = sure ? "This sets everything on this page back to how it was at first. Click again if you are sure." : "Everything is back to how it was at first.";
    }

    /// <summary>Draws the right control for a setting, going by its type.</summary>
    private void Control(Rect place, ConfigEntryBase setting)
    {
        var type = setting.SettingType;
        var limits = setting.Description.AcceptableValues;
        if (type == typeof(bool))
        {
            if (Button(place, (bool)setting.BoxedValue ? "On" : "Off", (bool)setting.BoxedValue, 24)) setting.BoxedValue = !(bool)setting.BoxedValue;
        }
        else if (IsKey(setting))
        {
            if (!Button(place, waiting == setting ? "Press a key" : Shortcut(setting).MainKey == KeyCode.None ? "No key" : setting.GetSerializedValue(), waiting == setting, 24)) return;
            typing = null;
            if (waiting == null) Pause();
            waiting = setting;
        }
        else if (limits != null && limits.GetType().GetGenericTypeDefinition() == typeof(AcceptableValueRange<>)) Slider(place, setting, limits);
        else if (type.IsEnum || limits != null && limits.GetType().GetGenericTypeDefinition() == typeof(AcceptableValueList<>))
        {
            var all = (type.IsEnum ? Enum.GetValues(type) : (Array)AccessTools.Property(limits.GetType(), "AcceptableValues").GetValue(limits, null)).Cast<object>().ToList();
            var step = Arrows(place);
            if (step != 0) setting.BoxedValue = all[(all.IndexOf(setting.BoxedValue) + step + all.Count) % all.Count];
            Write(new Rect(place.x + 60, place.y, place.width - 120, place.height), setting.GetSerializedValue(), 24, Color.white, TextAnchor.MiddleCenter);
        }
        else
        {
            var text = typing == setting ? typed + (Time.unscaledTime % 1 < .5f ? "_" : " ") : setting.GetSerializedValue();
            if (Button(place, text, typing == setting, 24) && typing != setting)
            {
                Finish();
                typing = setting;
                typed = setting.GetSerializedValue();
                note = "Type the new value, then press Enter.";
            }
        }
    }

    private static int Arrows(Rect place)
    {
        var step = 0;
        if (Button(new Rect(place.x, place.y, 50, place.height), "<", false, 28)) step = -1;
        if (Button(new Rect(place.xMax - 50, place.y, 50, place.height), ">", false, 28)) step = 1;
        return step;
    }

    private void Slider(Rect place, ConfigEntryBase setting, AcceptableValueBase limits)
    {
        var range = Traverse.Create(limits);
        float least = Convert.ToSingle(range.Property("MinValue").GetValue()), most = Convert.ToSingle(range.Property("MaxValue").GetValue());
        var now = Convert.ToSingle(setting.BoxedValue);
        var step = Step(least, most, setting.SettingType != typeof(float) && setting.SettingType != typeof(double));

        var arrows = Arrows(place);
        var track = new Rect(place.x + 70, place.y + place.height / 2 + 9, place.width - 140, 6);
        var touch = new Rect(track.x - 10, place.y, track.width + 20, place.height);
        var wanted = now + arrows * step;
        if (Event.current.type == EventType.MouseDown && Over(touch) || Event.current.type == EventType.MouseDrag && dragged == setting)
        {
            dragged = setting;
            wanted = Mathf.Lerp(least, most, (Event.current.mousePosition.x - track.x) / track.width);
            Event.current.Use();
        }
        if (Event.current.rawType == EventType.MouseUp) dragged = null;
        if (wanted != now)
        {
            // Steps count from zero, so the numbers stay round. The ends can always be reached.
            var next = Mathf.Clamp((float)Math.Round(Math.Round(wanted / step) * step, 3), least, most);
            if (next != now) setting.BoxedValue = Convert.ChangeType(next, setting.SettingType);
        }

        Write(new Rect(track.x, place.y - 2, track.width, 30), setting.GetSerializedValue(), 23, Color.white, TextAnchor.MiddleCenter);
        Fill(track, new Color(.35f, .3f, .22f));
        var at = track.x + track.width * Mathf.InverseLerp(least, most, now);
        Fill(new Rect(track.x, track.y, at - track.x, track.height), Gold);
        Fill(new Rect(at - 5, track.y - 6, 10, 18), Color.white);
    }

    private ConfigEntryBase dragged;

    /// <summary>A round step, so that a slider has at most about a hundred of them.</summary>
    public static float Step(float least, float most, bool whole)
    {
        var exact = (most - least) / 100;
        var ten = Mathf.Pow(10, Mathf.Floor(Mathf.Log10(exact)));
        var step = new[] { 1f, 2f, 5f, 10f }.First(s => s * ten >= exact * .999f) * ten;
        return whole ? Mathf.Max(1, Mathf.Round(step)) : step;
    }

    private void TakeKeys()
    {
        var now = Event.current;
        if (now.type != EventType.KeyDown) return;
        if (waiting != null && now.keyCode != KeyCode.None)
        {
            var key = now.keyCode == KeyCode.Backspace ? KeyCode.None : now.keyCode;
            if (key != KeyCode.Escape) waiting.BoxedValue = waiting.SettingType == typeof(KeyCode) ? key : (object)new KeyboardShortcut(key);
            escaped = key == KeyCode.Escape;
            waiting = null;
            manager.FindProblems();
            resumeFrame = Time.frameCount;
            now.Use();
        }
        if (typing == null) return;
        if (now.keyCode == KeyCode.Return || now.keyCode == KeyCode.KeypadEnter) Finish();
        else if (now.keyCode == KeyCode.Backspace) typed = typed.Substring(0, Mathf.Max(0, typed.Length - 1));
        else if (now.control && now.keyCode == KeyCode.V) typed += GUIUtility.systemCopyBuffer.Split('\n')[0].Trim();
        else if (now.character >= ' ' && !now.control) typed += now.character;
        now.Use();
    }

    private void Finish()
    {
        if (typing == null) return;
        note = null;
        try
        {
            typing.BoxedValue = TomlTypeConverter.ConvertToValue(typed, typing.SettingType);
        }
        catch (Exception)
        {
            // Whatever the setting's type makes of a wrong text, the old value stays.
            note = "This doesn't fit here, so nothing was changed.";
        }
        typing = null;
    }
}
