using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using BepInEx;
using BepInEx.Bootstrap;
using BepInEx.Configuration;
using HarmonyLib;
using UnityEngine;

/// <summary>A picture from the internet.</summary>
public class Loaded
{
    /// <summary>Null while it loads, and for good if that failed.</summary>
    public Texture2D Texture;

    /// <summary>When loading ended, or -1.</summary>
    public float Since = -1;
}

/// <summary>Shows, updates, switches and removes mods inside the game.</summary>
[BepInPlugin("de.mrkoby07.bhl.modmanager", "BHL Mod Manager", "0.2.1")]
public class ManagerPlugin : BaseUnityPlugin
{
    // The list of mods is a project of its own, so new mods show up without a new version of the manager.
    private const string ListFolder = "https://raw.githubusercontent.com/Master3307/BHL-Mod-List/master/";

    public static ManagerPlugin Me;

    public List<Mod> Mods;
    public Listed[] Checked = new Listed[0];

    /// <summary>What the checked list has to say instead of mods, or null.</summary>
    public string ListNote = "Loading...";

    /// <summary>A mod was switched, updated, added or removed, which counts from the next start.</summary>
    public bool Restart;

    /// <summary>What the library found out about mods that get in each other's way, as GUID and text.</summary>
    public List<KeyValuePair<string, string>> Problems = new List<KeyValuePair<string, string>>();

    public ConfigEntry<bool> Look;

    private readonly Dictionary<string, Loaded> pictures = new Dictionary<string, Loaded>();
    private ConfigEntry<KeyCode> key;
    private ConfigEntry<bool> button;
    private bool asked;

    private void Awake()
    {
        Me = this;
        key = Config.Bind("General", "Key", KeyCode.F1, "Opens and closes the mod manager.");
        button = Config.Bind("General", "Show the button", true, "The puzzle piece on the map and beside your characters.");
        Look = Config.Bind("Updates", "Look for updates", true, "Asks GitHub for new versions when you open the manager for the first time after a start. Nothing is installed by itself.");

        Mod.CleanUp(Paths.PluginPath);
        var harmony = new Harmony(Info.Metadata.GUID);
        Panel.Install(harmony);
        foreach (var type in new[] { "MotherBrain_Map", "MotherBrain_FileIO" })
            harmony.Patch(AccessTools.Method(type + ":Update"), prefix: new HarmonyMethod(typeof(ManagerPlugin), nameof(BeforeUpdate)));
    }

    private void Update()
    {
        if (Input.GetKeyDown(key.Value)) OpenMenu();
    }

    public void OpenMenu()
    {
        if (Mods == null) Mods = Mod.All(Paths.PluginPath);
        FindProblems();
        Panel.Toggle<ManagerPanel>();
        if (asked || !Look.Value) return;
        asked = true;
        StartCoroutine(Ask());
    }

    /// <summary>Asks the library, if it is there. The manager also works without it.</summary>
    public void FindProblems()
    {
        PluginInfo library;
        if (!Chainloader.PluginInfos.TryGetValue("de.mrkoby07.bhl.library", out library) || !library.Instance) return;
        var type = library.Instance.GetType().Assembly.GetType("BattleheartMods.Library");
        var ask = type == null ? null : type.GetMethod("Problems", Type.EmptyTypes);
        if (ask != null) Problems = ask.Invoke(null, null) as List<KeyValuePair<string, string>> ?? Problems;
    }

    public Mod Find(string guid)
    {
        return Mods.FirstOrDefault(m => m.Guid == guid);
    }

    /// <summary>Whether something this mod needs isn't there, is too old or is switched off.</summary>
    public bool Lacks(Mod mod)
    {
        return mod.Needs.Any(n => !Good(n) || !Find(n.guid).IsOn);
    }

    private bool Good(Other need)
    {
        var have = Find(need.guid);
        return have != null && (need.Least == null || have.Version >= need.Least);
    }

    /// <summary>The mods that are on and can't do without this one, also by way of others.</summary>
    public List<Mod> Users(Mod mod)
    {
        var users = new List<Mod>();
        var look = new Queue<Mod>(new[] { mod });
        while (look.Count > 0)
        {
            var one = look.Dequeue();
            foreach (var user in Mods.Where(m => m.IsOn && m != mod && !users.Contains(m) && m.Needs.Any(n => n.guid == one.Guid)))
            {
                users.Add(user);
                look.Enqueue(user);
            }
        }
        return users;
    }

    public void Switch(Mod mod)
    {
        mod.Switch();
        mod.Changed = mod.IsOn != (bool)mod.Running;
        Restart = true;
    }

    /// <summary>Installs and switches on everything a mod needs, and what that needs in turn.</summary>
    public IEnumerator Complete(string guid, Action<string> say)
    {
        // Each one is tried once, so mods that need each other come to an end.
        var tried = new List<string>();
        var look = new Queue<string>(new[] { guid });
        while (look.Count > 0)
        {
            var mod = Find(look.Dequeue());
            if (mod == null) continue;
            foreach (var need in mod.Needs.Where(n => !tried.Contains(n.guid)))
            {
                tried.Add(need.guid);
                if (!Good(need))
                {
                    string trouble = null;
                    yield return Get(need, text => trouble = text);
                    if (!Good(need))
                    {
                        say(mod.Name + " needs " + need.name + ", which could not be installed: " + trouble);
                        yield break;
                    }
                }
                try
                {
                    if (!Find(need.guid).IsOn) Switch(Find(need.guid));
                }
                catch (IOException)
                {
                    say(need.name + " could not be switched on.");
                    yield break;
                }
                look.Enqueue(need.guid);
            }
        }
        var ready = Find(guid);
        if (ready != null) say(ready.Name + (tried.Count == 0 ? " is" : " and all it needs are") + " there the next time you start the game.");
    }

    // The checked list comes first. The link in the mod's own description is only for what isn't on it.
    private IEnumerator Get(Other need, Action<string> say)
    {
        var listed = Checked.FirstOrDefault(c => c.guid == need.guid);
        if (listed != null)
        {
            yield return Fetch(listed.download, listed.download.Substring(listed.download.LastIndexOf('/') + 1), listed.sha256, Find(need.guid), say, need.guid);
            yield break;
        }
        Release found = null;
        yield return Download.Newest(need.link, null, (release, wrong) =>
        {
            found = release;
            say(wrong);
        });
        if (found != null) yield return Fetch(found.Link, found.File, found.Fingerprint, Find(need.guid), say, need.guid);
    }

    /// <summary>Loads the checked list, then asks for every mod that has a link, one after the other.</summary>
    public IEnumerator Ask()
    {
        asked = true;
        ListNote = "Loading...";
        yield return Download.Get(ListFolder + "mods.json", Download.MaxText, (data, wrong) =>
        {
            ListNote = wrong == "missing" ? "The list of mods isn't online yet." : wrong;
            if (wrong == null) Checked = Download.ParseList(Encoding.UTF8.GetString(data));
        });
        foreach (var mod in Mods.Where(m => Download.Project(m.Details.updates) != null).ToArray())
        {
            yield return Download.Newest(mod.Details.updates, FileName(mod), (release, wrong) =>
            {
                if (release != null && release.Version > mod.Version) mod.Update = release;
            });
        }
    }

    /// <summary>A picture beside the list. The first call starts loading it, later ones give the same object.</summary>
    public Loaded Picture(string path)
    {
        Loaded picture;
        if (pictures.TryGetValue(path, out picture)) return picture;
        pictures[path] = picture = new Loaded();
        StartCoroutine(Download.Get(ListFolder + path, Download.MaxPicture, (data, wrong) =>
        {
            picture.Since = Time.unscaledTime;
            var texture = new Texture2D(2, 2, TextureFormat.RGBA32, true) { wrapMode = TextureWrapMode.Clamp };
            if (wrong == null && texture.LoadImage(data)) picture.Texture = texture;
            else Destroy(texture);
        }));
        return picture;
    }

    public static string FileName(Mod mod)
    {
        var name = Path.GetFileName(mod.Path);
        return mod.IsOn ? name : name.Substring(0, name.Length - ".off".Length);
    }

    /// <summary>Loads a file, checks it and installs it. Tells <paramref name="say"/> how it went.</summary>
    /// <param name="guid">Which mod it has to be, or null for any.</param>
    public IEnumerator Fetch(string link, string file, string fingerprint, Mod installed, Action<string> say, string guid = null)
    {
        say("Loading...");
        yield return Download.Get(link, Download.MaxMod, (data, wrong) =>
        {
            if (wrong == null)
            {
                try
                {
                    wrong = Mod.Install(data, file, Paths.PluginPath, installed, fingerprint, Checked.Any(c => c.sha256 == Safety.Fingerprint(data)), guid);
                }
                catch (IOException)
                {
                    wrong = "The file could not be written. Is the disk full?";
                }
                catch (UnauthorizedAccessException)
                {
                    wrong = "The game's folder can't be changed.";
                }
            }
            if (wrong != null)
            {
                say(wrong == "missing" ? "The file is not there any more." : wrong);
                return;
            }
            if (installed != null) installed.Changed = true;
            if (installed != null) installed.Update = null;
            Restart = true;
            // Read anew, because the new version may say other things about itself. Links already found are kept.
            var before = Mods;
            Mods = Mod.All(Paths.PluginPath);
            foreach (var mod in Mods)
            {
                var same = before.FirstOrDefault(m => m.Guid == mod.Guid);
                if (same == null) mod.Changed = true;
                else
                {
                    mod.Update = same.Update;
                    mod.Changed = same.Changed;
                }
            }
            say("Installed. It is there the next time you start the game.");
        });
    }

    // In line with the game's own icons and as big as they are: the two in the bottom left corner of the map, the gears
    // beside the characters. The picture has a margin, so its place is larger. In parts of a screen 540 high.
    private static Rect Place()
    {
        var one = Screen.height / 540f;
        return Panel.Map ? new Rect(151 * one, 476 * one, 56 * one, 56 * one) : new Rect(12 * one, 455 * one, 72 * one, 72 * one);
    }

    /// <summary>Stands in front of the game, so that the click doesn't also reach what is behind the button.</summary>
    public static bool BeforeUpdate()
    {
        if (!Input.GetMouseButtonDown(0) || !Me.button.Value || !Panel.Free()) return true;
        if (!Place().Contains(new Vector2(Input.mousePosition.x, Screen.height - Input.mousePosition.y))) return true;
        Me.OpenMenu();
        return false;
    }

    private void OnGUI()
    {
        if (Event.current.type != EventType.Repaint || !button.Value || !Panel.Visible()) return;
        // White on the map, and bronze like the gears beside the characters.
        GUI.color = (Panel.Map ? Color.white : new Color(.6f, .53f, .34f)) * Panel.Light();
        ManagerPanel.Piece(Place());
    }
}
